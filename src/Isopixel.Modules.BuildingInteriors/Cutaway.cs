using System.Runtime.CompilerServices;
using Isopixel.World;

namespace Isopixel.Modules.BuildingInteriors;

/// <summary>
/// Project Zomboid style wall cutaway (M7.5): the walls between the camera and the rooms the player is looking into drop to an
/// ankle-high stub. The cut rooms are the player's room plus the rooms of the cells within 1.5 cells ahead of the player (the
/// facing half-plane) that are in sight (see VisionField; without one: that the player reaches through an edge without a solid wall). A wall edge is cut when a
/// cell behind it (away from the camera) that the standing wall would cover on screen belongs to a cut room: a north edge at (x, y)
/// looks at (x-k, y-1-k), a west edge at (x-1-k, y-k), and both and a corner post at (x-1-k, y-1-k), k = 0..2. A wall is 96 art px,
/// three diagonals, tall: the first two diagonals are the cells across the edge, the third the cells off the edge's top corner
/// (x, y), whose centres the wall's end column covers up to three diagonals away (M7.7: before, a person in the corner of a room
/// beside a partition was half hidden by the next room's front wall). The cut is instant: an edge drops to the stub in the
/// frame it is first cut and stands whole again in the frame it stops being cut (no animation, no hold).
/// The cut has a shape on screen too (Project Zomboid B42): every cut room (and collapsed building) spans a window of screen x from
/// its leftmost to its rightmost corner; overlapping windows merge. An edge is cut only inside the window holding its centre, and
/// inside the stretch of its wall line that is cut (it stops at a standing wall of the same line); at both ends the cut line rises
/// through a rounded corner of <see cref="CornerRadius"/> into a vertical edge (see <see cref="WallCutState"/>), so the front walls
/// of a room end in a rounded notch at the room's left and right corners, and a partition that runs on past them is cut only in front of the room.
/// Heights live in a 256x256 torus of world cells (no shifting when the player moves); only
/// edges below full height are visited.
/// Pure CPU, deterministic, no allocation after construction.
/// </summary>
public sealed class Cutaway
{
    /// <summary>Default art pixels of wall a cut edge keeps above its base (the stub).</summary>
    public const float STUB = 10f;

    /// <summary>Height of a whole wall, art pixels: at or above this an edge is drawn uncut.</summary>
    public const float FULL = WallCut.FULL;

    /// <summary>How many diagonals behind a wall a cut-room cell makes it cut (k = 0..DEPTH-1).</summary>
    public const int DEPTH = 3;

    /// <summary>Default radius of the rounded corners at the ends of a cut window, art pixels.</summary>
    public const float CORNER_RADIUS = 8f;

    /// <summary>Art pixels of screen x per cell step along x - y: half the 64 px tile width (Isopixel.Core.Iso.IsoProjection.TILE_WIDTH).</summary>
    public const float HALF_TILE = 32f;

    /// <summary>How far a run of cut edges is followed along its wall line to find where it ends, edges.</summary>
    private const int MAX_RUN = 64;

    private const int MAX_WINDOWS = 64;
    private const float UNBOUNDED = 1e9f;


    private const int TORUS = 256;
    private const int TORUS_MASK = TORUS - 1;
    private const int MAX_ROOMS = 16;
    private const int MAX_EDGES = 8192;

    private readonly TileRegistry _tiles;
    private readonly float[] _height = new float[TORUS * TORUS * 2];
    private readonly byte[] _target = new byte[TORUS * TORUS * 2];
    private readonly byte[] _active = new byte[TORUS * TORUS * 2];
    // Cut window of each edge, screen art pixel x (kept while an edge that is no longer cut rises).
    private readonly float[] _spanLeft = new float[TORUS * TORUS * 2];
    private readonly float[] _spanRight = new float[TORUS * TORUS * 2];
    private readonly float[] _windowLeft = new float[MAX_WINDOWS];
    private readonly float[] _windowRight = new float[MAX_WINDOWS];
    private int _windowCount;
    private bool _spansDirty;
    private WorldMap? _world;
    private readonly int[] _targetX = new int[MAX_EDGES];
    private readonly int[] _targetY = new int[MAX_EDGES];
    private readonly byte[] _targetAxis = new byte[MAX_EDGES];
    private readonly int[] _activeX = new int[MAX_EDGES];
    private readonly int[] _activeY = new int[MAX_EDGES];
    private readonly byte[] _activeAxis = new byte[MAX_EDGES];
    private readonly int[] _rooms = new int[MAX_ROOMS];
    private int _targetCount;
    private int _activeCount;

