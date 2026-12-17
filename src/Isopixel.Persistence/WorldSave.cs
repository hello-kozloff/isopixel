using System.IO.Compression;
using Isopixel.Core.Content;
using Isopixel.World;

namespace Isopixel.Persistence;

/// <summary>The whole content of one chunk (tiles, walls on both edges, lamps), as saved in a map file.</summary>
public sealed class ChunkSnapshot
{
    internal ChunkSnapshot(ChunkCoord coord, ushort[] tiles, ushort[] wallNorth, ushort[] wallWest, LightSource[] lights)
    {
        Coord = coord;
        Tiles = tiles;
        WallNorth = wallNorth;
        WallWest = wallWest;
        Lights = lights;
    }

    public ChunkCoord Coord { get; }

    /// <summary>Tile ids per cell, indexed as <see cref="Chunk.Tiles"/>.</summary>
    public ushort[] Tiles { get; }

    public ushort[] WallNorth { get; }

    public ushort[] WallWest { get; }

    public LightSource[] Lights { get; }

    /// <summary>Copies the chunk's current content.</summary>
    public static ChunkSnapshot Capture(Chunk chunk)
    {
        ArgumentNullException.ThrowIfNull(chunk);
        var north = chunk.WallNorth is { } n ? (ushort[])n.Clone() : new ushort[Chunk.VOLUME];
        var west = chunk.WallWest is { } w ? (ushort[])w.Clone() : new ushort[Chunk.VOLUME];
        var lights = chunk.Lights is { Count: > 0 } list ? list.ToArray() : [];
        return new ChunkSnapshot(chunk.Coord, (ushort[])chunk.Tiles.Clone(), north, west, lights);
    }

    /// <summary>Replaces the chunk's content with this snapshot (through the chunk's setters, so versions and heights stay right).</summary>
    public void ApplyTo(Chunk chunk)
    {
        ArgumentNullException.ThrowIfNull(chunk);
        for (var i = 0; i < Chunk.VOLUME; i++)
        {
            var x = i & Chunk.MASK;
            var y = (i >> Chunk.SHIFT) & Chunk.MASK;
            var level = i >> (2 * Chunk.SHIFT);
            chunk.Set(x, y, level, Tiles[i]);
            chunk.SetWall(WallEdge.North, x, y, level, WallNorth[i]);
            chunk.SetWall(WallEdge.West, x, y, level, WallWest[i]);
        }

        if (chunk.Lights is { Count: > 0 } existing)
        {
            foreach (var light in existing.ToArray())
                chunk.RemoveLightsAt(light.X, light.Y, light.Level);
        }

        foreach (var light in Lights)
            chunk.AddLight(light);
    }
}

/// <summary>Saved chunks of a map by coordinate: what a map file holds.</summary>
public sealed class SavedChunks
{
    private readonly Dictionary<ChunkCoord, ChunkSnapshot> _chunks = [];

    public int Count => _chunks.Count;

    public IEnumerable<ChunkSnapshot> Snapshots => _chunks.Values;

    public bool TryGet(ChunkCoord coord, out ChunkSnapshot snapshot) => _chunks.TryGetValue(coord, out snapshot!);

    /// <summary>Stores (or replaces) a snapshot of the chunk.</summary>
    public void Store(Chunk chunk) => _chunks[chunk.Coord] = ChunkSnapshot.Capture(chunk);

    /// <summary>Forgets every saved chunk.</summary>
    public void Clear() => _chunks.Clear();

    internal void Add(ChunkSnapshot snapshot) => _chunks[snapshot.Coord] = snapshot;

    /// <summary>Stores every chunk of the world that was edited after generation. Returns how many.</summary>
    public int StoreModified(WorldMap world)
    {
        ArgumentNullException.ThrowIfNull(world);
        var stored = 0;
        foreach (var chunk in world.Chunks)
        {
            if (!chunk.Modified)
                continue;
            Store(chunk);
            stored++;
        }

        return stored;
    }
}

/// <summary>
/// Generates a chunk with <paramref name="inner"/>, then lays its saved content over it. Saved chunks therefore survive eviction by
/// the streamer: an evicted chunk comes back from the snapshot.
/// </summary>
public sealed class SavedTerrain(ITerrainGenerator inner, SavedChunks saved) : ITerrainGenerator
{
    public SavedChunks Saved => saved;

    public void Generate(Chunk chunk)
    {
        inner.Generate(chunk);
        if (saved.TryGet(chunk.Coord, out var snapshot))
            snapshot.ApplyTo(chunk);
    }
}

/// <summary>
/// The map file: magic <c>IPXMAP</c>, a format version (int32), then a deflate stream with the tile name table (file id to tile
/// name) and the chunks (coordinate, tiles, north and west walls, lamps). Tiles are matched by name when read, so reordering the
/// tile registry keeps maps working; a name the registry lacks is an error only when a cell uses it. Integers are little endian.
/// </summary>
public static class WorldSave
{
    public const int VERSION = 1;

    private static ReadOnlySpan<byte> Magic => "IPXMAP"u8;

    private const ushort UNKNOWN = ushort.MaxValue;

