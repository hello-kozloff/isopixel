using Isopixel.Core;

namespace Isopixel.Sim;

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
    private Array[] _columns = new Array[4];
    private string[] _columnNames = new string[4];
    private int _columnCount;
    private bool _created;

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
        PrevHeight = new float[capacity];
        Running = new bool[capacity];
        Aiming = new bool[capacity];
        AimX = new float[capacity];
        AimY = new float[capacity];
        MoveX = new float[capacity];
        MoveY = new float[capacity];
        Speed = new float[capacity];
        FaceX = new sbyte[capacity];
        Facing = new byte[capacity];
        Clip = new ushort[capacity];
        AnimTicks = new int[capacity];
        AnimTime = new float[capacity];
        PrevAnimTime = new float[capacity];
        FacingPending = new byte[capacity];
        FacingHeld = new byte[capacity];
        Def = new ushort[capacity];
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

    /// <summary>Height (Level + Lift) one tick ago, for render interpolation: on stairs the height changes every tick.</summary>
    public float[] PrevHeight { get; }

    /// <summary>Position between the last two ticks (alpha 0 is the previous tick, 1 the current one), for rendering and the camera.</summary>
    public float RenderX(int index, float alpha) => PrevX[index] + (X[index] - PrevX[index]) * alpha;

    /// <inheritdoc cref="RenderX"/>
    public float RenderY(int index, float alpha) => PrevY[index] + (Y[index] - PrevY[index]) * alpha;

    /// <summary>Height in levels (Level + Lift) between the last two ticks, see <see cref="RenderX"/>.</summary>
    public float RenderHeight(int index, float alpha) => PrevHeight[index] + (Level[index] + Lift[index] - PrevHeight[index]) * alpha;

    /// <summary>Desired movement direction in world axes (length at most 1); set by input or AI each tick.</summary>
    public float[] MoveX { get; }

    public float[] MoveY { get; }

    /// <summary>Set by input: moves at the definition's run speed instead of <see cref="Speed"/>.</summary>
    public bool[] Running { get; }

    /// <summary>Set by input: faces <see cref="AimX"/>, <see cref="AimY"/> (world axes) instead of the walking direction.</summary>
    public bool[] Aiming { get; }

    public float[] AimX { get; }

    public float[] AimY { get; }

    /// <summary>Walk speed in tiles per second; EntitySimulation.SpawnNear sets it from the definition, games may change it per entity.</summary>
    public float[] Speed { get; }

    /// <summary>Screen-facing: 1 right, -1 left (sprites are drawn mirrored when -1).</summary>
    public sbyte[] FaceX { get; }

    /// <summary>Facing index 0..7, see <see cref="Facing8"/>. Meshes turn to it; sprites use <see cref="FaceX"/>.</summary>
    public byte[] Facing { get; }

    public ushort[] Clip { get; }

    public int[] AnimTicks { get; }

    /// <summary>
    /// Seconds into the current clip of the 3D model, advanced each tick by the distance actually moved over the clip's reference speed
    /// (so feet do not skate while sliding along a wall); 1 s per second for clips without a reference speed.
    /// </summary>
    public float[] AnimTime { get; }

    /// <summary><see cref="AnimTime"/> one tick ago, for render interpolation (0 right after a clip change).</summary>
    public float[] PrevAnimTime { get; }

    /// <summary>A 45 degree turn waiting to be held long enough to count (see EntitySimulation.FACING_COMMIT_TICKS).</summary>
    public byte[] FacingPending { get; }

    /// <summary>Ticks <see cref="FacingPending"/> has been asked for in a row.</summary>
    public byte[] FacingHeld { get; }

    /// <summary>The entity definition of each slot (an id of the <see cref="EntityDefRegistry"/> the simulation uses).</summary>
    public ushort[] Def { get; }

    /// <summary>
    /// Registers a column of a module or game: a <typeparamref name="T"/> per slot (the store's capacity), zeroed by every
    /// <see cref="Create"/>. Call before the first <see cref="Create"/>; a second column of the same name is an error.
    /// </summary>
    public T[] AddColumn<T>(string name)
        where T : unmanaged
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        if (_created)
            throw new InvalidOperationException($"Column '{name}' registered after the first Create: register columns before any entity exists");
        for (var i = 0; i < _columnCount; i++)
        {
            if (_columnNames[i] == name)
                throw new InvalidOperationException($"Column '{name}' is already registered");
        }

        var column = new T[Capacity];
        if (_columnCount == _columns.Length)
        {
            Array.Resize(ref _columns, _columns.Length * 2);
            Array.Resize(ref _columnNames, _columnNames.Length * 2);
        }

        _columns[_columnCount] = column;
        _columnNames[_columnCount++] = name;
        return column;
    }

    /// <summary>Names of the registered columns in registration order.</summary>
    public ReadOnlySpan<string> ColumnNames => _columnNames.AsSpan(0, _columnCount);

    /// <summary>A registered column by name, untyped (tools and the probe read columns they do not know the type of).</summary>
    public Array GetColumn(string name)
    {
        for (var i = 0; i < _columnCount; i++)
        {
            if (_columnNames[i] == name)
                return _columns[i];
        }

        throw new KeyNotFoundException($"No column named '{name}'");
    }

    /// <summary>The generation of a slot (for building an id from a slot index).</summary>
    public int GenerationAt(int index) => _generation[index];

    public bool IsAliveAt(int index) => _alive[index];

    public bool IsAlive(EntityId id) => (uint)id.Index < (uint)Capacity && _alive[id.Index] && _generation[id.Index] == id.Generation;

    /// <summary>Creates an entity of definition <paramref name="def"/> with every column reset (walk speed 0: see EntitySimulation.SpawnNear).</summary>
    public EntityId Create(ushort def, float x, float y, int level)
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
        PrevHeight[index] = level;
        Running[index] = false;
        Aiming[index] = false;
        AimX[index] = 0f;
        AimY[index] = 0f;
        MoveX[index] = 0;
        MoveY[index] = 0;
        Speed[index] = 0f;
        FaceX[index] = 1;
        Facing[index] = Facing8.DEFAULT;
        Clip[index] = 0;
        AnimTicks[index] = 0;
        AnimTime[index] = 0f;
        PrevAnimTime[index] = 0f;
        FacingPending[index] = Facing8.DEFAULT;
        FacingHeld[index] = 0;
        Def[index] = def;
        for (var c = 0; c < _columnCount; c++)
            Array.Clear(_columns[c], index, 1);
        _created = true;
        Count++;
        return new EntityId(index, _generation[index]);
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