    public Cutaway(TileRegistry tiles)
    {
        _tiles = tiles;
        Array.Fill(_height, FULL);
    }

    /// <summary>Art pixels a cut edge keeps (live tuning; 0..<see cref="FULL"/>).</summary>
    public float StubHeight { get; set; } = STUB;

    /// <summary>Radius of the rounded corners where a cut ends at its window's left and right edges, art pixels (live tuning; 0: square).</summary>
    public float CornerRadius { get; set; } = CORNER_RADIUS;

    /// <summary>Merged cut windows (screen art pixel x ranges, sorted left to right), as of the last <see cref="Step"/>.</summary>
    public int WindowCount => _windowCount;

    /// <summary>A merged cut window, see <see cref="WindowCount"/>.</summary>
    public (float Left, float Right) Window(int index) => (_windowLeft[index], _windowRight[index]);

    /// <summary>Level the cut edges are on.</summary>
    public int Level { get; private set; }

    /// <summary>Rooms (structure map ids) whose front walls are cut.</summary>
    public ReadOnlySpan<int> Rooms => _rooms.AsSpan(0, RoomCount);

    public int RoomCount { get; private set; }

    /// <summary>Edges whose target is the stub.</summary>
    public int TargetCount => _targetCount;

    /// <summary>Edges below full height (cut or moving): the ones the mesh copy has to patch.</summary>
    public int ActiveCount => _activeCount;

    /// <summary>Inclusive cell bounds of the active edges (empty when there are none: MinX &gt; MaxX).</summary>
    public int MinX { get; private set; } = 1;

    public int MinY { get; private set; } = 1;

    public int MaxX { get; private set; }

    public int MaxY { get; private set; }

    /// <summary>Clears every target, so all walls rise back up (free camera, feature switched off).</summary>
    public void Clear()
    {
        ClearTargets();
        RoomCount = 0;
    }

    /// <summary>
    /// Picks the cut rooms and the edges to cut for a player in cell (<paramref name="x"/>, <paramref name="y"/>) on
    /// <paramref name="level"/> facing world (<paramref name="forwardX"/>, <paramref name="forwardY"/>), each -1..1.
    /// <paramref name="structure"/> must be labelled on this level. With a <paramref name="vision"/> a room ahead counts when its
    /// cell is in sight (a window or a door the player faces lets them peek into the room behind it); without one, when the player
    /// can step there.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public void Update(WorldMap world, StructureMap structure, int x, int y, int level, int forwardX, int forwardY, IVisibilityQuery? vision = null)
    {
        PickRooms(world, structure, x, y, level, forwardX, forwardY, vision);
        CutRooms(world, structure);
    }

    /// <summary>
    /// The first half of <see cref="Update"/>: picks the cut rooms (<see cref="Rooms"/>) without touching the edges, so the view
    /// cut can collapse the buildings of rooms peeked into from outside before the edges are cut (see <see cref="CutRooms"/>).
    /// </summary>
    public void PickRooms(WorldMap world, StructureMap structure, int x, int y, int level, int forwardX, int forwardY, IVisibilityQuery? vision = null)
    {
        RoomCount = 0;
        if (level != Level)
            Reset();

        Level = level;
        if (structure.Level != level)
            return;

        AddRoom(structure.RoomAt(x, y));
        for (var dy = -1; dy <= 1; dy++)
        {
            for (var dx = -1; dx <= 1; dx++)
            {
                if ((dx | dy) == 0 || dx * forwardX + dy * forwardY <= 0)
                    continue;
                var room = structure.RoomAt(x + dx, y + dy);
                var reachable = vision is { Enabled: true } ? vision.CanSee(x + dx, y + dy) : Reaches(world, x, y, dx, dy, level);
                if (room != 0 && reachable)
                    AddRoom(room);
            }
        }
    }

