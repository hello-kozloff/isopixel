namespace Game.World;

/// <summary>
/// Who sees what around the player. The player's room comes from a <see cref="StructureMap"/> (no radius limit, open and large
/// rooms work). While the player stands in a room, entities that are inside other roofed spaces are hidden; outside, every
/// entity under a roof is hidden. The walls in front of the room are cut by <see cref="Cutaway"/>.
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

    /// <summary>True while the player stands in a room (same as <see cref="Inside"/>).</summary>
    public bool HasRoom => _inside;

    /// <summary>Per-building level cut: entities on levels it hides are not visible either (null: no level cut).</summary>
    public ViewCut? View { get; set; }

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

    /// <summary>Switches the whole feature off (free camera): everything is visible and nothing fades.</summary>
    public void Disable()
    {
        Enabled = false;
        _inside = false;
        ClearRoom();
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
            _inside = false;
            ClearRoom();
            return;
        }

        _room = room;
        Level = level;
        _inside = true;
        CellCount = structure.RoomSize(room);
        (MinX, MinY, MaxX, MaxY) = structure.RoomBounds(room);
    }

    /// <summary>True when the cell is part of the current room.</summary>
    public bool Contains(int x, int y) => HasRoom && _structure is not null && _structure.RoomAt(x, y) == _room;

    /// <summary>
    /// Whether an entity standing in this cell is seen from the player. Inside a room only that room and the open
    /// air are visible; outside, anything under a roof is not. Everything is visible without a player.
    /// </summary>
    public bool CanSee(int x, int y, int level)
    {
        if (!Enabled || _world is null)
            return true;
        if (View is not null && !View.IsDrawn(x, y, level))
            return false;
        if (!_world.HasCeiling(x, y, level))
            return true;
        return _inside && level == Level && Contains(x, y);
    }

    private void ClearRoom()
    {
        _inside = false;
        _room = 0;
        CellCount = 0;
    }
}
