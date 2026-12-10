namespace Game.World;

/// <summary>
/// Who sees what around the player. The player's room comes from a <see cref="StructureMap"/> (no radius limit, open and large
/// rooms work). While the player stands in a room, the walls in front of them (south and east of the room, toward the camera)
/// fade out and entities that are inside other roofed spaces are hidden. Outside, every entity under a roof is hidden.
/// Pure CPU, no allocation after construction, deterministic.
/// </summary>
public sealed class Visibility
{
    private StructureMap? _structure;
    private StructureMap? _own;
    private WorldMap? _world;
    private int _room;
    private bool _inside;

    /// <summary>True while the player stands in a room.</summary>
    public bool Inside => _inside;

    /// <summary>True while room cells are kept: inside, or fading out after leaving.</summary>
    public bool HasRoom { get; private set; }

    /// <summary>False when there is no player to look through (free camera): everything is visible.</summary>
    public bool Enabled { get; private set; }

    /// <summary>Level of the room.</summary>
    public int Level { get; private set; }

    /// <summary>Room id in the structure map.</summary>
    public int Room => HasRoom ? _room : 0;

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

    /// <summary>Labels the structures around the player with a private <see cref="StructureMap"/>, then updates (for tests and simple hosts).</summary>
    public void Update(WorldMap world, int x, int y, int level)
    {
        _own ??= new StructureMap();
        _own.Invalidate();
        _own.Update(world, x, y, level);
        Update(world, _own, x, y, level);
    }

    /// <summary>Takes the player's room from <paramref name="structure"/>, which must be labelled for this position and level.</summary>
    public void Update(WorldMap world, StructureMap structure, int x, int y, int level)
    {
        _world = world;
        _structure = structure;
        Enabled = true;
        PlayerX = x;
        PlayerY = y;
        var room = structure.Level == level ? structure.RoomAt(x, y) : 0;
        if (room == 0)
        {
            _inside = false; // keep the old cells until the fade finishes
            return;
        }

        _room = room;
        Level = level;
        HasRoom = true;
        _inside = true;
        CellCount = structure.RoomSize(room);
        (MinX, MinY, MaxX, MaxY) = structure.RoomBounds(room);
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
    public bool Contains(int x, int y) => HasRoom && _structure is not null && _structure.RoomAt(x, y) == _room;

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
        HasRoom = false;
        _room = 0;
        CellCount = 0;
    }
}
