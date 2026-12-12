using Isopixel.Core;
using Isopixel.World;

namespace Isopixel.Sim;

/// <summary>
/// The fixed-step entity simulation: wander AI, tile collision, animation state. Deterministic: the only inputs are
/// the seed, the tick number, the world tiles and the player intent set before each tick. Allocation-free per tick.
/// </summary>
public sealed class EntitySimulation
{
    /// <summary>60 Hz: input reaches the screen within about 25 ms and a released key stops the walker within 0.06 tiles.</summary>
    public const int TICK_RATE = 60;
    public const float TICK_SECONDS = 1f / TICK_RATE;

    /// <summary>Half the collision box width in tiles.</summary>
    public const float RADIUS = 0.25f;

    /// <summary>Half the thickness of a wall edge for collision, in tiles.</summary>
    public const float WALL_HALF_THICKNESS = 0.06f;

    /// <summary>Walking speed of the player, tiles (meters) per second: a calm walk, the speed the walk clip is made for.</summary>
    public const float PLAYER_SPEED = 1.5f;

    /// <summary>Running speed (Shift), tiles per second.</summary>
    public const float RUN_SPEED = 3.5f;
    public const float WANDERER_SPEED = 1.5f;

    /// <summary>Corner assist: how far to the side (tiles) a blocked step looks for a free lane.</summary>
    public const float NUDGE_REACH = 0.35f;

    /// <summary>Corner assist: sideways speed as a share of the blocked step.</summary>
    public const float NUDGE_SPEED = 0.7f;

    /// <summary>Corner assist only helps input that is mostly along the blocked axis (the other component below this).</summary>
    private const float NUDGE_MAX_CROSS = 0.35f;

    private const int NUDGE_PROBES = 7;

    private const uint THINK_SALT = 0x6a09e667;
    private const int MIN_THINK_TICKS = TICK_RATE / 2;
    private const int THINK_SPREAD = TICK_RATE * 5 / 2;

    /// <summary>
    /// A 45 degree change of facing counts only after it is asked for this many ticks in a row (83 ms): letting go of the two keys of a
    /// diagonal a few milliseconds apart does not leave the walker (and the view cone) turned toward the key released last. Larger turns
    /// are immediate.
    /// </summary>
    public const int FACING_COMMIT_TICKS = 5;

    /// <summary>Wanted speed (tiles per second) from which a mover plays the jog clip (when the animation set has one) instead of the walk.</summary>
    public const float JOG_SPEED = 2.6f;

    private static readonly (float X, float Y)[] _directions = BuildDirections();

    private readonly WorldMap _world;
    private readonly bool[] _solid;
    private readonly bool[] _standable;
    private readonly bool[] _isStairs;
    private readonly sbyte[] _climbX;
    private readonly sbyte[] _climbY;
    private readonly byte[] _stairStep;
    private readonly byte[] _stairSteps;
    private readonly uint _seed;
    private readonly int _idleClip;
    private readonly int _walkClip;
    private readonly int _jogClip;
    private readonly AnimationSet _animations;

    public EntitySimulation(WorldMap world, TileRegistry tiles, AnimationSet animations, EntityStore store, uint seed)
    {
        _world = world;
        Store = store;
        _seed = seed;
        _idleClip = animations.IndexOf("person_idle");
        _walkClip = animations.IndexOf("person_walk");
        var jog = animations.Find("person_jog");
        _jogClip = jog < 0 ? _walkClip : jog;
        _animations = animations;
        _solid = new bool[tiles.Count + 1];
        _standable = new bool[tiles.Count + 1];
        _isStairs = new bool[tiles.Count + 1];
        _climbX = new sbyte[tiles.Count + 1];
        _climbY = new sbyte[tiles.Count + 1];
        _stairStep = new byte[tiles.Count + 1];
        _stairSteps = new byte[tiles.Count + 1];
        for (ushort id = 1; id <= tiles.Count; id++)
        {
            if (!tiles.IsDefined(id))
                continue;
            var def = tiles[id];
            _solid[id] = def.Solid;
            _standable[id] = !def.Solid && !def.Water && def.Kind is TileKind.Floor or TileKind.Stairs;
            _isStairs[id] = def.Kind == TileKind.Stairs;
            _climbX[id] = (sbyte)def.ClimbX;
            _climbY[id] = (sbyte)def.ClimbY;
            _stairStep[id] = (byte)def.StairStep;
            _stairSteps[id] = (byte)def.StairSteps;
        }
    }

