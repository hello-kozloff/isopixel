using Isopixel.Core.Iso;
using Isopixel.World;

namespace Isopixel.Render;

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
        public int JoinStamp;
        public readonly int[] LevelEnd = new int[Chunk.LEVELS];

        /// <summary>First instance of each row (level * SIZE + local y); the last entry is the count. Instances are emitted level by level, row by row.</summary>
        public readonly int[] RowStart = new int[ROWS + 1];

        /// <summary>Screen box of each row's instances, art pixels: min x, min y, max x, max y (empty rows: min &gt; max).</summary>
        public readonly float[] RowBox = new float[ROWS * 4];

        /// <summary>Per instance: local x | local y &lt;&lt; 5 | <see cref="WallSlot"/> &lt;&lt; 10 | door &lt;&lt; 12 | joint &lt;&lt; 13, so the cutaway and the view cut can find walls and their owners.</summary>
        public ushort[] Cell = [];
    }

    private const int ROWS = Chunk.LEVELS * Chunk.SIZE;

    /// <summary>Bit of &lt;c&gt;Mesh.Cell&lt;/c&gt; marking a door (a wall that is neither solid nor a post).</summary>
    private const int DOOR = 1 << 12;

    /// <summary>Bit of <c>Mesh.Cell</c> marking a post the mesher added to close an outer corner (see <see cref="PostAt"/>): no wall stands on its own edge.</summary>
    private const int JOINT = 1 << 13;

    private readonly TileRegistry _tiles;
    private readonly TileTag _door;
    private readonly SpriteRegion[] _regions;
    private readonly SpriteRegion[] _westRegions;
    private readonly SpriteRegion[]? _cornerRegions;
    private readonly SpriteRegion[]? _postRegions;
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
        : this(tiles, regions, westRegions, null, null)
    {
    }

    /// <summary>
    /// As the other constructor, and joins wall corners (see <see cref="TileDef.SpriteCorner"/>, <see cref="TileDef.SpritePost"/>):
    /// <paramref name="cornerRegions"/> and <paramref name="postRegions"/> hold the corner and post sprite per wall id (length Count + 1,
    /// used for walls that name one); null joins no inner corners or closes no outer corners.
    /// </summary>
    public ChunkMeshCache(TileRegistry tiles, SpriteRegion[] regions, SpriteRegion[] westRegions, SpriteRegion[]? cornerRegions, SpriteRegion[]? postRegions)
    {
        if (regions.Length != tiles.Count + 1 || westRegions.Length != tiles.Count + 1
            || (cornerRegions is not null && cornerRegions.Length != tiles.Count + 1) || (postRegions is not null && postRegions.Length != tiles.Count + 1))
            throw new ArgumentException("Need one region per tile id plus a placeholder at index 0", nameof(regions));
        _tiles = tiles;
        tiles.TryTag("door", out _door); // the default tag (no door) when the content has none
        _regions = regions;
        _westRegions = westRegions;
        _cornerRegions = cornerRegions;
        _postRegions = postRegions;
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
        Collect(world, output, originX, originY, visibleWidth, visibleHeight, maxLevel, default(NoWallCut), out total);

    /// <summary>As the other overload, and cuts the walls <paramref name="walls"/> holds below full height down to their current stub (in the copy; the cached meshes stay whole).</summary>
    public int Collect<TWall>(WorldMap world, Span<SpriteInstance> output, float originX, float originY, float visibleWidth, float visibleHeight, int maxLevel, in TWall walls, out int total)
        where TWall : struct, IWallCut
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
            if (walls.Active && walls.Level <= top && walls.Touches(chunk.Coord.X * Chunk.SIZE, chunk.Coord.Y * Chunk.SIZE, Chunk.SIZE))
            {
                CopyRows(mesh, 0, walls.Level * Chunk.SIZE, output, ref written);
                CopyPatched(chunk, mesh, walls.Level, false, default(NoLevelCut), walls, output, ref written, ref hidden);
                CopyRows(mesh, (walls.Level + 1) * Chunk.SIZE, (top + 1) * Chunk.SIZE, output, ref written);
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
    /// Per-building level cut (M7.5): levels up to <see cref="ILevelCut.Level"/> are copied whole (the viewer's level patched by the
    /// wall cut; lower levels are darkened by the shader, see <see cref="SceneView.DimBelow"/>); higher levels are copied per instance, leaving out or fading the
    /// tiles and walls the level cut hides (<see cref="ILevelCut.Alpha"/>: by owner, so south and east walls and posts go with their
    /// house). Without an enabled level cut everything is drawn. Rows of a chunk whose screen box misses the
    /// viewport are skipped; the output (mapped GPU memory) is written strictly in order, patched instances changed on the way.
    /// </summary>
    public int Collect<TLevel, TWall>(WorldMap world, Span<SpriteInstance> output, float originX, float originY, float visibleWidth, float visibleHeight, in TLevel levels, in TWall walls, out int total)
        where TLevel : struct, ILevelCut
        where TWall : struct, IWallCut
    {
        if (!levels.Enabled)
            return Collect(world, output, originX, originY, visibleWidth, visibleHeight, Chunk.LEVELS - 1, walls, out total);

        var written = 0;
        var hidden = 0;
        SetView(originX, originY, visibleWidth, visibleHeight);
        var level = Math.Clamp(levels.Level, 0, Chunk.LEVELS - 1);
        foreach (var chunk in world.Chunks)
        {
            if (chunk.HighestLevel < 0 || !Touches(chunk, originX, originY, visibleWidth, visibleHeight))
                continue;

            var mesh = GetMesh(world, chunk);
            if (level > 0)
                CopyRows(mesh, 0, level * Chunk.SIZE, output, ref written);
            var fading = levels.RevealLevel == level && levels.RevealAlpha < 1f && levels.RevealTouches(chunk.Coord.X * Chunk.SIZE, chunk.Coord.Y * Chunk.SIZE, Chunk.SIZE);
            if (fading || (walls.Active && walls.Level == level && walls.Touches(chunk.Coord.X * Chunk.SIZE, chunk.Coord.Y * Chunk.SIZE, Chunk.SIZE)))
                CopyPatched(chunk, mesh, level, fading, levels, walls, output, ref written, ref hidden);
            else
                CopyRows(mesh, level * Chunk.SIZE, (level + 1) * Chunk.SIZE, output, ref written);

            var levelEnd = mesh.LevelEnd[level];
            if (mesh.Count == levelEnd)
                continue;
            var x0 = chunk.Coord.X * Chunk.SIZE;
            var y0 = chunk.Coord.Y * Chunk.SIZE;
            if (!levels.HiddenTouches(x0, y0, Chunk.SIZE))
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
                    var wx = x0 + (meta & Chunk.MASK);
                    var wy = y0 + ((meta >> Chunk.SHIFT) & Chunk.MASK);
                    var alpha = levels.Alpha((WallSlot)((meta >> 10) & 3), wx, wy, row / Chunk.SIZE);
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
                    s.Tint = (s.Tint & 0x00FFFFFFu) | (uint)(alpha * 255f) << 24;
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

    /// <summary>
    /// Copies the visible rows of <paramref name="level"/>, patching instances on the way: while <paramref name="fading"/> the sprites of a
    /// building fading on this level (<see cref="ILevelCut.Alpha"/>, after a level change) get the fade as tint alpha (dithered by the
    /// shader); walls the <paramref name="walls"/> cut holds below full height get their current stub, cut window and corner radius (a cut
    /// door whose slab lies inside the window keeps none: its two jambs alone stood up as slivers at the ends of the opening, so it is cut to
    /// the floor with no cap and shows only its doorway's outline, or goes whole without an opening; one at the window's end is cut to
    /// the floor and keeps only the rounded rise). Untouched runs go out as block copies.
    /// </summary>
    private void CopyPatched<TLevel, TWall>(Chunk chunk, Mesh mesh, int level, bool fading, in TLevel levels, in TWall walls, Span<SpriteInstance> output, ref int written, ref int hidden)
        where TLevel : struct, ILevelCut
        where TWall : struct, IWallCut
    {
        var x0 = chunk.Coord.X * Chunk.SIZE;
        var y0 = chunk.Coord.Y * Chunk.SIZE;
        var cutting = walls.Active && walls.Level == level;
        var radius = cutting ? (uint)Math.Clamp(MathF.Round(walls.CornerRadius), 0f, SpriteInstance.MAX_CUT_RADIUS) : 0u;
        for (var row = level * Chunk.SIZE; row < (level + 1) * Chunk.SIZE; row++)
        {
            if (!RowVisible(mesh, row))
                continue;
            var end = mesh.RowStart[row + 1];
            var run = mesh.RowStart[row];
            for (var i = run; i < end; i++)
            {
                var meta = mesh.Cell[i];
                var slot = (WallSlot)((meta >> 10) & 3);
                if (slot == WallSlot.None && !fading)
                    continue;
                var wx = x0 + (meta & Chunk.MASK);
                var wy = y0 + ((meta >> Chunk.SHIFT) & Chunk.MASK);
                var alpha = fading ? levels.Alpha(slot, wx, wy, level) : 1f;
                var cut = !cutting ? WallCutState.Uncut : (meta & JOINT) != 0 ? JointCut(walls, wx, wy) : walls.CutAt(slot, wx, wy);
                var height = cut.Height;
                if (alpha >= 1f && height >= WallCut.FULL)
                    continue;
                Flush(mesh.Instances, run, i, output, ref written);
                run = i + 1;
                var s = mesh.Instances[i];
                var anchorX = s.X + s.Width / 2f;
                // A cut door inside the window goes whole (its jambs alone stood up as slivers); one at the window's end, within a
                // corner radius of it, is cut to the floor instead, so its jamb beside the standing wall carries the rounded rise.
                // One with an opening stays, cut to the floor with no cap: only the outline of its doorway shows.
                var doorAtEnd = false;
                var doorInside = false;
                if (height < WallCut.FULL && (meta & DOOR) != 0)
                {
                    if (SlabInside(slot, anchorX, cut.Left + radius, cut.Right - radius))
                    {
                        if (s.Opening == 0)
                            continue;
                        doorInside = true;
                    }
                    else
                    {
                        doorAtEnd = true;
                    }
                }

                if (alpha <= 0f)
                {
                    hidden++;
                    continue;
                }

                if (height < WallCut.FULL)
                {
                    s.Cut = SpriteInstance.PackCut(doorAtEnd || doorInside ? 0u : (uint)MathF.Round(height), slot, rim: !doorInside, radius);
                    s.CutSpan = SpriteInstance.PackCutSpan(cut.Left, cut.Right, anchorX);
                }

                if (alpha < 1f)
                    s.Tint = (s.Tint & 0x00FFFFFFu) | (uint)(alpha * 255f) << 24;
                Put(s, output, ref written);
            }

            Flush(mesh.Instances, run, end, output, ref written);
        }
    }

    /// <summary>
    /// The cut of a post the mesher added in cell (x, y): the world has no wall there, so it follows the two walls it joins. It is cut
    /// when both are (at the higher of their stubs, across both their windows), and stands whole beside a standing wall.
    /// </summary>
    private static WallCutState JointCut<TWall>(in TWall walls, int x, int y)
        where TWall : struct, IWallCut
    {
        var north = walls.CutAt(WallSlot.North, x - 1, y);
        var west = walls.CutAt(WallSlot.West, x, y - 1);
        if (north.Height >= WallCut.FULL || west.Height >= WallCut.FULL)
            return WallCutState.Uncut;
        return new WallCutState(MathF.Max(north.Height, west.Height), MathF.Min(north.Left, west.Left), MathF.Max(north.Right, west.Right));
    }

    /// <summary>Whether the front face of a wall in <paramref name="slot"/> anchored at <paramref name="anchorX"/> lies inside the cut window (a north wall runs right of its anchor, a west wall left of it).</summary>
    private static bool SlabInside(WallSlot slot, float anchorX, float left, float right)
    {
        var lo = slot == WallSlot.West ? anchorX - IsoProjection.TILE_HEIGHT : anchorX;
        var hi = slot == WallSlot.West ? anchorX : anchorX + IsoProjection.TILE_HEIGHT;
        return left <= lo && hi <= right;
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
        var joinStamp = JoinStamp(world, chunk.Coord);
        if (mesh.Version != chunk.Version || mesh.LightStamp != lightStamp || mesh.JoinStamp != joinStamp)
        {
            Rebuild(world, chunk, mesh, lit);
            mesh.LightStamp = lightStamp;
            mesh.JoinStamp = joinStamp;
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
            else if (PostAt(world, chunk, i & Chunk.MASK, (i >> Chunk.SHIFT) & Chunk.MASK, i >> (2 * Chunk.SHIFT)) != TileRegistry.EMPTY)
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
                            Emit(output, mesh.Cell, ref written, id, _regions[id], wx, wy, level, lx, ly, WallSlot.None, flags);
                        if (wallNorth is not null && wallNorth[index] != TileRegistry.EMPTY)
                            Emit(output, mesh.Cell, ref written, wallNorth[index], _regions[wallNorth[index]], wx, wy, level, lx, ly, _tiles[wallNorth[index]].Post ? WallSlot.Post : WallSlot.North, flags);
                        if (wallWest is not null && wallWest[index] != TileRegistry.EMPTY)
                        {
                            // The inner corner: the north wall of this cell owns the corner square, the west wall draws without it.
                            var west = wallWest[index];
                            var corner = _cornerRegions is not null && _tiles[west].SpriteCorner is not null
                                && wallNorth is not null && wallNorth[index] != TileRegistry.EMPTY;
                            Emit(output, mesh.Cell, ref written, west, corner ? _cornerRegions![west] : _westRegions[west], wx, wy, level, lx, ly, WallSlot.West, flags);
                        }
                        else if (PostAt(world, chunk, lx, ly, level) is var post and not TileRegistry.EMPTY)
                        {
                            Emit(output, mesh.Cell, ref written, post, _postRegions![post], wx, wy, level, lx, ly, WallSlot.Post, flags, joint: true);
                        }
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

    /// <summary>
    /// The wall whose post closes the outer corner at the top corner of a cell, or empty: a north wall ending there from -x and a west wall
    /// ending there from -y (the neighbours may be in the chunks to the west and north), the cell having no wall of its own on either edge
    /// (its north or west wall already covers the corner square). The north wall's post wins, then the west wall's; walls without a post
    /// sprite, and posts placed by hand, join nothing.
    /// </summary>
    private ushort PostAt(WorldMap world, Chunk chunk, int lx, int ly, int level)
    {
        if (_postRegions is null)
            return TileRegistry.EMPTY;
        var index = Chunk.Index(lx, ly, level);
        if ((chunk.WallNorth is { } own && own[index] != TileRegistry.EMPTY) || (chunk.WallWest is { } ownWest && ownWest[index] != TileRegistry.EMPTY))
            return TileRegistry.EMPTY;
        var wx = chunk.Coord.X * Chunk.SIZE + lx;
        var wy = chunk.Coord.Y * Chunk.SIZE + ly;
        var west = ly > 0 ? chunk.GetWall(WallEdge.West, lx, ly - 1, level) : world.GetWall(wx, wy - 1, level, WallEdge.West);
        if (west == TileRegistry.EMPTY || _tiles[west].Post)
            return TileRegistry.EMPTY;
        var north = lx > 0 ? chunk.GetWall(WallEdge.North, lx - 1, ly, level) : world.GetWall(wx - 1, wy, level, WallEdge.North);
        if (north == TileRegistry.EMPTY || _tiles[north].Post)
            return TileRegistry.EMPTY;
        if (_tiles[north].SpritePost is not null)
            return north;
        return _tiles[west].SpritePost is not null ? west : TileRegistry.EMPTY;
    }

    /// <summary>Fingerprint of the chunks west and north of a chunk, whose walls close posts on its edge rows; 0 when no wall joins.</summary>
    private int JoinStamp(WorldMap world, ChunkCoord coord)
    {
        if (_postRegions is null)
            return 0;
        var west = world.TryGetChunk(new ChunkCoord(coord.X - 1, coord.Y), out var w) ? w.Version + 1 : 0;
        var north = world.TryGetChunk(new ChunkCoord(coord.X, coord.Y - 1), out var n) ? n.Version + 1 : 0;
        return unchecked((17 * 31 + west) * 31 + north);
    }

    /// <summary>Adds one sprite instance. A <paramref name="joint"/> post, added to close a corner, carries no opening and is no door, whatever the wall it comes from.</summary>
    private void Emit(SpriteInstance[] output, ushort[] cells, ref int written, ushort id, in SpriteRegion region, int wx, int wy, int level, int lx, int ly, WallSlot slot, uint flags, bool joint = false)
    {
        var def = _tiles[id];
        var door = !joint && def.Has(_door);
        cells[written] = (ushort)(lx | ly << Chunk.SHIFT | (int)slot << 10 | (door ? DOOR : 0) | (joint ? JOINT : 0));
        var (sx, sy) = IsoProjection.ToScreen(wx, wy, level);
        output[written++] = new SpriteInstance
        {
            X = sx - region.Width / 2f,
            Y = sy + def.OffsetY,
            Width = region.Width,
            Height = region.Height,
            Opening = SpriteInstance.PackOpening(joint ? null : def.Opening),
            U0 = region.U0,
            V0 = region.V0,
            U1 = region.U1,
            V1 = region.V1,
            Layer = region.Page,
            Depth = IsoProjection.DepthKey(wx, wy, level, def.Layer),
            Tint = SpriteInstance.WHITE,
            Flags = flags,
            Cell = SpriteInstance.PackCell(wx, wy, level, slot),
        };
    }
}
