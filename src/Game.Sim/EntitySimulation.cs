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

    public const float PLAYER_SPEED = 3.5f;
    public const float WANDERER_SPEED = 1.5f;

    private const uint THINK_SALT = 0x6a09e667;
    private const int MIN_THINK_TICKS = 10;
    private const int THINK_SPREAD = 50;

    private static readonly (float X, float Y)[] _directions = BuildDirections();

    private readonly WorldMap _world;
    private readonly bool[] _solid;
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
        for (ushort id = 1; id <= tiles.Count; id++)
            _solid[id] = tiles[id].Solid;
    }

    public EntityStore Store { get; }

    /// <summary>Ticks simulated so far.</summary>
    public long TickNumber { get; private set; }

    /// <summary>True when a body of the entity radius centered here would overlap a solid tile or an unloaded chunk.</summary>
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

        var level = s.Level[i];
        var x = s.X[i];
        var y = s.Y[i];
        // Already inside something (an edit landed on the entity): let it walk out instead of freezing it.
        var inside = IsBlocked(x, y, level);
        var moved = false;
        if (dx != 0 && (inside || !IsBlocked(x + dx, y, level)))
        {
            x += dx;
            moved = true;
        }

        if (dy != 0 && (inside || !IsBlocked(x, y + dy, level)))
        {
            y += dy;
            moved = true;
        }

        s.X[i] = x;
        s.Y[i] = y;
        s.Facing[i] = (byte)Facing8.FromIntent(s.MoveX[i], s.MoveY[i], s.Facing[i]);
        var screen = s.MoveX[i] - s.MoveY[i];
        if (screen > 0.01f)
            s.FaceX[i] = 1;
        else if (screen < -0.01f)
            s.FaceX[i] = -1;
        return moved;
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
