using Game.Core.Iso;
using Game.World;

namespace Game.Render;

/// <summary>
/// Per-chunk sprite instance blocks, built once and rebuilt only when a chunk's <see cref="Chunk.Version"/> changes.
/// Each frame <see cref="Collect"/> copies the blocks of chunks that touch the viewport into the frame's instance span.
/// Pure CPU work on sprite regions, so it is testable without a GPU.
/// </summary>
public sealed class ChunkMeshCache
{
    private sealed class Mesh
    {
        public SpriteInstance[] Instances = [];
        public int Count;
        public int Version = -1;
    }

    private readonly TileRegistry _tiles;
    private readonly SpriteRegion[] _regions;
    private readonly Dictionary<ChunkCoord, Mesh> _meshes = [];
    private readonly List<ChunkCoord> _stale = [];

    /// <param name="tiles">Tile definitions (sprite offset and layer).</param>
    /// <param name="regions">Atlas region per tile id; index 0 is unused. Length must be Count + 1.</param>
    public ChunkMeshCache(TileRegistry tiles, SpriteRegion[] regions)
    {
        if (regions.Length != tiles.Count + 1)
            throw new ArgumentException("Need one region per tile id plus a placeholder at index 0", nameof(regions));
        _tiles = tiles;
        _regions = regions;
    }

    /// <summary>Chunk meshes rebuilt since the last <see cref="ResetFrameStats"/>.</summary>
    public int Rebuilds { get; private set; }

    /// <summary>Total chunk meshes rebuilt since creation.</summary>
    public long TotalRebuilds { get; private set; }

    public int MeshCount => _meshes.Count;

    public long InstanceBytes
    {
        get
        {
            long bytes = 0;
            foreach (var mesh in _meshes.Values)
                bytes += (long)mesh.Instances.Length * SpriteInstance.SIZE;
            return bytes;
        }
    }

    public void ResetFrameStats() => Rebuilds = 0;

    /// <summary>
    /// Writes the instances of every chunk whose screen bounds touch the viewport (art pixels) and returns how many
    /// were written. <paramref name="total"/> counts everything that wanted a slot, so a full span shows up as dropped sprites.
    /// </summary>
    public int Collect(WorldMap world, Span<SpriteInstance> output, float originX, float originY, float visibleWidth, float visibleHeight, out int total)
    {
        var written = 0;
        total = 0;
        foreach (var chunk in world.Chunks)
        {
            if (chunk.HighestLevel < 0 || !Touches(chunk, originX, originY, visibleWidth, visibleHeight))
                continue;

            var mesh = GetMesh(chunk);
            total += mesh.Count;
            var room = output.Length - written;
            var take = Math.Min(room, mesh.Count);
            if (take > 0)
            {
                mesh.Instances.AsSpan(0, take).CopyTo(output.Slice(written, take));
                written += take;
            }
        }

        return written;
    }

    /// <summary>Forgets the meshes of chunks that are no longer loaded.</summary>
    public void Retain(WorldMap world)
    {
        _stale.Clear();
        foreach (var coord in _meshes.Keys)
        {
            if (!world.TryGetChunk(coord, out _))
                _stale.Add(coord);
        }

        foreach (var coord in _stale)
            _meshes.Remove(coord);
    }

    /// <summary>Screen rectangle (art pixels) a chunk's sprites can cover, deliberately generous: sprites up to 128 px tall, 64 wide.</summary>
    internal static (float MinX, float MinY, float MaxX, float MaxY) ScreenBounds(Chunk chunk)
    {
        var x0 = chunk.Coord.X * Chunk.SIZE;
        var y0 = chunk.Coord.Y * Chunk.SIZE;
        const int last = Chunk.SIZE - 1;
        var minX = (x0 - (y0 + last)) * (IsoProjection.TILE_WIDTH / 2f) - IsoProjection.TILE_WIDTH;
        var maxX = (x0 + last - y0) * (IsoProjection.TILE_WIDTH / 2f) + 2 * IsoProjection.TILE_WIDTH;
        var minY = (x0 + y0) * (IsoProjection.TILE_HEIGHT / 2f) - chunk.HighestLevel * IsoProjection.LEVEL_HEIGHT - 128f;
        var maxY = (x0 + y0 + 2 * last) * (IsoProjection.TILE_HEIGHT / 2f) + IsoProjection.TILE_HEIGHT;
        return (minX, minY, maxX, maxY);
    }

    private static bool Touches(Chunk chunk, float originX, float originY, float width, float height)
    {
        var (minX, minY, maxX, maxY) = ScreenBounds(chunk);
        return maxX >= originX && minX <= originX + width && maxY >= originY && minY <= originY + height;
    }

    private Mesh GetMesh(Chunk chunk)
    {
        if (!_meshes.TryGetValue(chunk.Coord, out var mesh))
        {
            mesh = new Mesh();
            _meshes.Add(chunk.Coord, mesh);
        }

        if (mesh.Version != chunk.Version)
        {
            Rebuild(chunk, mesh);
            Rebuilds++;
            TotalRebuilds++;
        }

        return mesh;
    }

    private void Rebuild(Chunk chunk, Mesh mesh)
    {
        var tiles = chunk.Tiles;
        var count = 0;
        for (var i = 0; i < tiles.Length; i++)
        {
            if (tiles[i] != TileRegistry.EMPTY)
                count++;
        }

        if (mesh.Instances.Length < count || mesh.Instances.Length > count * 2 + 64)
            mesh.Instances = new SpriteInstance[count + count / 8 + 16];

        var output = mesh.Instances;
        var written = 0;
        var originX = chunk.Coord.X * Chunk.SIZE;
        var originY = chunk.Coord.Y * Chunk.SIZE;
        for (var level = 0; level <= chunk.HighestLevel; level++)
        {
            for (var ly = 0; ly < Chunk.SIZE; ly++)
            {
                for (var lx = 0; lx < Chunk.SIZE; lx++)
                {
                    var id = tiles[Chunk.Index(lx, ly, level)];
                    if (id == TileRegistry.EMPTY)
                        continue;

                    var def = _tiles[id];
                    var region = _regions[id];
                    var wx = originX + lx;
                    var wy = originY + ly;
                    var (sx, sy) = IsoProjection.ToScreen(wx, wy, level);
                    output[written++] = new SpriteInstance
                    {
                        X = sx - region.Width / 2f,
                        Y = sy + def.OffsetY,
                        Width = region.Width,
                        Height = region.Height,
                        U0 = region.U0,
                        V0 = region.V0,
                        U1 = region.U1,
                        V1 = region.V1,
                        Layer = region.Page,
                        Depth = IsoProjection.DepthKey(wx, wy, level, def.Layer),
                        Tint = SpriteInstance.WHITE,
                    };
                }
            }
        }

        mesh.Count = written;
        mesh.Version = chunk.Version;
    }
}