    /// <summary>Targets the edges in front of the rooms <see cref="PickRooms"/> picked (the second half of <see cref="Update"/>).</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public void CutRooms(WorldMap world, StructureMap structure)
    {
        ClearTargets();
        _world = world;
        var level = Level;
        if (structure.Level != level)
            return;
        for (var r = 0; r < RoomCount; r++)
        {
            var room = _rooms[r];
            var (minX, minY, maxX, maxY) = structure.RoomBounds(room);
            var left = float.MaxValue;
            var right = float.MinValue;
            for (var cy = minY; cy <= maxY; cy++)
            {
                for (var cx = minX; cx <= maxX; cx++)
                {
                    if (structure.RoomAt(cx, cy) != room)
                        continue;
                    // A cell's diamond spans screen x (cx - cy - 1) .. (cx - cy + 1) half tiles: its west and east corners.
                    left = MathF.Min(left, (cx - cy - 1) * HALF_TILE);
                    right = MathF.Max(right, (cx - cy + 1) * HALF_TILE);
                    for (var k = 0; k < DEPTH; k++)
                    {
                        // The edges in front of (cx, cy) toward the camera: inverses of the rules in the summary.
                        TryTarget(world, cx + k, cy + 1 + k, level, WallEdge.North, false);
                        TryTarget(world, cx + 1 + k, cy + k, level, WallEdge.West, false);
                        // The walls whose end and the posts that stand on the corner point (cx + 1 + k, cy + 1 + k).
                        TryTarget(world, cx + 1 + k, cy + 1 + k, level, WallEdge.North, null);
                        TryTarget(world, cx + 1 + k, cy + 1 + k, level, WallEdge.West, null);
                    }
                }
            }

            AddWindow(left, right);
        }
    }

    /// <summary>
    /// Adds every wall edge on <see cref="Level"/> that belongs to <paramref name="building"/> (see <see cref="StructureMap.EdgeOwner"/>):
    /// a collapsed building drops all its walls on the player's level to stubs. Call after <see cref="Update"/>.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public void AddBuilding(WorldMap world, StructureMap structure, int building)
    {
        if (building == 0)
            return;
        ref readonly var b = ref structure[building];
        _world = world;
        // All of a collapsed building's walls go down, so at its own corners no standing wall takes the rounded rise: the window
        // reaches a corner radius past them and the cut stays a plain stub up to the building's ends (a lone sliver stood there).
        var pad = MathF.Max(CornerRadius, 0f) + 1f;
        AddWindow((b.MinX - b.MaxY - 1) * HALF_TILE - pad, (b.MaxX - b.MinY + 1) * HALF_TILE + pad);
        for (var y = b.MinY; y <= b.MaxY + 1; y++)
        {
            for (var x = b.MinX; x <= b.MaxX + 1; x++)
            {
                if (world.GetWall(x, y, Level, WallEdge.North) != TileRegistry.EMPTY && structure.EdgeOwner(WallEdge.North, x, y) == building)
                    Target(x, y, WallEdge.North);
                if (world.GetWall(x, y, Level, WallEdge.West) != TileRegistry.EMPTY && structure.EdgeOwner(WallEdge.West, x, y) == building)
                    Target(x, y, WallEdge.West);
            }
        }
    }

    /// <summary>
    /// Applies the targets: a cut edge stands at the stub, an edge no longer cut is whole again and leaves the active list, both at
    /// once (the cut has no animation and no hold). Then refreshes the bounds and the cut windows.
    /// </summary>
    public void Step()
    {
        var stub = Math.Clamp(StubHeight, 0f, FULL);
        int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;
        for (var i = 0; i < _activeCount; i++)
        {
            var slot = Slot(_activeX[i], _activeY[i], _activeAxis[i]);
            if (_target[slot] == 0)
            {
                // No longer cut: whole again, off the active list (swap with the last). Its neighbours' runs now end at it.
                _active[slot] = 0;
                _height[slot] = FULL;
                _spansDirty = true;
                _activeCount--;
                _activeX[i] = _activeX[_activeCount];
                _activeY[i] = _activeY[_activeCount];
                _activeAxis[i] = _activeAxis[_activeCount];
                i--;
                continue;
            }

            _height[slot] = stub;
            minX = Math.Min(minX, _activeX[i]);
            minY = Math.Min(minY, _activeY[i]);
            maxX = Math.Max(maxX, _activeX[i]);
            maxY = Math.Max(maxY, _activeY[i]);
        }

        if (_activeCount == 0)
            (MinX, MinY, MaxX, MaxY) = (1, 1, 0, 0);
        else
            (MinX, MinY, MaxX, MaxY) = (minX, minY, maxX, maxY);
        if (_spansDirty)
            ResolveSpans();
    }

