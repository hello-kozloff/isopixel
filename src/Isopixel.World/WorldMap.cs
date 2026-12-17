namespace Isopixel.World;

/// <summary>Fills a freshly created chunk. Must be deterministic: same seed and coordinate, same tiles.</summary>
public interface ITerrainGenerator
{
    void Generate(Chunk chunk);
}

/// <summary>
/// The loaded part of the world: chunks keyed by coordinate, created on demand by the generator. Tile accessors
/// take world tile coordinates (negative allowed) and a level 0..7.
/// </summary>
public sealed class WorldMap(ITerrainGenerator generator)
{
    private readonly Dictionary<ChunkCoord, Chunk> _chunks = [];
    private readonly Stack<Chunk> _pool = new(64);

    /// <summary>Unloaded chunks kept for reuse (no allocation when the streamer loads the next one).</summary>
    public int PooledCount => _pool.Count;

    /// <summary>Creates <paramref name="count"/> empty chunks for the pool up front, so the first streaming after start does not allocate.</summary>
    public void Reserve(int count)
    {
        for (var i = 0; i < count; i++)
        {
            _pool.Push(new Chunk(default));
        }
    }

    public int ChunkCount => _chunks.Count;

    /// <summary>Loaded chunks in no particular order. Do not add or remove chunks while enumerating.</summary>
    public Dictionary<ChunkCoord, Chunk>.ValueCollection Chunks => _chunks.Values;

    public bool TryGetChunk(ChunkCoord coord, out Chunk chunk) => _chunks.TryGetValue(coord, out chunk!);

    /// <summary>Returns the chunk, generating it when it is not loaded; <paramref name="generated"/> tells which.</summary>
    public Chunk GetOrCreate(ChunkCoord coord, out bool generated)
    {
        if (_chunks.TryGetValue(coord, out var existing))
        {
            generated = false;
            return existing;
        }

        Chunk chunk;
        if (_pool.Count > 0)
        {
            chunk = _pool.Pop();
            chunk.Reuse(coord);
        }
        else
        {
            chunk = new Chunk(coord);
        }

        generator.Generate(chunk);
        chunk.MarkGenerated();
        _chunks.Add(coord, chunk);
        generated = true;
        return chunk;
    }

    /// <summary>
    /// Empties every loaded chunk and fills it again from the generator (a map reset). Chunk versions count up, so cached meshes
    /// rebuild; the chunks count as generated, not edited.
    /// </summary>
    public void Regenerate()
    {
        foreach (var chunk in _chunks.Values)
        {
            chunk.Reuse(chunk.Coord);
            generator.Generate(chunk);
            chunk.MarkGenerated();
        }
    }

    /// <summary>Whether the chunk holding this tile is loaded.</summary>
    public bool IsLoaded(int x, int y) => _chunks.ContainsKey(ChunkCoord.OfTile(x, y));

    /// <summary>Tile id at a cell; empty for unloaded chunks and levels outside 0..7 (does not generate).</summary>
    public ushort GetTile(int x, int y, int level)
    {
        if ((uint)level >= Chunk.LEVELS || !_chunks.TryGetValue(ChunkCoord.OfTile(x, y), out var chunk))
            return TileRegistry.EMPTY;
        return chunk.Get(x & Chunk.MASK, y & Chunk.MASK, level);
    }

    /// <summary>Wall id on a cell edge; empty for unloaded chunks and levels outside 0..7 (does not generate).</summary>
    public ushort GetWall(int x, int y, int level, WallEdge edge)
    {
        if ((uint)level >= Chunk.LEVELS || !_chunks.TryGetValue(ChunkCoord.OfTile(x, y), out var chunk))
            return TileRegistry.EMPTY;
        return chunk.GetWall(edge, x & Chunk.MASK, y & Chunk.MASK, level);
    }

    /// <summary>Places or removes (empty id) a wall on a cell edge, generating the chunk first when needed.</summary>
    public bool SetWall(int x, int y, int level, WallEdge edge, ushort wall)
    {
        if ((uint)level >= Chunk.LEVELS)
            return false;
        var chunk = GetOrCreate(ChunkCoord.OfTile(x, y), out _);
        return chunk.SetWall(edge, x & Chunk.MASK, y & Chunk.MASK, level, wall);
    }

    /// <summary>Toggles a lamp on a cell: removes the lights there, or adds one of the given colour. Returns true when one was added.</summary>
    public bool ToggleLight(int x, int y, int level, byte r, byte g, byte b, int radius)
    {
        if ((uint)level >= Chunk.LEVELS)
            return false;
        var chunk = GetOrCreate(ChunkCoord.OfTile(x, y), out _);
        if (chunk.RemoveLightsAt(x, y, level))
            return false;
        chunk.AddLight(new LightSource(x, y, level, r, g, b, radius));
        return true;
    }

    /// <summary>True when any tile sits above this cell on a higher level (a roof or an upper floor).</summary>
    public bool HasCeiling(int x, int y, int level)
    {
        for (var l = level + 1; l < Chunk.LEVELS; l++)
        {
            if (GetTile(x, y, l) != TileRegistry.EMPTY)
                return true;
        }

        return false;
    }

    /// <summary>Edits a cell, generating its chunk first when needed. False when nothing changed or the level is out of range.</summary>
    public bool SetTile(int x, int y, int level, ushort tile)
    {
        if ((uint)level >= Chunk.LEVELS)
            return false;
        var chunk = GetOrCreate(ChunkCoord.OfTile(x, y), out _);
        return chunk.Set(x & Chunk.MASK, y & Chunk.MASK, level, tile);
    }

    /// <summary>
    /// Drops unmodified chunks outside <paramref name="keep"/> into the pool, appending their coordinates to <paramref name="removed"/>.
    /// Modified chunks stay: with no persistence yet, dropping them would lose edits.
    /// </summary>
    public int UnloadOutside(in ChunkRect keep, List<ChunkCoord> removed)
    {
        var start = removed.Count;
        foreach (var (coord, chunk) in _chunks)
        {
            if (!keep.Contains(coord) && !chunk.Modified)
                removed.Add(coord);
        }

        for (var i = start; i < removed.Count; i++)
        {
            if (_chunks.Remove(removed[i], out var chunk))
                _pool.Push(chunk);
        }
        return removed.Count - start;
    }
}
