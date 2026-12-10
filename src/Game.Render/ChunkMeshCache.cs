using Game.Core.Iso;
using Game.World;

namespace Game.Render;

/// <summary>
/// Per-chunk sprite instance blocks, built once and rebuilt only when a chunk's <see cref="Chunk.Version"/> changes.
/// Each frame <c>Collect</c> copies the blocks of chunks that touch the viewport into the frame's instance span.
/// Pure CPU work on sprite regions, so it is testable without a GPU.
/// </summary>
public sealed class ChunkMeshCache
{
    private sealed class Mesh
    {
        public SpriteInstance[] Instances = [];
        public int Count;
        public int Version = -1;
        public int LightStamp;
        public readonly int[] LevelEnd = new int[Chunk.LEVELS];

        /// <summary>Per instance: local x | local y &lt;&lt; 5 | edge &lt;&lt; 10 (0 cell, 1 north wall, 2 west wall, 3 corner post on a north edge), so the cutaway can find walls.</summary>
        public ushort[] Cell = [];
    }

    private readonly TileRegistry _tiles;
    private readonly SpriteRegion[] _regions;
    private readonly SpriteRegion[] _westRegions;
    private readonly Dictionary<ChunkCoord, Mesh> _meshes = [];
    private readonly List<ChunkCoord> _stale = [];
    private readonly LightField _light;
    private readonly uint[] _lamp = new uint[Chunk.VOLUME];
    private readonly int[] _top = new int[Chunk.AREA];