    /// <summary>
    /// The cut of an edge for the renderer: its current height and its cut window (see the summary). Corner posts are north edges.
    /// Only meaningful on <see cref="Level"/> and for edges near the player.
    /// </summary>
    public WallCutState CutAt(WallSlot slot, int x, int y)
    {
        if (slot == WallSlot.None)
            return WallCutState.Uncut;
        var index = Slot(x, y, (byte)slot.Edge());
        return _active[index] != 0 ? new WallCutState(_height[index], _spanLeft[index], _spanRight[index]) : WallCutState.Uncut;
    }

    /// <summary>
    /// Current height of the wall on an edge, art pixels above its base: &lt; <see cref="FULL"/> when cut or moving. Corner posts
    /// are north edges. Only meaningful on <see cref="Level"/> and for edges near the player (the torus wraps every 256 cells).
    /// </summary>
    public float HeightAt(WallEdge edge, int x, int y)
    {
        var slot = Slot(x, y, (byte)edge);
        return _active[slot] != 0 ? _height[slot] : FULL;
    }

    /// <summary>Current height of the wall in a slot (see the other overload); <see cref="FULL"/> for a cell.</summary>
    public float HeightAt(WallSlot slot, int x, int y) => slot == WallSlot.None ? FULL : HeightAt(slot.Edge(), x, y);

    /// <summary>Whether the edge is targeted to the stub.</summary>
    public bool IsCut(WallEdge edge, int x, int y) => _target[Slot(x, y, (byte)edge)] != 0;

    /// <summary>Adds a cut window (screen art pixel x); <see cref="ResolveSpans"/> merges the overlapping ones.</summary>
    private void AddWindow(float left, float right)
    {
        if (left > right || _windowCount == MAX_WINDOWS)
            return;
        _windowLeft[_windowCount] = left;
        _windowRight[_windowCount] = right;
        _windowCount++;
        _spansDirty = true;
    }

    /// <summary>Sorts the windows by their left end and merges the ones that overlap or touch (two cut rooms side by side form one notch).</summary>
    private void MergeWindows()
    {
        for (var i = 1; i < _windowCount; i++)
        {
            var l = _windowLeft[i];
            var r = _windowRight[i];
            var j = i - 1;
            for (; j >= 0 && _windowLeft[j] > l; j--)
            {
                _windowLeft[j + 1] = _windowLeft[j];
                _windowRight[j + 1] = _windowRight[j];
            }

            _windowLeft[j + 1] = l;
            _windowRight[j + 1] = r;
        }

        var count = 0;
        for (var i = 0; i < _windowCount; i++)
        {
            if (count > 0 && _windowLeft[i] <= _windowRight[count - 1])
            {
                _windowRight[count - 1] = MathF.Max(_windowRight[count - 1], _windowRight[i]);
                continue;
            }

            _windowLeft[count] = _windowLeft[i];
            _windowRight[count] = _windowRight[i];
            count++;
        }

        _windowCount = count;
    }