    public EntityStore Store { get; }

    /// <summary>Ticks simulated so far.</summary>
    public long TickNumber { get; private set; }

    /// <summary>
    /// True when a body of the entity radius centered here cannot be on <paramref name="level"/>: it overlaps a solid tile,
    /// an unloaded chunk or a solid wall edge, or there is no floor (or stairs) under its center. A body may overhang the
    /// edge of a floor by its radius.
    /// </summary>
    public bool IsBlocked(float x, float y, int level)
    {
        var minX = (int)MathF.Floor(x - RADIUS);
        var maxX = (int)MathF.Floor(x + RADIUS);
        var minY = (int)MathF.Floor(y - RADIUS);
        var maxY = (int)MathF.Floor(y + RADIUS);
        for (var ty = minY; ty <= maxY; ty++)
        {
            for (var tx = minX; tx <= maxX; tx++)
            {
                if (!_world.IsLoaded(tx, ty) || _solid[_world.GetTile(tx, ty, level)])
                    return true;
            }
        }

        return HitsWall(x, y, level) || !Standable((int)MathF.Floor(x), (int)MathF.Floor(y), level);
    }

    /// <summary>Whether a person can stand in this cell on this level: a non-solid floor or stairs tile.</summary>
    public bool Standable(int tx, int ty, int level) => _standable[_world.GetTile(tx, ty, level)];

    /// <summary>Whether the cell holds stairs; also which cell of its flight it is (0 at the low end) and how many cells the flight has.</summary>
    public bool IsStairs(int tx, int ty, int level, out int climbX, out int climbY, out int step, out int steps)
    {
        var id = _world.GetTile(tx, ty, level);
        climbX = _climbX[id];
        climbY = _climbY[id];
        step = _stairStep[id];
        steps = _stairSteps[id];
        return _isStairs[id];
    }

    /// <summary>Whether the cell holds stairs; the climb direction comes out as a unit step.</summary>
    public bool IsStairs(int tx, int ty, int level, out int climbX, out int climbY)
    {
        var id = _world.GetTile(tx, ty, level);
        climbX = _climbX[id];
        climbY = _climbY[id];
        return _isStairs[id];
    }

    /// <summary>Solid wall edges are thin slabs centered on the cell edge lines; true when the body overlaps one.</summary>
    private bool HitsWall(float x, float y, int level)
    {
        const float half = WALL_HALF_THICKNESS;
        var minX = x - RADIUS;
        var maxX = x + RADIUS;
        var minY = y - RADIUS;
        var maxY = y + RADIUS;
        var firstX = (int)MathF.Floor(minX - half);
        var lastX = (int)MathF.Floor(maxX + half);
        var firstY = (int)MathF.Floor(minY - half);
        var lastY = (int)MathF.Floor(maxY + half);
        for (var ty = firstY; ty <= lastY + 1; ty++)
        {
            for (var tx = firstX; tx <= lastX + 1; tx++)
            {
                // North edge of cell (tx, ty): the segment y = ty from x = tx to tx + 1.
                if (ty - half < maxY && ty + half > minY && tx + 1 + half > minX && tx - half < maxX && _solid[_world.GetWall(tx, ty, level, WallEdge.North)])
                    return true;
                // West edge of cell (tx, ty): the segment x = tx from y = ty to ty + 1.
                if (tx - half < maxX && tx + half > minX && ty + 1 + half > minY && ty - half < maxY && _solid[_world.GetWall(tx, ty, level, WallEdge.West)])
                    return true;
            }
        }

        return false;
    }

