using Game.Core;
using Game.World;

namespace Game.Sim;

/// <summary>
/// The fixed-step entity simulation: wander AI, tile collision, animation state. Deterministic: the only inputs are
/// the seed, the tick number, the world tiles and the player intent set before each tick. Allocation-free per tick.
/// </summary>
public sealed class EntitySimulation
{
    public const int TICK_RATE = 20;
    public const float TICK_SECONDS = 1f / TICK_RATE;

    /// <summary>Half the collision box width in tiles.</summary>
    public const float RADIUS = 0.25f;

    /// <summary>Half the thickness of a wall edge for collision, in tiles.</summary>
    public const float WALL_HALF_THICKNESS = 0.06f;

    public const float PLAYER_SPEED = 3.5f;
    public const float WANDERER_SPEED = 1.5f;

    private const uint THINK_SALT = 0x6a09e667;
    private const int MIN_THINK_TICKS = 10;
    private const int THINK_SPREAD = 50;

    private static readonly (float X, float Y)[] _directions = BuildDirections();

    private readonly WorldMap _world;
    private readonly bool[] _solid;
    private readonly bool[] _standable;
    private readonly bool[] _isStairs;
    private readonly sbyte[] _climbX;
    private readonly sbyte[] _climbY;
    private readonly uint _seed;
    private readonly int _idleClip;
    private readonly int _walkClip;

    public EntitySimulation(WorldMap world, TileRegistry tiles, AnimationSet animations, EntityStore store, uint seed)
    {
        _world = world;
        Store = store;
        _seed = seed;
        _idleClip = animations.IndexOf("person_idle");
        _walkClip = animations.IndexOf("person_walk");
        _solid = new bool[tiles.Count + 1];
        _standable = new bool[tiles.Count + 1];
        _isStairs = new bool[tiles.Count + 1];
        _climbX = new sbyte[tiles.Count + 1];
        _climbY = new sbyte[tiles.Count + 1];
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
                        return Store.Create(kind, cx, cy, level, kind == EntityKind.Player ? PLAYER_SPEED : WANDERER_SPEED);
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
            if (s.Kind[i] == EntityKind.Item)
                continue;
            if (s.Kind[i] == EntityKind.Wanderer && TickNumber >= s.ThinkAt[i])
                Think(i);

            var moved = Move(i);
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
        var dx = s.MoveX[i] * s.Speed[i] * TICK_SECONDS;
        var dy = s.MoveY[i] * s.Speed[i] * TICK_SECONDS;
        if (dx == 0 && dy == 0)
            return false;

        // Already inside something (an edit landed on the entity): let it walk out instead of freezing it.
        var inside = IsBlocked(s.X[i], s.Y[i], s.Level[i]);
        var moved = false;
        if (dx != 0 && TryStep(i, s.X[i] + dx, s.Y[i], inside))
            moved = true;
        if (dy != 0 && TryStep(i, s.X[i], s.Y[i] + dy, inside))
            moved = true;

        s.Facing[i] = (byte)Facing8.FromIntent(s.MoveX[i], s.MoveY[i], s.Facing[i]);
        var screen = s.MoveX[i] - s.MoveY[i];
        if (screen > 0.01f)
            s.FaceX[i] = 1;
        else if (screen < -0.01f)
            s.FaceX[i] = -1;
        return moved;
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
        if (level + 1 < Chunk.LEVELS && IsStairs(cx, cy, level, out var upX, out var upY) && cx + upX == tx && cy + upY == ty)
            candidates[count++] = level + 1;
        if (level > 0 && !Standable(tx, ty, level) && IsStairs(tx, ty, level - 1, out var downX, out var downY) && tx + downX == cx && ty + downY == cy)
            candidates[count++] = level - 1;
        candidates[count++] = level;

        for (var c = 0; c < count; c++)
        {
            if (inside || !IsBlocked(nx, ny, candidates[c]))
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
        if (!IsStairs(tx, ty, level, out var climbX, out var climbY))
        {
            s.Lift[i] = 0f;
            return;
        }

        var fx = x - tx;
        var fy = y - ty;
        s.Lift[i] = climbX > 0 ? fx : climbX < 0 ? 1f - fx : climbY > 0 ? fy : 1f - fy;
    }

    private void Animate(int i)
    {
        var s = Store;
        var walking = s.PrevX[i] != s.X[i] || s.PrevY[i] != s.Y[i];
        var clip = (ushort)(walking ? _walkClip : _idleClip);
        if (s.Clip[i] != clip)
        {
            s.Clip[i] = clip;
            s.AnimTicks[i] = 0;
        }

        s.AnimTicks[i]++;
    }

    /// <summary>The eight compass directions in world axes, normalized.</summary>
    private static (float X, float Y)[] BuildDirections()
    {
        const float d = 0.70710678f;
        return [(1, 0), (-1, 0), (0, 1), (0, -1), (d, d), (-d, d), (d, -d), (-d, -d)];
    }
}
