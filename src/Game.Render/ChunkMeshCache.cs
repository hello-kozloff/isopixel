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

        /// <summary>First instance of each row (level * SIZE + local y); the last entry is the count. Instances are emitted level by level, row by row.</summary>
        public readonly int[] RowStart = new int[ROWS + 1];

        /// <summary>Screen box of each row's instances, art pixels: min x, min y, max x, max y (empty rows: min &gt; max).</summary>
        public readonly float[] RowBox = new float[ROWS * 4];

        /// <summary>Per instance: local x | local y &lt;&lt; 5 | edge &lt;&lt; 10 (0 cell, 1 north wall, 2 west wall, 3 corner post on a north edge) | door &lt;&lt; 12, so the cutaway can find walls.</summary>
        public ushort[] Cell = [];
    }

    private const int ROWS = Chunk.LEVELS * Chunk.SIZE;

    /// <summary>Bit of &lt;c&gt;Mesh.Cell&lt;/c&gt; marking a door (a wall that is neither solid nor a post).</summary>
    private const int DOOR = 1 << 12;

    private readonly TileRegistry _tiles;
    private readonly SpriteRegion[] _regions;
    private readonly SpriteRegion[] _westRegions;
    private readonly Dictionary<ChunkCoord, Mesh> _meshes = [];
    private readonly List<ChunkCoord> _stale = [];
    private readonly Stack<Mesh> _spare = new(64);
    private readonly LightField _light;
    private readonly uint[] _lamp = new uint[Chunk.VOLUME];
    private readonly int[] _top = new int[Chunk.AREA];

    // Viewport of the current Collect, art pixels: instances outside it are not copied.
    private float _viewMinX;
    private float _viewMinY;
    private float _viewMaxX;
    private float _viewMaxY;
    private int _total;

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
        SetView(originX, originY, visibleWidth, visibleHeight);
        var top = Math.Clamp(maxLevel, 0, Chunk.LEVELS - 1);
        foreach (var chunk in world.Chunks)
        {
            if (chunk.HighestLevel < 0 || !Touches(chunk, originX, originY, visibleWidth, visibleHeight))
                continue;

            var mesh = GetMesh(world, chunk);
            hidden += mesh.Count - mesh.LevelEnd[top];
            if (cutaway is { ActiveCount: > 0 } && cutaway.Level <= top && TouchesCut(chunk, cutaway))
            {
                CopyRows(mesh, 0, cutaway.Level * Chunk.SIZE, output, ref written);
                CopyCut(chunk, mesh, cutaway, output, ref written);
                CopyRows(mesh, (cutaway.Level + 1) * Chunk.SIZE, (top + 1) * Chunk.SIZE, output, ref written);
            }
            else
            {
                CopyRows(mesh, 0, (top + 1) * Chunk.SIZE, output, ref written);
            }
        }

        LastHidden = hidden;
        total = _total;
        return written;
    }

    /// <summary>
    /// Per-building level cut (M7.5): levels up to <see cref="ViewCut.Level"/> are copied whole (the player's level patched by the
    /// cutaway; lower levels are darkened by the shader, see <see cref="SceneView.DimBelow"/>); higher levels are copied per instance, leaving out or fading the
    /// tiles and walls of buildings the view cut hides (walls by <see cref="StructureMap.EdgeOwner"/>, so south and east walls and
    /// posts go with their house). Without an enabled view cut everything is drawn. Rows of a chunk whose screen box misses the
    /// viewport are skipped; the output (mapped GPU memory) is written strictly in order, patched instances changed on the way.
    /// </summary>
    public int Collect(WorldMap world, Span<SpriteInstance> output, float originX, float originY, float visibleWidth, float visibleHeight, ViewCut? view, Cutaway? cutaway, out int total)
    {
        if (view is not { Enabled: true, Structure: { } structure })
            return Collect(world, output, originX, originY, visibleWidth, visibleHeight, Chunk.LEVELS - 1, cutaway, out total);

        var written = 0;
        var hidden = 0;
        SetView(originX, originY, visibleWidth, visibleHeight);
        var level = Math.Clamp(view.Level, 0, Chunk.LEVELS - 1);
        foreach (var chunk in world.Chunks)
        {
            if (chunk.HighestLevel < 0 || !Touches(chunk, originX, originY, visibleWidth, visibleHeight))
                continue;

            var mesh = GetMesh(world, chunk);
            if (level > 0)
                CopyRows(mesh, 0, level * Chunk.SIZE, output, ref written);
            if (view.RevealLevel == level && view.RevealAlpha < 1f && TouchesBuilding(chunk, structure, view.RevealBuilding))
                CopyFading(chunk, mesh, level, structure, view, cutaway, output, ref written, ref hidden);
            else if (cutaway is { ActiveCount: > 0 } && cutaway.Level == level && TouchesCut(chunk, cutaway))
                CopyCut(chunk, mesh, cutaway, output, ref written);
            else
                CopyRows(mesh, level * Chunk.SIZE, (level + 1) * Chunk.SIZE, output, ref written);

            var levelEnd = mesh.LevelEnd[level];
            if (mesh.Count == levelEnd)
                continue;
            var x0 = chunk.Coord.X * Chunk.SIZE;
            var y0 = chunk.Coord.Y * Chunk.SIZE;
            if (!view.AnyHidden || view.HiddenMaxX < x0 || view.HiddenMinX >= x0 + Chunk.SIZE || view.HiddenMaxY < y0 || view.HiddenMinY >= y0 + Chunk.SIZE)
            {
                CopyRows(mesh, (level + 1) * Chunk.SIZE, ROWS, output, ref written);
                continue;
            }

            for (var row = (level + 1) * Chunk.SIZE; row < ROWS; row++)
            {
                if (!RowVisible(mesh, row))
                    continue;
                var end = mesh.RowStart[row + 1];
                var run = mesh.RowStart[row];
                for (var i = run; i < end; i++)
                {
                    var meta = mesh.Cell[i];
                    var edge = (meta >> 10) & 3;
                    var wx = x0 + (meta & Chunk.MASK);
                    var wy = y0 + ((meta >> Chunk.SHIFT) & Chunk.MASK);
                    var building = edge == 0 ? structure.BuildingAt(wx, wy) : structure.EdgeOwner(edge == 2 ? WallEdge.West : WallEdge.North, wx, wy);
                    var alpha = view.LevelAlpha(building, row / Chunk.SIZE);
                    if (alpha >= 1f)
                        continue;
                    Flush(mesh.Instances, run, i, output, ref written);
                    run = i + 1;
                    if (alpha <= 0f)
                    {
                        hidden++;
                        continue;
                    }

                    var s = mesh.Instances[i];
                    s.Tint = SpriteInstance.PackTint(255, 255, 255, (byte)(alpha * 255f));
                    Put(s, output, ref written);
                }

                Flush(mesh.Instances, run, end, output, ref written);
            }
        }

        LastHidden = hidden;
        total = _total;
        return written;
    }

    private void SetView(float originX, float originY, float visibleWidth, float visibleHeight)
    {
        (_viewMinX, _viewMinY, _viewMaxX, _viewMaxY) = (originX, originY, originX + visibleWidth, originY + visibleHeight);
        _total = 0;
    }

    private bool RowVisible(Mesh mesh, int row)
    {
        var b = row * 4;
        return mesh.RowBox[b + 2] >= _viewMinX && mesh.RowBox[b] <= _viewMaxX && mesh.RowBox[b + 3] >= _viewMinY && mesh.RowBox[b + 1] <= _viewMaxY;
    }

    /// <summary>Copies the rows [rowFrom, rowTo) whose screen box meets the viewport, merging neighbours into one block copy.</summary>
    private void CopyRows(Mesh mesh, int rowFrom, int rowTo, Span<SpriteInstance> output, ref int written)
    {
        var run = -1;
        for (var row = rowFrom; row < rowTo; row++)
        {
            if (RowVisible(mesh, row))
            {
                if (run < 0)
                    run = mesh.RowStart[row];
                continue;
            }

            if (run >= 0)
            {
                Flush(mesh.Instances, run, mesh.RowStart[row], output, ref written);
                run = -1;
            }
        }

        if (run >= 0)
            Flush(mesh.Instances, run, mesh.RowStart[rowTo], output, ref written);
    }

    private void Flush(SpriteInstance[] instances, int from, int to, Span<SpriteInstance> output, ref int written)
    {
        if (to <= from)
            return;
        _total += to - from;
        var take = Math.Min(output.Length - written, to - from);
        if (take <= 0)
            return;
        instances.AsSpan(from, take).CopyTo(output.Slice(written, take));
        written += take;
    }

    private void Put(in SpriteInstance s, Span<SpriteInstance> output, ref int written)
    {
        _total++;
        if (written < output.Length)
            output[written++] = s;
    }

    private static bool TouchesCut(Chunk chunk, Cutaway cutaway)
    {
        var x0 = chunk.Coord.X * Chunk.SIZE;
        var y0 = chunk.Coord.Y * Chunk.SIZE;
        return !(cutaway.MaxX < x0 || cutaway.MinX >= x0 + Chunk.SIZE || cutaway.MaxY < y0 || cutaway.MinY >= y0 + Chunk.SIZE);
    }

    private static bool TouchesBuilding(Chunk chunk, StructureMap structure, int building)
    {
        if (building <= 0 || building > structure.BuildingCount)
            return false;
        ref readonly var b = ref structure[building];
        var x0 = chunk.Coord.X * Chunk.SIZE;
        var y0 = chunk.Coord.Y * Chunk.SIZE;
        return b.MaxX + 1 >= x0 && b.MinX < x0 + Chunk.SIZE && b.MaxY + 1 >= y0 && b.MinY < y0 + Chunk.SIZE;
    }

    /// <summary>
    /// Copies the visible rows of the player's level while it fades in after climbing to it: the sprites of the fading building get
    /// the fade as tint alpha (dithered by the shader), walls the cutaway holds down get their stub, as in <see cref="CopyCut"/>.
    /// </summary>
    private void CopyFading(Chunk chunk, Mesh mesh, int level, StructureMap structure, ViewCut view, Cutaway? cutaway, Span<SpriteInstance> output, ref int written, ref int hidden)
    {
        var x0 = chunk.Coord.X * Chunk.SIZE;
        var y0 = chunk.Coord.Y * Chunk.SIZE;
        var cutting = cutaway is { ActiveCount: > 0 } && cutaway.Level == level;
        for (var row = level * Chunk.SIZE; row < (level + 1) * Chunk.SIZE; row++)
        {
            if (!RowVisible(mesh, row))
                continue;
            var end = mesh.RowStart[row + 1];
            var run = mesh.RowStart[row];
            for (var i = run; i < end; i++)
            {
                var meta = mesh.Cell[i];
                var edge = (meta >> 10) & 3;
                var wx = x0 + (meta & Chunk.MASK);
                var wy = y0 + ((meta >> Chunk.SHIFT) & Chunk.MASK);
                var building = edge == 0 ? structure.BuildingAt(wx, wy) : structure.EdgeOwner(edge == 2 ? WallEdge.West : WallEdge.North, wx, wy);
                var alpha = view.LevelAlpha(building, level);
                var height = cutting && edge != 0 ? cutaway!.HeightAt(edge == 2 ? WallEdge.West : WallEdge.North, wx, wy) : Cutaway.FULL;
                if (alpha >= 1f && height >= Cutaway.FULL)
                    continue;
                Flush(mesh.Instances, run, i, output, ref written);
                run = i + 1;
                if (alpha <= 0f || (height < Cutaway.FULL && (meta & DOOR) != 0))
                {
                    hidden++;
                    continue;
                }

                var s = mesh.Instances[i];
                if (height < Cutaway.FULL)
                {
                    var axis = edge switch { 1 => SpriteInstance.AXIS_NORTH, 2 => SpriteInstance.AXIS_WEST, _ => SpriteInstance.AXIS_POST };
                    s.Cut = SpriteInstance.PackCut((uint)MathF.Round(height), axis, rim: true);
                }

                if (alpha < 1f)
                    s.Tint = (s.Tint & 0x00FFFFFFu) | (uint)(alpha * 255f) << 24;
                Put(s, output, ref written);
            }

            Flush(mesh.Instances, run, end, output, ref written);
        }
    }

    /// <summary>Copies the visible rows of the cutaway's level, writing the current stub into the walls the cutaway holds below full height.</summary>
    private void CopyCut(Chunk chunk, Mesh mesh, Cutaway cutaway, Span<SpriteInstance> output, ref int written)
    {
        var x0 = chunk.Coord.X * Chunk.SIZE;
        var y0 = chunk.Coord.Y * Chunk.SIZE;
        for (var row = cutaway.Level * Chunk.SIZE; row < (cutaway.Level + 1) * Chunk.SIZE; row++)
        {
            if (!RowVisible(mesh, row))
                continue;
            var end = mesh.RowStart[row + 1];
            var run = mesh.RowStart[row];
            for (var i = run; i < end; i++)
            {
                var meta = mesh.Cell[i];
                var edge = (meta >> 10) & 3;
                if (edge == 0)
                    continue;
                var wx = x0 + (meta & Chunk.MASK);
                var wy = y0 + ((meta >> Chunk.SHIFT) & Chunk.MASK);
                var height = cutaway.HeightAt(edge == 2 ? WallEdge.West : WallEdge.North, wx, wy);
                if (height >= Cutaway.FULL)
                    continue;
                Flush(mesh.Instances, run, i, output, ref written);
                run = i + 1;
                // A cut door keeps no stub: its two jambs alone stood up as slivers at the ends of the opening.
                if ((meta & DOOR) != 0)
                    continue;
                var axis = edge switch { 1 => SpriteInstance.AXIS_NORTH, 2 => SpriteInstance.AXIS_WEST, _ => SpriteInstance.AXIS_POST };
                var s = mesh.Instances[i];
                s.Cut = SpriteInstance.PackCut((uint)MathF.Round(height), axis, rim: true);
                Put(s, output, ref written);
            }

            Flush(mesh.Instances, run, end, output, ref written);
        }
    }

    /// <summary>Creates <paramref name="count"/> spare meshes with room for <paramref name="instances"/> sprites, so streaming after start does not allocate.</summary>
    public void Reserve(int count, int instances)
    {
        for (var i = 0; i < count; i++)
        {
            var mesh = new Mesh { Instances = new SpriteInstance[instances] };
            mesh.Cell = new ushort[instances];
            _spare.Push(mesh);
        }
    }

    /// <summary>Forgets the meshes of chunks that are no longer loaded (they go to the spare pool).</summary>
    public void Retain(WorldMap world)
    {
        _stale.Clear();
        foreach (var coord in _meshes.Keys)
        {
            if (!world.TryGetChunk(coord, out _))
                _stale.Add(coord);
        }

        foreach (var coord in _stale)
        {
            if (_meshes.Remove(coord, out var mesh))
                _spare.Push(mesh);
        }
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
            mesh = _spare.Count > 0 ? _spare.Pop() : new Mesh();
            mesh.Version = int.MinValue; // a reused mesh must rebuild whatever its old version was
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

        // Grow only: meshes are pooled across chunks, so a big array stays for the next dense chunk.
        if (mesh.Instances.Length < count)
        {
            mesh.Instances = new SpriteInstance[count + count / 4 + 16];
            mesh.Cell = new ushort[mesh.Instances.Length];
        }

        var output = mesh.Instances;
        var written = 0;
        var originX = chunk.Coord.X * Chunk.SIZE;
        var originY = chunk.Coord.Y * Chunk.SIZE;
        for (var level = 0; level < Chunk.LEVELS; level++)
        {
            if (level > chunk.HighestLevel)
            {
                for (var ly = 0; ly < Chunk.SIZE; ly++)
                    EndRow(mesh, level * Chunk.SIZE + ly, written, written);
            }
            else
            {
                for (var ly = 0; ly < Chunk.SIZE; ly++)
                {
                    var rowStart = written;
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

                    EndRow(mesh, level * Chunk.SIZE + ly, rowStart, written);
                }
            }

            mesh.LevelEnd[level] = written;
        }

        mesh.RowStart[ROWS] = written;
        mesh.Count = written;
        mesh.Version = chunk.Version;
    }

    private static void EndRow(Mesh mesh, int row, int from, int to)
    {
        mesh.RowStart[row] = from;
        float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
        for (var i = from; i < to; i++)
        {
            ref readonly var s = ref mesh.Instances[i];
            minX = MathF.Min(minX, s.X);
            minY = MathF.Min(minY, s.Y);
            maxX = MathF.Max(maxX, s.X + s.Width);
            maxY = MathF.Max(maxY, s.Y + s.Height);
        }

        var b = row * 4;
        (mesh.RowBox[b], mesh.RowBox[b + 1], mesh.RowBox[b + 2], mesh.RowBox[b + 3]) = (minX, minY, maxX, maxY);
    }

    private void Emit(SpriteInstance[] output, ushort[] cells, ref int written, ushort id, in SpriteRegion region, int wx, int wy, int level, int lx, int ly, int edge, uint flags)
    {
        var def = _tiles[id];
        var door = def.Kind == TileKind.Wall && !def.Solid && !def.Post;
        cells[written] = (ushort)(lx | ly << Chunk.SHIFT | edge << 10 | (door ? DOOR : 0));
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
            Cell = SpriteInstance.PackCell(wx, wy, level, edge),
        };
    }
}