    /// <summary>
    /// Gives every active edge its cut window: the merged window holding the centre of its front face, narrowed to the run of cut edges
    /// along its wall line (see <see cref="Run"/>). An edge whose centre lies in no window (one rising after its room stopped being cut)
    /// keeps the window it had.
    /// </summary>
    private void ResolveSpans()
    {
        _spansDirty = false;
        MergeWindows();
        var world = _world;
        for (var i = 0; i < _activeCount; i++)
        {
            var x = _activeX[i];
            var y = _activeY[i];
            var edge = (WallEdge)_activeAxis[i];
            var post = false;
            if (world is not null)
            {
                var wall = world.GetWall(x, y, Level, edge);
                post = wall != TileRegistry.EMPTY && _tiles[wall].Post;
            }

            // A north face spans x - y .. x - y + 1 half tiles, a west face x - y - 1 .. x - y, a post stands on x - y.
            var centre = (x - y + (post ? 0f : edge == WallEdge.North ? 0.5f : -0.5f)) * HALF_TILE;
            var w = FindWindow(centre);
            if (w < 0)
                continue;
            var left = _windowLeft[w];
            var right = _windowRight[w];
            if (!post && world is not null)
            {
                var (runLeft, runRight) = Run(world, x, y, edge);
                left = MathF.Max(left, runLeft);
                right = MathF.Min(right, runRight);
            }

            var slot = Slot(x, y, (byte)edge);
            _spanLeft[slot] = left;
            _spanRight[slot] = right;
        }
    }

    private int FindWindow(float x)
    {
        for (var i = 0; i < _windowCount; i++)
        {
            if (_windowLeft[i] <= x && x <= _windowRight[i])
                return i;
        }

        return -1;
    }

    /// <summary>
    /// Screen x of the ends of the run of cut edges along the wall line of (x, y). A run ends at a standing wall of the same line (the
    /// cut rounds off against it) and where the line itself ends (no wall, or a corner post) at a corner no other cut wall goes on from:
    /// there the cut rounds off on the cut wall's own end (the end of a facade beside an uncut neighbour, a room's far corner). Where a cut
    /// wall or a cut post goes on from that corner (the front corner of a room, a partition meeting a cut facade) the cut turns the
    /// corner, so the run is unbounded there and the window decides.
    /// </summary>
    private (float Left, float Right) Run(WorldMap world, int x, int y, WallEdge edge)
    {
        var left = -UNBOUNDED;
        var right = UNBOUNDED;
        // A north line runs right with +x; a west line runs left with +y.
        var north = edge == WallEdge.North;
        var (sx, sy) = north ? (-1, 0) : (0, 1);
        for (var i = 1; i <= MAX_RUN; i++)
        {
            var (nx, ny) = (x + sx * i, y + sy * i);
            var state = LineState(world, nx, ny, edge);
            if (state == 0)
                continue;
            // The left end of the last cut edge: the point (nx + 1, y) of a north line, (x, ny) of a west line.
            var (px, py) = north ? (nx + 1, y) : (x, ny);
            if (state > 0 || !CutGoesOn(world, px, py, nx, ny, edge))
                left = (px - py) * HALF_TILE;
            break;
        }

        for (var i = 1; i <= MAX_RUN; i++)
        {
            var (nx, ny) = (x - sx * i, y - sy * i);
            var state = LineState(world, nx, ny, edge);
            if (state == 0)
                continue;
            // The right end of the last cut edge: the point (nx, y) of a north line, (x, ny + 1) of a west line.
            var (px, py) = north ? (nx, y) : (x, ny + 1);
            if (state > 0 || !CutGoesOn(world, px, py, nx, ny, edge))
                right = (px - py) * HALF_TILE;
            break;
        }

        return (left, right);
    }

    /// <summary>
    /// Whether the cut goes on from the corner point (<paramref name="px"/>, <paramref name="py"/>) where a cut wall line ends: a cut post
    /// in the line's next slot (<paramref name="nx"/>, <paramref name="ny"/>) or a cut wall of the other axis meeting the point.
    /// </summary>
    private bool CutGoesOn(WorldMap world, int px, int py, int nx, int ny, WallEdge edge)
    {
        if (IsCutWall(world, nx, ny, edge))
            return true;
        return edge == WallEdge.North
            ? IsCutWall(world, px, py - 1, WallEdge.West) || IsCutWall(world, px, py, WallEdge.West)
            : IsCutWall(world, px - 1, py, WallEdge.North) || IsCutWall(world, px, py, WallEdge.North);
    }

    private bool IsCutWall(WorldMap world, int x, int y, WallEdge edge) =>
        world.GetWall(x, y, Level, edge) != TileRegistry.EMPTY && _active[Slot(x, y, (byte)edge)] != 0;

