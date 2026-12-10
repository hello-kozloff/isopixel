namespace Game.World;

/// <summary>
/// Who sees what around the player (M5). Rooms only, no per-tile line of sight: the room is the set of roofed cells on the
/// player's level reachable without crossing a wall edge (doors count as walls here, they close the room). While the
/// player is inside a valid room, the walls in front of them (south and east of the room, toward the camera) fade out
/// and entities that are inside other roofed spaces are hidden. Outside, every entity under a roof is hidden.
/// Pure CPU, no allocation after construction, deterministic.
/// </summary>
public sealed class Visibility
{
    /// <summary>Cells the flood fill may reach from the player in each direction; a room that needs more is not a room.</summary>
    public const int RADIUS = 24;

    private const int SIDE = 2 * RADIUS + 1;

    private readonly bool[] _cells = new bool[SIDE * SIDE];
    private readonly int[] _queue = new int[SIDE * SIDE];
    private WorldMap? _world;
    private int _originX;
    private int _originY;
    private bool _inside;

    /// <summary>True while the player stands in a valid room (roofed, closed by walls, small enough).</summary>
    public bool Inside => _inside;

    /// <summary>True while room cells are kept: inside, or fading out after leaving.</summary>
    public bool HasRoom { get; private set; }

    /// <summary>False when there is no player to look through (free camera): everything is visible.</summary>
    public bool Enabled { get; private set; }

    /// <summary>Level of the room.</summary>
    public int Level { get; private set; }

    public int PlayerX { get; private set; }

    public int PlayerY { get; private set; }

    public int CellCount { get; private set; }

    /// <summary>Inclusive tile bounds of the room cells.</summary>
    public int MinX { get; private set; }

    public int MinY { get; private set; }

    public int MaxX { get; private set; }

    public int MaxY { get; private set; }

    /// <summary>How far the front walls have faded, 0 (solid) to 1 (fully cut away).</summary>
    public float Fade { get; private set; }

    /// <summary>Switches the whole feature off (free camera): everything is visible and nothing fades.</summary>
    public void Disable()
    {
        Enabled = false;
        _inside = false;
        ClearRoom();
        Fade = 0f;
    }

    /// <summary>Recomputes the room around the player's cell. Cheap enough to call when the cell changes and now and then for edits.</summary>
    public void Update(WorldMap world, int x, int y, int level)
    {
        _world = world;
        Enabled = true;
        PlayerX = x;
        PlayerY = y;
        if (!world.HasCeiling(x, y, level))
        {
            _inside = false; // keep the old cells until the fade finishes
            return;
        }

        if (!Flood(world, x, y, level))
        {
            _inside = false;
            ClearRoom();
            Fade = 0f;
            Enabled = false; // roofed but no closed room (open wall, huge hall, unloaded neighbour): show everything
            return;
        }

        _inside = true;
    }

    /// <summary>Moves <see cref="Fade"/> toward its target; clears the room once it has faded out.</summary>
    public void Step(float deltaSeconds, float seconds = 0.2f)
    {
        var target = _inside ? 1f : 0f;
        var step = deltaSeconds / seconds;
        Fade = Fade < target ? Math.Min(target, Fade + step) : Math.Max(target, Fade - step);
        if (!_inside && Fade <= 0f)
            ClearRoom();
    }

    /// <summary>True when the cell is part of the current room.</summary>
    public bool Contains(int x, int y)
    {
        if (!HasRoom)
            return false;
        var gx = x - _originX;
        var gy = y - _originY;
        return (uint)gx < SIDE && (uint)gy < SIDE && _cells[gy * SIDE + gx];
    }

    /// <summary>
    /// Whether a wall edge stands between the camera and the room's interior: a north wall below the player's row or a
    /// west wall right of the player's column, next to a room cell (or diagonal to one, for the corner post).
    /// </summary>
    public bool IsFrontWall(WallEdge edge, int x, int y, int level)
    {
        if (!HasRoom || level != Level)
            return false;
        return edge == WallEdge.North
            ? y > PlayerY && (Contains(x, y - 1) || Contains(x - 1, y - 1)) // the diagonal cell catches the corner post past the east wall
            : x > PlayerX && Contains(x - 1, y);
    }

    /// <summary>
    /// Whether an entity standing in this cell is seen from the player. Inside a room only that room and the open
    /// air are visible; outside, anything under a roof is not. Everything is visible without a player.
    /// </summary>
    public bool CanSee(int x, int y, int level)
    {
        if (!Enabled || _world is null)
            return true;
        if (!_world.HasCeiling(x, y, level))
            return true;
        return _inside && level == Level && Contains(x, y);
    }

    private void ClearRoom()
    {
        if (HasRoom)
            Array.Clear(_cells);
        HasRoom = false;
        CellCount = 0;
    }

    private bool Flood(WorldMap world, int startX, int startY, int level)
    {
        if (HasRoom)
            Array.Clear(_cells);
        _originX = startX - RADIUS;
        _originY = startY - RADIUS;
        Level = level;
        var head = 0;
        var tail = 0;
        var startCell = RADIUS * SIDE + RADIUS;
        _cells[startCell] = true;
        _queue[tail++] = startCell;
        MinX = MaxX = startX;
        MinY = MaxY = startY;
        HasRoom = true;
        while (head < tail)
        {
            var cell = _queue[head++];
            var cx = _originX + cell % SIDE;
            var cy = _originY + cell / SIDE;
            if (cx < MinX) MinX = cx;
            if (cx > MaxX) MaxX = cx;
            if (cy < MinY) MinY = cy;
            if (cy > MaxY) MaxY = cy;
            for (var dir = 0; dir < 4; dir++)
            {
                int nx = cx, ny = cy;
                ushort wall;
                switch (dir)
                {
                    case 0: nx++; wall = world.GetWall(nx, cy, level, WallEdge.West); break;
                    case 1: nx--; wall = world.GetWall(cx, cy, level, WallEdge.West); break;
                    case 2: ny++; wall = world.GetWall(cx, ny, level, WallEdge.North); break;
                    default: ny--; wall = world.GetWall(cx, cy, level, WallEdge.North); break;
                }

                if (wall != TileRegistry.EMPTY)
                    continue;
                var gx = nx - _originX;
                var gy = ny - _originY;
                if ((uint)gx >= SIDE || (uint)gy >= SIDE)
                {
                    ClearRoomAfterFailure();
                    return false;
                }

                var index = gy * SIDE + gx;
                if (_cells[index])
                    continue;
                if (!world.IsLoaded(nx, ny))
                {
                    ClearRoomAfterFailure();
                    return false;
                }

                if (!world.HasCeiling(nx, ny, level))
                    continue; // open to the sky (porch edge, missing wall): not part of the room
                _cells[index] = true;
                _queue[tail++] = index;
            }
        }

        CellCount = tail;
        return true;
    }

    private void ClearRoomAfterFailure()
    {
        Array.Clear(_cells);
        HasRoom = false;
        CellCount = 0;
    }
}
