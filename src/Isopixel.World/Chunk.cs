using System.Runtime.CompilerServices;

namespace Isopixel.World;

/// <summary>
/// A 32x32 column of tiles, 8 levels high, as struct-of-arrays: tile ids, per-tile flags and light. Cell index is
/// (level * 32 + y) * 32 + x with x and y local to the chunk. <see cref="Version"/> changes on every real edit so
/// caches (render meshes, later light and visibility) know when to rebuild.
/// </summary>
public sealed class Chunk
{
    public const int SHIFT = 5;
    public const int SIZE = 1 << SHIFT;
    public const int MASK = SIZE - 1;
    public const int LEVELS = 8;
    public const int AREA = SIZE * SIZE;
    public const int VOLUME = AREA * LEVELS;

    public Chunk(ChunkCoord coord)
    {
        Coord = coord;
        Tiles = new ushort[VOLUME];
        Flags = new byte[VOLUME];
        Light = new byte[VOLUME];
        // Allocated with the chunk (not on the first wall), so a pooled chunk that gets a house never allocates.
        _wallNorth = new ushort[VOLUME];
        _wallWest = new ushort[VOLUME];
        _lights = new List<LightSource>(4);
    }

    private ushort[]? _wallNorth;
    private ushort[]? _wallWest;
    private List<LightSource>? _lights;

    public ChunkCoord Coord { get; private set; }

    public ushort[] Tiles { get; }

    public byte[] Flags { get; }

    public byte[] Light { get; }

    public int Version { get; private set; }

    /// <summary>True once something changed the chunk after generation. Modified chunks are never evicted (until persistence exists, M9).</summary>
    public bool Modified { get; private set; }

    /// <summary>Upper bound of the highest level that holds a tile (-1 when empty). Never lowered by removals; used for culling.</summary>
    public int HighestLevel { get; private set; } = -1;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int Index(int localX, int localY, int level) => (level << (2 * SHIFT)) | (localY << SHIFT) | localX;

    public ushort Get(int localX, int localY, int level) => Tiles[Index(localX, localY, level)];

    /// <summary>Writes a tile; returns false (and changes nothing) when the cell already holds it.</summary>
    public bool Set(int localX, int localY, int level, ushort tile)
    {
        var index = Index(localX, localY, level);
        if (Tiles[index] == tile)
            return false;
        Tiles[index] = tile;
        if (tile != TileRegistry.EMPTY && level > HighestLevel)
            HighestLevel = level;
        Version++;
        Modified = true;
        return true;
    }

    /// <summary>Wall ids on the north edge of each cell (the edge toward -y), same cell index as <see cref="Tiles"/>.</summary>
    public ushort[]? WallNorth => _wallNorth;

    /// <summary>Wall ids on the west edge of each cell (the edge toward -x).</summary>
    public ushort[]? WallWest => _wallWest;

    public ushort GetWall(WallEdge edge, int localX, int localY, int level) =>
        (edge == WallEdge.North ? _wallNorth : _wallWest)?[Index(localX, localY, level)] ?? TileRegistry.EMPTY;

    /// <summary>Writes a wall id on one edge of a cell; false (and no change) when the edge already holds it.</summary>
    public bool SetWall(WallEdge edge, int localX, int localY, int level, ushort wall)
    {
        var index = Index(localX, localY, level);
        ref var array = ref (edge == WallEdge.North ? ref _wallNorth : ref _wallWest);
        if (array is null)
        {
            if (wall == TileRegistry.EMPTY)
                return false;
            array = new ushort[VOLUME];
        }

        if (array[index] == wall)
            return false;
        array[index] = wall;
        if (wall != TileRegistry.EMPTY && level > HighestLevel)
            HighestLevel = level;
        Version++;
        Modified = true;
        return true;
    }

    /// <summary>Point lights standing in this chunk (their light may reach neighbours); may be empty. Read only: use <see cref="AddLight"/> to change. A List so foreach does not allocate.</summary>
    public List<LightSource>? Lights => _lights;

    /// <summary>Changes whenever a light is added or removed; neighbours use it to know when their light is stale.</summary>
    public int LightVersion { get; private set; }

    public void AddLight(in LightSource light)
    {
        (_lights ??= []).Add(light);
        LightVersion++;
        Version++;
        Modified = true;
    }

    /// <summary>Removes the lights standing exactly on a cell; false when there were none.</summary>
    public bool RemoveLightsAt(int x, int y, int level)
    {
        if (_lights is null || _lights.RemoveAll(l => l.X == x && l.Y == y && l.Level == level) == 0)
            return false;
        LightVersion++;
        Version++;
        Modified = true;
        return true;
    }

    /// <summary>
    /// Empties a chunk for another coordinate (chunk pool): every array is cleared and kept, lights removed. The versions keep counting up,
    /// so caches that remember this object with an old version see a change.
    /// </summary>
    public void Reuse(ChunkCoord coord)
    {
        Coord = coord;
        Array.Clear(Tiles);
        Array.Clear(Flags);
        Array.Clear(Light);
        if (_wallNorth is not null)
            Array.Clear(_wallNorth);
        if (_wallWest is not null)
            Array.Clear(_wallWest);
        if (_lights is { Count: > 0 })
        {
            _lights.Clear();
            LightVersion++;
        }

        HighestLevel = -1;
        Modified = false;
        Version++;
    }

    /// <summary>Declares the current content as the generated baseline (not an edit).</summary>
    public void MarkGenerated() => Modified = false;
}