    /// <summary>-1: the wall line ends at this edge (no wall or a post); 0: a cut (active) edge; 1: a standing wall.</summary>
    private int LineState(WorldMap world, int x, int y, WallEdge edge)
    {
        var wall = world.GetWall(x, y, Level, edge);
        if (wall == TileRegistry.EMPTY || _tiles[wall].Post)
            return -1;
        return _active[Slot(x, y, (byte)edge)] != 0 ? 0 : 1;
    }

    private void AddRoom(int room)
    {
        if (room == 0 || RoomCount == MAX_ROOMS)
            return;
        for (var i = 0; i < RoomCount; i++)
        {
            if (_rooms[i] == room)
                return;
        }

        _rooms[RoomCount++] = room;
    }

    /// <summary>Whether the player steps from their cell to the neighbour (dx, dy) without crossing a solid wall (a diagonal needs one open L path).</summary>
    private bool Reaches(WorldMap world, int x, int y, int dx, int dy, int level)
    {
        if (dx == 0 || dy == 0)
            return Open(world, x, y, dx, dy, level);
        return (Open(world, x, y, dx, 0, level) && Open(world, x + dx, y, 0, dy, level))
            || (Open(world, x, y, 0, dy, level) && Open(world, x, y + dy, dx, 0, level));
    }

    /// <summary>Whether the edge between (x, y) and its orthogonal neighbour (x+dx, y+dy) has no solid wall.</summary>
    private bool Open(WorldMap world, int x, int y, int dx, int dy, int level)
    {
        var wall = dx != 0
            ? world.GetWall(dx > 0 ? x + 1 : x, y, level, WallEdge.West)
            : world.GetWall(x, dy > 0 ? y + 1 : y, level, WallEdge.North);
        return wall == TileRegistry.EMPTY || !_tiles[wall].Solid;
    }

    /// <summary>Targets the edge when it holds a wall tile (only a post or only a wall when <paramref name="post"/> is given).</summary>
    private void TryTarget(WorldMap world, int x, int y, int level, WallEdge edge, bool? post)
    {
        var wall = world.GetWall(x, y, level, edge);
        if (wall == TileRegistry.EMPTY || (post is { } p && _tiles[wall].Post != p))
            return;
        Target(x, y, edge);
    }

    private void Target(int x, int y, WallEdge edge)
    {
        var slot = Slot(x, y, (byte)edge);
        if (_target[slot] != 0 || _targetCount == MAX_EDGES)
            return;
        _target[slot] = 1;
        _targetX[_targetCount] = x;
        _targetY[_targetCount] = y;
        _targetAxis[_targetCount] = (byte)edge;
        _targetCount++;
        _spansDirty = true;
        if (_active[slot] == 0 && _activeCount < MAX_EDGES)
        {
            _active[slot] = 1;
            _height[slot] = FULL;
            _spanLeft[slot] = -UNBOUNDED;
            _spanRight[slot] = UNBOUNDED;
            _activeX[_activeCount] = x;
            _activeY[_activeCount] = y;
            _activeAxis[_activeCount] = (byte)edge;
            _activeCount++;
        }
    }

    /// <summary>
    /// Snaps every edge back to full height and empties the active list. The heights are keyed by (x, y) only, so after a level change
    /// the old level's edges must not go on animating or be read as the new level's walls at the same cells; the storey fade
    /// (<see cref="ViewCut.RevealLevel"/>) covers the switch.
    /// </summary>
    private void Reset()
    {
        for (var i = 0; i < _activeCount; i++)
        {
            var slot = Slot(_activeX[i], _activeY[i], _activeAxis[i]);
            _active[slot] = 0;
            _height[slot] = FULL;
        }

        _activeCount = 0;
        (MinX, MinY, MaxX, MaxY) = (1, 1, 0, 0);
    }

    private void ClearTargets()
    {
        _windowCount = 0;
        _spansDirty = true;
        for (var i = 0; i < _targetCount; i++)
        {
            var slot = Slot(_targetX[i], _targetY[i], _targetAxis[i]);
            _target[slot] = 0;
        }
        _targetCount = 0;
    }

    private static int Slot(int x, int y, byte axis) => (((y & TORUS_MASK) << 8 | (x & TORUS_MASK)) << 1) | axis;
}
