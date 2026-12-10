using Game.Core;

namespace Game.Sim;

public enum EntityKind : byte
{
    Player,
    Wanderer,

    /// <summary>A stack of items lying on the ground: does not move or think. <see cref="EntityStore.Item"/> and <see cref="EntityStore.Amount"/> say what.</summary>
    Item,
}

/// <summary>
/// Fixed-capacity entity pool, struct-of-arrays with stable generational ids. Create and destroy never allocate;
/// freed slots are reused (most recently freed first). Positions are in tile units, continuous: the tile holding an
/// entity is floor(X), floor(Y). <see cref="PrevX"/> and <see cref="PrevY"/> hold the position one tick ago for
/// render interpolation. Iterate slot indices below <see cref="HighWater"/> and skip dead ones with <see cref="IsAliveAt"/>.
/// </summary>
public sealed class EntityStore
{
    private readonly bool[] _alive;
    private readonly int[] _generation;
    private readonly int[] _free;
    private int _freeCount;

    public EntityStore(int capacity)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
        Capacity = capacity;
        _alive = new bool[capacity];
        _generation = new int[capacity];
        _free = new int[capacity];
        X = new float[capacity];
        Y = new float[capacity];
        PrevX = new float[capacity];
        PrevY = new float[capacity];
        Level = new byte[capacity];
        Lift = new float[capacity];
        MoveX = new float[capacity];
        MoveY = new float[capacity];
        Speed = new float[capacity];
        FaceX = new sbyte[capacity];
        Facing = new byte[capacity];
        Clip = new ushort[capacity];
        AnimTicks = new int[capacity];
        Kind = new EntityKind[capacity];
        ThinkAt = new long[capacity];
        Item = new ushort[capacity];
        Amount = new int[capacity];
    }

    public int Capacity { get; }

    public int Count { get; private set; }

    /// <summary>One past the highest slot ever used.</summary>
    public int HighWater { get; private set; }

    public float[] X { get; }

    public float[] Y { get; }

    public float[] PrevX { get; }

    public float[] PrevY { get; }

    public byte[] Level { get; }

    /// <summary>Progress up a staircase in levels, 0..1, while the entity stands in a stairs cell of its level; 0 otherwise. Height is Level + Lift.</summary>
    public float[] Lift { get; }

    /// <summary>Desired movement direction in world axes (length at most 1); set by input or AI each tick.</summary>
    public float[] MoveX { get; }

    public float[] MoveY { get; }

    /// <summary>Tiles per second.</summary>
    public float[] Speed { get; }

    /// <summary>Screen-facing: 1 right, -1 left (sprites are drawn mirrored when -1).</summary>
    public sbyte[] FaceX { get; }

    /// <summary>Facing index 0..7, see <see cref="Facing8"/>. Meshes turn to it; sprites use <see cref="FaceX"/>.</summary>
    public byte[] Facing { get; }

    public ushort[] Clip { get; }

    public int[] AnimTicks { get; }

    public EntityKind[] Kind { get; }

    /// <summary>Tick at which a wanderer picks its next direction.</summary>
    public long[] ThinkAt { get; }

    /// <summary>For <see cref="EntityKind.Item"/>: the item kind (an id of the item registry); 0 for everything else.</summary>
    public ushort[] Item { get; }

    /// <summary>For <see cref="EntityKind.Item"/>: how many are in the stack.</summary>
    public int[] Amount { get; }

    /// <summary>The generation of a slot (for building an id from a slot index).</summary>
    public int GenerationAt(int index) => _generation[index];

    public bool IsAliveAt(int index) => _alive[index];

    public bool IsAlive(EntityId id) => (uint)id.Index < (uint)Capacity && _alive[id.Index] && _generation[id.Index] == id.Generation;

    public EntityId Create(EntityKind kind, float x, float y, int level, float speed)
    {
        int index;
        if (_freeCount > 0)
        {
            index = _free[--_freeCount];
        }
        else if (HighWater < Capacity)
        {
            index = HighWater++;
        }
        else
        {
            throw new InvalidOperationException($"Entity store is full ({Capacity})");
        }

        _alive[index] = true;
        X[index] = PrevX[index] = x;
        Y[index] = PrevY[index] = y;
        Level[index] = (byte)level;
        Lift[index] = 0;
        MoveX[index] = 0;
        MoveY[index] = 0;
        Speed[index] = speed;
        FaceX[index] = 1;
        Facing[index] = Facing8.DEFAULT;
        Clip[index] = 0;
        AnimTicks[index] = 0;
        Kind[index] = kind;
        ThinkAt[index] = 0;
        Item[index] = 0;
        Amount[index] = 0;
        Count++;
        return new EntityId(index, _generation[index]);
    }

    /// <summary>Drops a stack of items at a position (items never collide, so any position is fine).</summary>
    public EntityId CreateItem(ushort item, int amount, float x, float y, int level)
    {
        var id = Create(EntityKind.Item, x, y, level, 0f);
        Item[id.Index] = item;
        Amount[id.Index] = amount;
        return id;
    }

    /// <summary>Removes an entity; false (and no change) for a stale or unknown id.</summary>
    public bool Destroy(EntityId id)
    {
        if (!IsAlive(id))
            return false;
        _alive[id.Index] = false;
        _generation[id.Index]++;
        _free[_freeCount++] = id.Index;
        Count--;
        return true;
    }
}
