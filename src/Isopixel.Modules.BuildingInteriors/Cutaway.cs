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
/// beside a partition was half hidden by the next room's front wall). Each cut edge animates on its own
/// between the full wall and the stub, so moving to another room lowers and raises walls edge by edge instead of swapping.
/// An edge that stops being cut waits <see cref="HoldSeconds"/> before it rises, so turning back and forth in a doorway does not pump
/// the walls of the room beside it up and down. Heights live in a 256x256 torus of world cells (no shifting when the player moves); only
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


    private const int TORUS = 256;
    private const int TORUS_MASK = TORUS - 1;
    private const int MAX_ROOMS = 16;
    private const int MAX_EDGES = 8192;

    private readonly TileRegistry _tiles;
    private readonly float[] _height = new float[TORUS * TORUS * 2];
    private readonly byte[] _target = new byte[TORUS * TORUS * 2];
    private readonly byte[] _active = new byte[TORUS * TORUS * 2];
    private readonly float[] _hold = new float[TORUS * TORUS * 2];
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

    /// <summary>Default seconds a cut wall stays down after it stops being cut, so turning in a doorway does not pump the walls.</summary>
    public const float DEFAULT_HOLD_SECONDS = 0.3f;

    /// <summary>Art pixels a cut edge keeps (live tuning; 0..<see cref="FULL"/>).</summary>
    public float StubHeight { get; set; } = STUB;

    /// <summary>Seconds an edge that is no longer cut stays down before it rises (live tuning).</summary>
    public float HoldSeconds { get; set; } = DEFAULT_HOLD_SECONDS;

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
        var level = Level;
        if (structure.Level != level)
            return;
        for (var r = 0; r < RoomCount; r++)
        {
            var room = _rooms[r];
            var (minX, minY, maxX, maxY) = structure.RoomBounds(room);
            for (var cy = minY; cy <= maxY; cy++)
            {
                for (var cx = minX; cx <= maxX; cx++)
                {
                    if (structure.RoomAt(cx, cy) != room)
                        continue;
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

    /// <summary>Moves every active edge toward its target (stub or full) at a speed that takes <paramref name="seconds"/> for the whole way.</summary>
    public void Step(float deltaSeconds, float seconds)
    {
        var stub = Math.Clamp(StubHeight, 0f, FULL);
        var speed = seconds <= 0f ? float.MaxValue : (FULL - stub) / seconds;
        var move = speed * deltaSeconds;
        int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;
        for (var i = 0; i < _activeCount; i++)
        {
            var slot = Slot(_activeX[i], _activeY[i], _activeAxis[i]);
            var stepMove = move;
            if (_target[slot] != 0)
            {
                _hold[slot] = HoldSeconds;
            }
            else if (_hold[slot] > 0f)
            {
                _hold[slot] -= deltaSeconds;
                // Only the part of the step after the hold ran out moves the wall.
                stepMove = _hold[slot] > 0f ? 0f : MathF.Min(move, speed * -_hold[slot]);
            }

            var goal = _target[slot] != 0 || _hold[slot] > 0f ? stub : FULL;
            var h = _height[slot];
            h = h < goal ? MathF.Min(goal, h + stepMove) : MathF.Max(goal, h - stepMove);
            _height[slot] = h;
            if (h >= FULL)
            {
                // Back to full height: drop it from the active list (swap with the last).
                _active[slot] = 0;
                _activeCount--;
                _activeX[i] = _activeX[_activeCount];
                _activeY[i] = _activeY[_activeCount];
                _activeAxis[i] = _activeAxis[_activeCount];
                i--;
                continue;
            }

            minX = Math.Min(minX, _activeX[i]);
            minY = Math.Min(minY, _activeY[i]);
            maxX = Math.Max(maxX, _activeX[i]);
            maxY = Math.Max(maxY, _activeY[i]);
        }

        if (_activeCount == 0)
            (MinX, MinY, MaxX, MaxY) = (1, 1, 0, 0);
        else
            (MinX, MinY, MaxX, MaxY) = (minX, minY, maxX, maxY);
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
        if (_active[slot] == 0 && _activeCount < MAX_EDGES)
        {
            _active[slot] = 1;
            _height[slot] = FULL;
            _hold[slot] = HoldSeconds;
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
            _hold[slot] = 0f;
        }

        _activeCount = 0;
        (MinX, MinY, MaxX, MaxY) = (1, 1, 0, 0);
    }

    private void ClearTargets()
    {
        for (var i = 0; i < _targetCount; i++)
            _target[Slot(_targetX[i], _targetY[i], _targetAxis[i])] = 0;
        _targetCount = 0;
    }

    private static int Slot(int x, int y, byte axis) => (((y & TORUS_MASK) << 8 | (x & TORUS_MASK)) << 1) | axis;
}