    /// <param name="tiles">Tile definitions (sprite offset and layer).</param>
    /// <param name="regions">Atlas region per tile id; index 0 is unused. Length must be Count + 1.</param>
    /// <param name="westRegions">Region of the west-edge sprite per wall id (other ids unused). Length must be Count + 1.</param>
    public ChunkMeshCache(TileRegistry tiles, SpriteRegion[] regions, SpriteRegion[] westRegions)
    {
        if (regions.Length != tiles.Count + 1 || westRegions.Length != tiles.Count + 1)
            throw new ArgumentException("Need one region per tile id plus a placeholder at index 0", nameof(regions));
        _tiles = tiles;
        _regions = regions;
        _westRegions = westRegions;
        _light = new LightField(tiles);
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

    /// <summary>Instances of the chunks on screen that the last <c>Collect</c> left out (levels above its max level).</summary>
    public int LastHidden { get; private set; }

    /// <summary>
    /// Writes the instances of every chunk whose screen bounds touch the viewport (art pixels), only of levels up to
    /// <paramref name="maxLevel"/>, and returns how many were written. <paramref name="total"/> counts everything that wanted a slot, so a full span shows up as dropped sprites.
    /// </summary>
    public int Collect(WorldMap world, Span<SpriteInstance> output, float originX, float originY, float visibleWidth, float visibleHeight, int maxLevel, out int total) =>
        Collect(world, output, originX, originY, visibleWidth, visibleHeight, maxLevel, null, out total);

    /// <summary>As the other overload, and cuts the walls <paramref name="cutaway"/> holds below full height down to their current stub (in the copy; the cached meshes stay whole).</summary>
    public int Collect(WorldMap world, Span<SpriteInstance> output, float originX, float originY, float visibleWidth, float visibleHeight, int maxLevel, Cutaway? cutaway, out int total)
    {
        var written = 0;
        var hidden = 0;
        total = 0;
        foreach (var chunk in world.Chunks)
        {
            if (chunk.HighestLevel < 0 || !Touches(chunk, originX, originY, visibleWidth, visibleHeight))
                continue;

            var mesh = GetMesh(world, chunk);
            var visible = mesh.LevelEnd[Math.Clamp(maxLevel, 0, Chunk.LEVELS - 1)];
            total += visible;
            hidden += mesh.Count - visible;
            var room = output.Length - written;
            var take = Math.Min(room, visible);
            if (take > 0)
            {
                mesh.Instances.AsSpan(0, take).CopyTo(output.Slice(written, take));
                if (cutaway is { ActiveCount: > 0 } && cutaway.Level <= maxLevel)
                    ApplyCutaway(chunk, mesh, cutaway, output.Slice(written, take));
                written += take;
            }
        }

        LastHidden = hidden;
        return written;
    }

    private static void ApplyCutaway(Chunk chunk, Mesh mesh, Cutaway cutaway, Span<SpriteInstance> copied)
    {
        var x0 = chunk.Coord.X * Chunk.SIZE;
        var y0 = chunk.Coord.Y * Chunk.SIZE;
        if (cutaway.MaxX < x0 || cutaway.MinX >= x0 + Chunk.SIZE || cutaway.MaxY < y0 || cutaway.MinY >= y0 + Chunk.SIZE)
            return;

        var level = cutaway.Level;
        var start = level == 0 ? 0 : mesh.LevelEnd[level - 1];
        var end = Math.Min(mesh.LevelEnd[level], copied.Length);
        for (var i = start; i < end; i++)
        {
            var meta = mesh.Cell[i];
            var edge = meta >> 10;
            if (edge == 0)
                continue;
            var wx = x0 + (meta & Chunk.MASK);
            var wy = y0 + ((meta >> Chunk.SHIFT) & Chunk.MASK);
            var height = cutaway.HeightAt(edge == 2 ? WallEdge.West : WallEdge.North, wx, wy);
            if (height >= Cutaway.FULL)
                continue;
            var axis = edge switch { 1 => SpriteInstance.AXIS_NORTH, 2 => SpriteInstance.AXIS_WEST, _ => SpriteInstance.AXIS_POST };
            copied[i].Cut = SpriteInstance.PackCut((uint)MathF.Round(height), axis, rim: true);
        }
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

    private Mesh GetMesh(WorldMap world, Chunk chunk)
    {
        if (!_meshes.TryGetValue(chunk.Coord, out var mesh))
        {
            mesh = new Mesh();
            _meshes.Add(chunk.Coord, mesh);
        }

        var lightStamp = LightField.Stamp(world, chunk.Coord, out var lit);
        if (mesh.Version != chunk.Version || mesh.LightStamp != lightStamp)
        {
            Rebuild(world, chunk, mesh, lit);
            mesh.LightStamp = lightStamp;
            Rebuilds++;
            TotalRebuilds++;
        }

        return mesh;
    }

    private void Rebuild(WorldMap world, Chunk chunk, Mesh mesh, bool lit)
    {
        var lamp = lit && _light.Compute(world, chunk, _lamp);
        for (var i = 0; i < Chunk.AREA; i++)
        {
            var top = -1;
            for (var level = Chunk.LEVELS - 1; level >= 0 && top < 0; level--)
            {
                if (chunk.Tiles[Chunk.Index(i & Chunk.MASK, i >> Chunk.SHIFT, level)] != TileRegistry.EMPTY)
                    top = level;
            }

            _top[i] = top;
        }

        var tiles = chunk.Tiles;
        var wallNorth = chunk.WallNorth;
        var wallWest = chunk.WallWest;
        var count = 0;
        for (var i = 0; i < tiles.Length; i++)
        {
            if (tiles[i] != TileRegistry.EMPTY)
                count++;
            if (wallNorth is not null && wallNorth[i] != TileRegistry.EMPTY)
                count++;
            if (wallWest is not null && wallWest[i] != TileRegistry.EMPTY)
                count++;
        }

        if (mesh.Instances.Length < count || mesh.Instances.Length > count * 2 + 64)
        {
            mesh.Instances = new SpriteInstance[count + count / 8 + 16];
            mesh.Cell = new ushort[mesh.Instances.Length];
        }

        var output = mesh.Instances;
        var written = 0;
        var originX = chunk.Coord.X * Chunk.SIZE;
        var originY = chunk.Coord.Y * Chunk.SIZE;
        for (var level = 0; level < Chunk.LEVELS; level++)
        {
            if (level <= chunk.HighestLevel)
            {
                for (var ly = 0; ly < Chunk.SIZE; ly++)
                {
                    for (var lx = 0; lx < Chunk.SIZE; lx++)
                    {
                        var index = Chunk.Index(lx, ly, level);
                        var wx = originX + lx;
                        var wy = originY + ly;
                        var id = tiles[index];
                        // Sky is open when nothing is above this cell in its column; lamps come from the light field.
                        var flags = SpriteInstance.PackLight(level >= _top[ly << Chunk.SHIFT | lx] ? 127u : 0u, lamp ? _lamp[index] : 0u);
                        if (id != TileRegistry.EMPTY)
                            Emit(output, mesh.Cell, ref written, id, _regions[id], wx, wy, level, lx, ly, 0, flags);
                        if (wallNorth is not null && wallNorth[index] != TileRegistry.EMPTY)
                            Emit(output, mesh.Cell, ref written, wallNorth[index], _regions[wallNorth[index]], wx, wy, level, lx, ly, _tiles[wallNorth[index]].Post ? 3 : 1, flags);
                        if (wallWest is not null && wallWest[index] != TileRegistry.EMPTY)
                            Emit(output, mesh.Cell, ref written, wallWest[index], _westRegions[wallWest[index]], wx, wy, level, lx, ly, 2, flags);
                    }
                }
            }

            mesh.LevelEnd[level] = written;
        }

        mesh.Count = written;
        mesh.Version = chunk.Version;
    }

    private void Emit(SpriteInstance[] output, ushort[] cells, ref int written, ushort id, in SpriteRegion region, int wx, int wy, int level, int lx, int ly, int edge, uint flags)
    {
        cells[written] = (ushort)(lx | ly << Chunk.SHIFT | edge << 10);
        var def = _tiles[id];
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
            Flags = flags,
            Cell = SpriteInstance.PackCell(wx, wy, level),
        };
    }
}