    public static void Write(Stream stream, SavedChunks saved, TileRegistry tiles)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(saved);
        ArgumentNullException.ThrowIfNull(tiles);
        stream.Write(Magic);
        using (var header = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true))
            header.Write(VERSION);

        using var deflate = new DeflateStream(stream, CompressionLevel.Optimal, leaveOpen: true);
        using var writer = new BinaryWriter(deflate, System.Text.Encoding.UTF8, leaveOpen: true);
        writer.Write(tiles.Count);
        for (ushort id = 1; id <= tiles.Count; id++)
            writer.Write(tiles.IsDefined(id) ? tiles[id].Name : "");

        writer.Write(saved.Count);
        foreach (var chunk in saved.Snapshots)
        {
            writer.Write(chunk.Coord.X);
            writer.Write(chunk.Coord.Y);
            WriteIds(writer, chunk.Tiles);
            WriteIds(writer, chunk.WallNorth);
            WriteIds(writer, chunk.WallWest);
            writer.Write(chunk.Lights.Length);
            foreach (var light in chunk.Lights)
            {
                writer.Write(light.X);
                writer.Write(light.Y);
                writer.Write(light.Level);
                writer.Write(light.R);
                writer.Write(light.G);
                writer.Write(light.B);
                writer.Write(light.Radius);
            }
        }
    }

    /// <summary>Reads a map; <paramref name="source"/> names the file in errors (a <see cref="ContentException"/>).</summary>
    public static SavedChunks Read(Stream stream, TileRegistry tiles, string source)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(tiles);
        try
        {
            Span<byte> magic = stackalloc byte[6];
            stream.ReadExactly(magic);
            if (!magic.SequenceEqual(Magic))
                throw new ContentException(source, "", "not an isopixel map (no IPXMAP header)");
            using (var header = new BinaryReader(stream, System.Text.Encoding.UTF8, leaveOpen: true))
            {
                var version = header.ReadInt32();
                if (version < 1 || version > VERSION)
                    throw new ContentException(source, "", $"map version {version} is not supported (this build reads 1..{VERSION})");
            }

            using var deflate = new DeflateStream(stream, CompressionMode.Decompress, leaveOpen: true);
            using var reader = new BinaryReader(deflate, System.Text.Encoding.UTF8, leaveOpen: true);
            var names = new string[reader.ReadInt32() + 1];
            var remap = new ushort[names.Length];
            names[0] = "";
            for (var id = 1; id < names.Length; id++)
            {
                names[id] = reader.ReadString();
                remap[id] = names[id].Length == 0 ? UNKNOWN : FindTile(tiles, names[id]);
            }

            var saved = new SavedChunks();
            var count = reader.ReadInt32();
            for (var c = 0; c < count; c++)
            {
                var coord = new ChunkCoord(reader.ReadInt32(), reader.ReadInt32());
                var entry = $"chunk {coord.X},{coord.Y}";
                var cells = ReadIds(reader, remap, names, source, entry);
                var north = ReadIds(reader, remap, names, source, entry);
                var west = ReadIds(reader, remap, names, source, entry);
                var lights = new LightSource[reader.ReadInt32()];
                for (var i = 0; i < lights.Length; i++)
                    lights[i] = new LightSource(reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32(), reader.ReadByte(), reader.ReadByte(), reader.ReadByte(), reader.ReadInt32());
                saved.Add(new ChunkSnapshot(coord, cells, north, west, lights));
            }

            return saved;
        }
        catch (EndOfStreamException)
        {
            throw new ContentException(source, "", "the map file is truncated");
        }
        catch (InvalidDataException e)
        {
            throw new ContentException(source, "", $"the map data is damaged ({e.Message})");
        }
    }

    /// <summary>Writes the map to <paramref name="path"/> through a temporary file, so a failed save leaves the old map whole.</summary>
    public static void WriteFile(string path, SavedChunks saved, TileRegistry tiles)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        var temporary = path + ".tmp";
        using (var file = File.Create(temporary))
            Write(file, saved, tiles);
        File.Move(temporary, path, overwrite: true);
    }

    /// <summary>Reads the map at <paramref name="path"/>, or returns an empty one when there is no such file.</summary>
    public static SavedChunks ReadFileOrEmpty(string path, TileRegistry tiles)
    {
        if (!File.Exists(path))
            return new SavedChunks();
        using var file = File.OpenRead(path);
        return Read(file, tiles, path);
    }

    private static ushort FindTile(TileRegistry tiles, string name)
    {
        for (ushort id = 1; id <= tiles.Count; id++)
        {
            if (tiles.IsDefined(id) && tiles[id].Name == name)
                return id;
        }

        return UNKNOWN;
    }

    private static void WriteIds(BinaryWriter writer, ushort[] ids)
    {
        foreach (var id in ids)
            writer.Write(id);
    }

    private static ushort[] ReadIds(BinaryReader reader, ushort[] remap, string[] names, string source, string entry)
    {
        var ids = new ushort[Chunk.VOLUME];
        for (var i = 0; i < ids.Length; i++)
        {
            var id = reader.ReadUInt16();
            if (id == TileRegistry.EMPTY)
                continue;
            if (id >= remap.Length)
                throw new ContentException(source, entry, $"tile id {id} is not in the map's tile table");
            var mapped = remap[id];
            if (mapped == UNKNOWN)
                throw new ContentException(source, entry, $"uses tile '{names[id]}', which the tile registry does not define");
            ids[i] = mapped;
        }

        return ids;
    }
}