    /// <summary>Spawns at the tile center nearest to the wanted position (square rings, step 1 tile); <see cref="EntityId.None"/> when no free spot is within the search radius.</summary>
    public EntityId SpawnNear(EntityKind kind, float x, float y, int level, int searchRadius = 8)
    {
        var baseX = (int)MathF.Floor(x);
        var baseY = (int)MathF.Floor(y);
        for (var ring = 0; ring <= searchRadius; ring++)
        {
            for (var dy = -ring; dy <= ring; dy++)
            {
                for (var dx = -ring; dx <= ring; dx++)
                {
                    if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != ring)
                        continue;
                    var cx = baseX + dx + 0.5f;
                    var cy = baseY + dy + 0.5f;
                    if (!IsBlocked(cx, cy, level))
                    {
                        var id = Store.Create(kind, cx, cy, level, kind == EntityKind.Player ? PLAYER_SPEED : WANDERER_SPEED);
                        Place(id.Index, cx, cy, level); // standing on stairs: lifted from the start
                        Store.PrevHeight[id.Index] = level + Store.Lift[id.Index];
                        return id;
                    }
                }
            }
        }

        return EntityId.None;
    }

    /// <summary>
    /// Picks up the nearest item stack within <paramref name="radius"/> tiles of an entity on its level into an inventory. A stack that does not
    /// fit entirely stays on the ground with what is left. Returns the item kind taken (0 when nothing was in reach or nothing fit).
    /// </summary>
    public ushort PickUp(EntityId actor, Inventory inventory, float radius, out int taken)
    {
        taken = 0;
        if (!Store.IsAlive(actor))
            return ItemRegistry.NONE;
        var s = Store;
        var a = actor.Index;
        var best = -1;
        var bestDistance = radius * radius;
        for (var i = 0; i < s.HighWater; i++)
        {
            if (!s.IsAliveAt(i) || s.Kind[i] != EntityKind.Item || s.Level[i] != s.Level[a])
                continue;
            var dx = s.X[i] - s.X[a];
            var dy = s.Y[i] - s.Y[a];
            var distance = dx * dx + dy * dy;
            if (distance <= bestDistance)
            {
                best = i;
                bestDistance = distance;
            }
        }

        if (best < 0)
            return ItemRegistry.NONE;
        var item = s.Item[best];
        var left = inventory.Add(item, s.Amount[best]);
        taken = s.Amount[best] - left;
        if (left == 0)
            Store.Destroy(new EntityId(best, s.GenerationAt(best)));
        else
            s.Amount[best] = left;
        return taken > 0 ? item : ItemRegistry.NONE;
    }

    /// <summary>Drops up to <paramref name="amount"/> of a slot at the entity's feet. Returns how many were dropped.</summary>
    public int Drop(EntityId actor, Inventory inventory, int slot, int amount)
    {
        if (!Store.IsAlive(actor) || inventory.ItemAt(slot) == ItemRegistry.NONE)
            return 0;
        var item = inventory.ItemAt(slot);
        var dropped = inventory.Remove(slot, amount);
        if (dropped > 0)
            Store.CreateItem(item, dropped, Store.X[actor.Index], Store.Y[actor.Index], Store.Level[actor.Index]);
        return dropped;
    }

    /// <summary>
    /// Sets the aim of an entity: while aiming it faces (<paramref name="x"/>, <paramref name="y"/>) in world axes (the cursor's
    /// direction) whether it walks or stands, and walks without turning. Ignored for stale ids.
    /// </summary>
    public void SetAim(EntityId id, bool aiming, float x = 0f, float y = 0f)
    {
        if (!Store.IsAlive(id))
            return;
        Store.Aiming[id.Index] = aiming;
        Store.AimX[id.Index] = x;
        Store.AimY[id.Index] = y;
    }

    /// <summary>Sets whether an entity runs (<see cref="RUN_SPEED"/>) or walks at its own speed. Ignored for stale ids.</summary>
    public void SetRunning(EntityId id, bool running)
    {
        if (Store.IsAlive(id))
            Store.Running[id.Index] = running;
    }

    /// <summary>Sets the movement intent of an entity (clamped to length 1). Ignored for stale ids.</summary>
    public void SetIntent(EntityId id, float moveX, float moveY)
    {
        if (!Store.IsAlive(id))
            return;
        var length = MathF.Sqrt(moveX * moveX + moveY * moveY);
        if (length > 1f)
        {
            moveX /= length;
            moveY /= length;
        }

        Store.MoveX[id.Index] = moveX;
        Store.MoveY[id.Index] = moveY;
    }

    public void Tick()
    {
        var s = Store;
        for (var i = 0; i < s.HighWater; i++)
        {
            if (!s.IsAliveAt(i))
                continue;

            s.PrevX[i] = s.X[i];
            s.PrevY[i] = s.Y[i];
            s.PrevHeight[i] = s.Level[i] + s.Lift[i];
            if (s.Kind[i] == EntityKind.Item)
                continue;
            if (s.Kind[i] == EntityKind.Wanderer && TickNumber >= s.ThinkAt[i])
                Think(i);

            var moved = Move(i);
            if (s.Aiming[i])
                Aim(i);
            if (s.Kind[i] == EntityKind.Wanderer && !moved && (s.MoveX[i] != 0 || s.MoveY[i] != 0))
                s.ThinkAt[i] = TickNumber; // bumped into something: choose again next tick

            Animate(i);
        }

        TickNumber++;
    }

    private void Think(int i)
    {
        var s = Store;
        var h = Hashing.Hash2(i, (int)TickNumber, _seed ^ THINK_SALT);
        var choice = (int)(h % 12);
        if (choice >= _directions.Length)
        {
            s.MoveX[i] = 0;
            s.MoveY[i] = 0;
        }
        else
        {
            s.MoveX[i] = _directions[choice].X;
            s.MoveY[i] = _directions[choice].Y;
        }

        s.ThinkAt[i] = TickNumber + MIN_THINK_TICKS + (h >> 8) % THINK_SPREAD;
    }

    /// <summary>Moves along each axis separately so entities slide along walls. Returns whether any movement happened.</summary>
    private bool Move(int i)
    {
        var s = Store;
        var speed = SpeedOf(i);
        var dx = s.MoveX[i] * speed * TICK_SECONDS;
        var dy = s.MoveY[i] * speed * TICK_SECONDS;
        if (dx == 0 && dy == 0)
            return false;

        // Already inside something (an edit landed on the entity): let it walk out instead of freezing it.
        var inside = IsBlocked(s.X[i], s.Y[i], s.Level[i]);
        var moved = false;
        var blockedX = false;
        var blockedY = false;
        if (dx != 0)
        {
            if (TryStep(i, s.X[i] + dx, s.Y[i], inside))
                moved = true;
            else
                blockedX = true;
        }

        if (dy != 0)
        {
            if (TryStep(i, s.X[i], s.Y[i] + dy, inside))
                moved = true;
            else
                blockedY = true;
        }

        // Corner assist: walking (mostly) straight into the end of a wall or a door frame slides around it when a free way is close.
        if (blockedX && MathF.Abs(s.MoveY[i]) < NUDGE_MAX_CROSS && Nudge(i, dx, 0f))
            moved = true;
        else if (blockedY && MathF.Abs(s.MoveX[i]) < NUDGE_MAX_CROSS && Nudge(i, 0f, dy))
            moved = true;

        if (s.Aiming[i])
            return moved;
        Turn(i, Facing8.FromIntent(s.MoveX[i], s.MoveY[i], s.Facing[i]));
        var screen = s.MoveX[i] - s.MoveY[i];
        if (screen > 0.01f)
            s.FaceX[i] = 1;
        else if (screen < -0.01f)
            s.FaceX[i] = -1;
        return moved;
    }

    /// <summary>
    /// Looks up to <see cref="NUDGE_REACH"/> tiles to both sides of a blocked step (<paramref name="dx"/>, <paramref name="dy"/>, one of them
    /// 0) for a lane where the step fits, nearest first and the left side first on a tie, and moves sideways toward it by at most
    /// <see cref="NUDGE_SPEED"/> of the step. Returns whether it moved.
    /// </summary>
    private bool Nudge(int i, float dx, float dy)
    {
        var s = Store;
        int level = s.Level[i];
        var x = s.X[i];
        var y = s.Y[i];
        var along = dx != 0f;
        for (var k = 1; k <= NUDGE_PROBES; k++)
        {
            var offset = NUDGE_REACH * k / NUDGE_PROBES;
            for (var side = -1; side <= 1; side += 2)
            {
                var ox = along ? 0f : side * offset;
                var oy = along ? side * offset : 0f;
                if (IsBlocked(x + ox, y + oy, level) || IsBlocked(x + ox + dx, y + oy + dy, level))
                    continue;
                int laneX = (int)MathF.Floor(x + ox), laneY = (int)MathF.Floor(y + oy);
                int nextX = (int)MathF.Floor(x + ox + dx), nextY = (int)MathF.Floor(y + oy + dy);
                if ((laneX != nextX || laneY != nextY) && !StairsAllow(laneX, laneY, nextX, nextY, level, level))
                    continue;
                var step = MathF.Min(offset, NUDGE_SPEED * MathF.Abs(along ? dx : dy));
                return TryStep(i, x + (along ? 0f : side * step), y + (along ? side * step : 0f), false);
            }
        }

        return false;
    }

    /// <summary>
    /// Whether a step from cell (cx, cy) on <paramref name="fromLevel"/> to the neighbouring cell (tx, ty) on <paramref name="toLevel"/> may
    /// cross a staircase edge. A flight (one or more cells climbing one level) is entered and left only through its ends, and walked
    /// cell by cell inside: its sides act as rails, so the height never jumps. Leaving the top cell up must climb a level; the low end
    /// is left on the same level, or onto the top of a flight right below. A flight is entered at its low end from the same level, at
    /// its low end from the top of a flight right below (one level up), or at its top cell from above (walking down).
    /// </summary>
    private bool StairsAllow(int cx, int cy, int tx, int ty, int fromLevel, int toLevel)
    {
        var stepX = tx - cx;
        var stepY = ty - cy;
        var fromStairs = IsStairs(cx, cy, fromLevel, out var fromX, out var fromY, out var fromStep, out var fromSteps);
        if (fromStairs)
        {
            var up = stepX == fromX && stepY == fromY;
            var down = stepX == -fromX && stepY == -fromY;
            if (up)
            {
                if (toLevel != (fromStep == fromSteps - 1 ? fromLevel + 1 : fromLevel))
                    return false;
            }
            else if (down)
            {
                if (fromStep > 0 ? toLevel != fromLevel : toLevel != fromLevel && toLevel != fromLevel - 1)
                    return false;
            }
            else
            {
                return false;
            }
        }

        if (IsStairs(tx, ty, toLevel, out var toX, out var toY, out var toStep, out var toSteps))
        {
            var along = stepX == toX && stepY == toY;
            var against = stepX == -toX && stepY == -toY;
            var sameFlight = fromStairs && toLevel == fromLevel && fromX == toX && fromY == toY;
            if (toLevel == fromLevel)
                return along ? toStep == 0 && !sameFlight || sameFlight && fromStep == toStep - 1 : against && sameFlight && fromStep == toStep + 1;
            if (toLevel == fromLevel + 1)
                return along && toStep == 0;
            return against && toStep == toSteps - 1;
        }

        // Inside a flight, the next cell must be the flight's next cell.
        return !fromStairs || toLevel != fromLevel || stepX != fromX || stepY != fromY || fromStep == fromSteps - 1;
    }

    /// <summary>
    /// Moves an entity to a new position if the body fits. Crossing into another cell can change the level: up when the
    /// cell it leaves is stairs climbing toward the new cell, down when the new cell is a stairwell (empty on this level)
    /// above stairs whose upper end faces the old cell. Otherwise the level stays.
    /// </summary>
    private bool TryStep(int i, float nx, float ny, bool inside)
    {
        var s = Store;
        int level = s.Level[i];
        var cx = (int)MathF.Floor(s.X[i]);
        var cy = (int)MathF.Floor(s.Y[i]);
        var tx = (int)MathF.Floor(nx);
        var ty = (int)MathF.Floor(ny);

        if (cx == tx && cy == ty)
        {
            if (!inside && IsBlocked(nx, ny, level))
                return false;
            Place(i, nx, ny, level);
            return true;
        }

        Span<int> candidates = stackalloc int[3];
        var count = 0;
        if (level + 1 < Chunk.LEVELS && IsStairs(cx, cy, level, out var upX, out var upY, out var upStep, out var upSteps) && upStep == upSteps - 1 && cx + upX == tx && cy + upY == ty)
            candidates[count++] = level + 1;
        if (level > 0 && !Standable(tx, ty, level) && IsStairs(tx, ty, level - 1, out var downX, out var downY, out var downStep, out var downSteps) && downStep == downSteps - 1 && tx + downX == cx && ty + downY == cy)
            candidates[count++] = level - 1;
        candidates[count++] = level;

        for (var c = 0; c < count; c++)
        {
            if (inside || (!IsBlocked(nx, ny, candidates[c]) && StairsAllow(cx, cy, tx, ty, level, candidates[c])))
            {
                Place(i, nx, ny, candidates[c]);
                return true;
            }
        }

        return false;
    }

    private void Place(int i, float x, float y, int level)
    {
        var s = Store;
        s.X[i] = x;
        s.Y[i] = y;
        s.Level[i] = (byte)level;
        var tx = (int)MathF.Floor(x);
        var ty = (int)MathF.Floor(y);
        if (!IsStairs(tx, ty, level, out var climbX, out var climbY, out var step, out var steps))
        {
            s.Lift[i] = 0f;
            return;
        }

        var fx = x - tx;
        var fy = y - ty;
        var along = climbX > 0 ? fx : climbX < 0 ? 1f - fx : climbY > 0 ? fy : 1f - fy;
        s.Lift[i] = (step + along) / steps;
    }

    private float SpeedOf(int i) => Store.Running[i] ? RUN_SPEED : Store.Speed[i];

    /// <summary>Faces the aim direction (8-way for the view cone and the cutaway; the renderer turns the model to the exact angle).</summary>
    private void Aim(int i)
    {
        var s = Store;
        Turn(i, Facing8.FromIntent(s.AimX[i], s.AimY[i], s.Facing[i]));
        var screen = s.AimX[i] - s.AimY[i];
        if (screen > 0.01f)
            s.FaceX[i] = 1;
        else if (screen < -0.01f)
            s.FaceX[i] = -1;
    }

    /// <summary>Applies a wanted facing: 45 degree turns wait for <see cref="FACING_COMMIT_TICKS"/>, larger ones are immediate.</summary>
    private void Turn(int i, int wanted)
    {
        var s = Store;
        var current = s.Facing[i];
        if (wanted == current)
        {
            s.FacingHeld[i] = 0;
            return;
        }

        var steps = (wanted - current + 8) & 7;
        if (steps is not (1 or 7))
        {
            s.Facing[i] = (byte)wanted;
            s.FacingHeld[i] = 0;
            return;
        }

        if (s.FacingPending[i] != wanted)
        {
            s.FacingPending[i] = (byte)wanted;
            s.FacingHeld[i] = 0;
        }

        if (++s.FacingHeld[i] >= FACING_COMMIT_TICKS)
        {
            s.Facing[i] = (byte)wanted;
            s.FacingHeld[i] = 0;
        }
    }

    private void Animate(int i)
    {
        var s = Store;
        var dx = s.X[i] - s.PrevX[i];
        var dy = s.Y[i] - s.PrevY[i];
        var walking = dx != 0 || dy != 0;
        var moved = MathF.Sqrt(dx * dx + dy * dy);
        // The gait follows the wanted speed, so a slower tick (corner assist, a slide) does not flip between walk and jog.
        var wanted = SpeedOf(i) * MathF.Sqrt(s.MoveX[i] * s.MoveX[i] + s.MoveY[i] * s.MoveY[i]);
        var clip = (ushort)(!walking ? _idleClip : wanted >= JOG_SPEED ? _jogClip : _walkClip);
        if (s.Clip[i] != clip)
        {
            s.Clip[i] = clip;
            s.AnimTicks[i] = 0;
            s.AnimTime[i] = 0f;
        }

        s.AnimTicks[i]++;
        var refSpeed = _animations[clip].RefSpeed;
        var rate = refSpeed > 0f ? moved / TICK_SECONDS / refSpeed : 1f;
        s.PrevAnimTime[i] = s.AnimTime[i];
        s.AnimTime[i] += TICK_SECONDS * rate;
    }

    /// <summary>The eight compass directions in world axes, normalized.</summary>
    private static (float X, float Y)[] BuildDirections()
    {
        const float d = 0.70710678f;
        return [(1, 0), (-1, 0), (0, 1), (0, -1), (d, d), (-d, d), (d, -d), (-d, -d)];
    }
}
