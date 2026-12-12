using System.Runtime.CompilerServices;
using Isopixel.World;

namespace Isopixel.Modules.BuildingInteriors;

/// <summary>
/// Which levels are drawn, per building (M7.5, Project Zomboid B38+): levels above the player's level L are hidden only for the
/// player's own building and for buildings that collapse because they would cover the player or the room around them. A point
/// of interest (x, y) on L is covered by a building when one of its columns reaching level L+k lies at (x+3k-j, y+3k-j) for
/// j = 0..2, or one cell to either side on screen (a level up is three cells down the screen diagonal). Points of interest are the
/// player's cell, inside the cells of the player's room within 5 cells, and with a vision field the cells in sight of a 10x10 raster
/// (Project Zomboid B42). A collapsed building has its walls on L cut to stubs
/// (see <see cref="Cutaway.AddBuilding"/>) and its upper levels go in the same frame (no fade: the walls are cut at once, and upper
/// storeys fading after them read as a second step); it stays collapsed for <see cref="HoldSeconds"/>
/// after it stops covering, so walking back and forth does not flicker. State follows buildings across relabels by their seed
/// cell (see <see cref="Remap"/>). Pure CPU, deterministic, no allocation after construction.
/// </summary>
public sealed class ViewCut
{
    public const int ROOM_RADIUS = 5;

    /// <summary>Half the side of the raster of points of interest taken from the vision field.</summary>
    public const int POI_HALF = 5;

    private const int SLOTS = StructureMap.MAX_BUILDINGS + 1;

    private readonly float[] _alpha = new float[SLOTS];
    private readonly float[] _hold = new float[SLOTS];
    private readonly byte[] _covering = new byte[SLOTS];
    private readonly byte[] _hidden = new byte[SLOTS];
    // Walls of a collapsed building go down whole only while it covers a point of interest (or for the hold after); a building
    // collapsed only for a room peeked into keeps its walls and the cutaway cuts that room's front walls alone.
    private readonly byte[] _wallsDown = new byte[SLOTS];
    private readonly byte[] _oldWallsDown = new byte[SLOTS];
    private readonly Building[] _keys = new Building[SLOTS];
    private readonly float[] _oldAlpha = new float[SLOTS];
    private readonly float[] _oldHold = new float[SLOTS];
    private readonly byte[] _oldHidden = new byte[SLOTS];
    private readonly Building[] _oldKeys = new Building[SLOTS];
    private StructureMap? _structure;
    private long _relabels = -1;
    private float _revealTarget;
    private int _count;

    /// <summary><see cref="_covering"/> bits: the building covers a point of interest; it is collapsed for another reason (a cut room, the player's own).</summary>
    private const byte COVERS = 1;
    private const byte OPENED = 2;

    public ViewCut() => Array.Fill(_alpha, 1f);

    /// <summary>Default seconds a building stays collapsed after it stops covering the player.</summary>
    public const float DEFAULT_HOLD_SECONDS = 0.3f;

    /// <summary>Seconds a building stays collapsed after it stops covering (live tuning).</summary>
    public float HoldSeconds { get; set; } = DEFAULT_HOLD_SECONDS;

    /// <summary>False with no player to look through (free camera): everything is drawn.</summary>
    public bool Enabled { get; private set; }

    /// <summary>The player's level: levels up to it are always drawn.</summary>
    public int Level { get; private set; }

    /// <summary>The building the player stands in (0: outside).</summary>
    public int Own { get; private set; }

    /// <summary>Buildings collapsed now (own one not counted).</summary>
    public int CollapsedCount { get; private set; }

    /// <summary>Whether any building has hidden or fading levels.</summary>
    public bool AnyHidden { get; private set; }

    public StructureMap? Structure => _structure;

    /// <summary>
    /// The storey of the player's own building that fades after a level change, or -1: going up, the new level fades in (it is the
    /// player's level, drawn whole otherwise); going down, the level just left fades out (hidden at once otherwise).
    /// </summary>
    public int RevealLevel { get; private set; } = -1;

    /// <summary>Opacity of <see cref="RevealLevel"/> in <see cref="RevealBuilding"/>, 0..1.</summary>
    public float RevealAlpha { get; private set; } = 1f;

    public int RevealBuilding { get; private set; }

    /// <summary>
    /// How opaque the sprites of a building on a level are: the level fading after a level change, else <see cref="UpperAlpha"/> above the
    /// player's level and 1 at or below it.
    /// </summary>
    public float LevelAlpha(int building, int level)
    {
        if (!Enabled)
            return 1f;
        if (RevealLevel >= 0 && level == RevealLevel && building == RevealBuilding && building != 0)
            return RevealAlpha;
        return level <= Level ? 1f : UpperAlpha(building);
    }

    /// <summary>Inclusive cell bounds (plus one on the south-east, where a house's south and east walls stand) of the buildings with hidden or fading levels.</summary>
    public int HiddenMinX { get; private set; }

    public int HiddenMinY { get; private set; }

    public int HiddenMaxX { get; private set; }

    public int HiddenMaxY { get; private set; }

    public void Disable()
    {
        Enabled = false;
        AnyHidden = false;
        RevealLevel = -1;
        RevealAlpha = 1f;
    }

    /// <summary>
    /// Finds the buildings that cover the points of interest of a player in (x, y) on <paramref name="level"/>. <paramref name="structure"/>
    /// must be labelled on this level. The buildings of <paramref name="cutRooms"/> (structure map room ids, see <see cref="Cutaway.PickRooms"/>)
    /// collapse too. Returns true when the set of collapsed buildings changed (the cutaway targets must be refreshed).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public bool Update(StructureMap structure, int x, int y, int level, IVisibilityQuery? vision = null, ReadOnlySpan<int> cutRooms = default)
    {
        var wasEnabled = Enabled;
        var oldLevel = Level;
        Enabled = true;
        Remap(structure);
        Level = level;
        Array.Clear(_covering, 0, _count + 1);
        var room = structure.Level == level ? structure.RoomAt(x, y) : 0;
        Own = room != 0 ? structure.RoomBuilding(room) : 0;
        Cover(structure, x, y, level);
        if (room != 0)
        {
            for (var cy = y - ROOM_RADIUS; cy <= y + ROOM_RADIUS; cy++)
            {
                for (var cx = x - ROOM_RADIUS; cx <= x + ROOM_RADIUS; cx++)
                {
                    var dx = cx - x;
                    var dy = cy - y;
                    if (dx * dx + dy * dy <= ROOM_RADIUS * ROOM_RADIUS && structure.RoomAt(cx, cy) == room)
                        Cover(structure, cx, cy, level);
                }
            }
        }

        if (vision is { Enabled: true })
        {
            // Project Zomboid B42 points of interest: a 10x10 raster around the player along the screen's vertical band
            // (|dy - dx| < 4.5), without the north-west quadrant (behind the player on screen), only cells in sight.
            for (var dy = -POI_HALF; dy < POI_HALF; dy++)
            {
                for (var dx = -POI_HALF; dx < POI_HALF; dx++)
                {
                    if ((dx < 0 && dy < 0) || Math.Abs(dy - dx) > 4 || !vision.CanSee(x + dx, y + dy))
                        continue;
                    // A cell inside a building, seen through its door or window, does not collapse it: standing at a house's
                    // door, the house stayed opened up although the player was outside with their nose to the wall.
                    if (structure.BuildingAt(x + dx, y + dy) != 0)
                        continue;
                    Cover(structure, x + dx, y + dy, level);
                }
            }
        }

        // A room the cutaway opens up in another building (peeked into through a window or a door from outside) collapses that
        // building: its front walls go to stubs, so its upper storeys would float above them.
        foreach (var cutRoom in cutRooms)
        {
            var building = structure.Level == level ? structure.RoomBuilding(cutRoom) : 0;
            if (building != 0)
                _covering[building] |= OPENED;
        }

        if (Own != 0)
            _covering[Own] |= OPENED;
        if (wasEnabled && level != oldLevel && Own != 0)
        {
            // Latched: leaving the building or stepping into a merged neighbour during the fade must not end it with a pop.
            RevealLevel = Math.Max(level, oldLevel);
            RevealBuilding = Own;
            (RevealAlpha, _revealTarget) = level > oldLevel ? (0f, 1f) : (1f, 0f);
        }

        return Settle(0f);
    }

    /// <summary>Advances the hold timers and the upper-level fades. Returns true when the set of collapsed buildings changed.</summary>
    public bool Step(float deltaSeconds, float fadeSeconds)
    {
        if (!Enabled)
            return false;
        var changed = Settle(deltaSeconds);
        var step = fadeSeconds <= 0f ? 1f : deltaSeconds / fadeSeconds;
        if (RevealLevel >= 0)
        {
            RevealAlpha = RevealAlpha < _revealTarget ? MathF.Min(_revealTarget, RevealAlpha + step) : MathF.Max(_revealTarget, RevealAlpha - step);
            if (RevealAlpha == _revealTarget)
                (RevealLevel, RevealAlpha) = (-1, 1f);
        }

        var any = false;
        int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;
        for (var b = 1; b <= _count; b++)
        {
            // A collapse hides or shows the upper storeys at once, in step with the walls the cutaway cuts or raises.
            var a = _hidden[b] != 0 ? 0f : 1f;
            _alpha[b] = a;
            if (a >= 1f || _structure is null)
                continue;
            any = true;
            ref readonly var building = ref _structure[b];
            minX = Math.Min(minX, building.MinX);
            minY = Math.Min(minY, building.MinY);
            maxX = Math.Max(maxX, building.MaxX + 1);
            maxY = Math.Max(maxY, building.MaxY + 1);
        }

        AnyHidden = any;
        (HiddenMinX, HiddenMinY, HiddenMaxX, HiddenMaxY) = any ? (minX, minY, maxX, maxY) : (1, 1, 0, 0);
        return changed;
    }

    /// <summary>Whether building <paramref name="building"/> is collapsed (or is the player's own building).</summary>
    public bool IsCollapsed(int building) => Enabled && (uint)building <= (uint)_count && building != 0 && _hidden[building] != 0;

    /// <summary>
    /// Whether all of a collapsed building's walls on the player's level go down (<see cref="Cutaway.AddBuilding"/>): only while it covers
    /// a point of interest, and for the hold after. A building collapsed only because the player peeks into one of its rooms from
    /// outside keeps its walls: the cutaway opens that room like one the player stands in (before, the whole house dropped to stubs).
    /// </summary>
    public bool CutsWalls(int building) => IsCollapsed(building) && _wallsDown[building] != 0;

    /// <summary>How opaque the levels above <see cref="Level"/> of a building are, 0..1 (1 for building 0 and when disabled).</summary>
    public float UpperAlpha(int building) => Enabled && (uint)building <= (uint)_count ? (building == 0 ? 1f : _alpha[building]) : 1f;

    /// <summary>Whether something on (x, y, level) is drawn: levels up to the player's always, higher ones unless their building is (mostly) faded out.</summary>
    public bool IsDrawn(int x, int y, int level)
    {
        if (!Enabled || _structure is null || (level <= Level && level != RevealLevel))
            return true;
        return LevelAlpha(_structure.BuildingAt(x, y), level) >= 0.5f;
    }

    private void Cover(StructureMap structure, int x, int y, int level)
    {
        for (var k = 1; level + k < Chunk.LEVELS; k++)
        {
            for (var j = 0; j <= 2; j++)
            {
                var cx = x + 3 * k - j;
                var cy = y + 3 * k - j;
                Mark(structure, cx, cy, level + k);
                Mark(structure, cx + 1, cy - 1, level + k);
                Mark(structure, cx - 1, cy + 1, level + k);
            }
        }
    }

    private void Mark(StructureMap structure, int x, int y, int needLevel)
    {
        var b = structure.BuildingAt(x, y);
        if (b != 0 && structure.TopAt(x, y) >= needLevel)
            _covering[b] |= COVERS;
    }

    /// <summary>Covering buildings collapse at once; the others after their hold runs out. True when the hidden set changed.</summary>
    private bool Settle(float deltaSeconds)
    {
        var changed = false;
        var collapsed = 0;
        for (var b = 1; b <= _count; b++)
        {
            // Only covering a point of interest arms the hold, and never for the player's own building: a building opened for a cut
            // room (or the player's own) collapses and returns in the same frame as the cutaway's instant walls. Stepping out of the
            // door, the own building's hold dropped every wall for 0.3 s.
            var covers = (_covering[b] & COVERS) != 0 && b != Own;
            if (b == Own)
                _hold[b] = 0f;
            else if (covers)
                _hold[b] = HoldSeconds;
            else if (_hold[b] > 0f)
                _hold[b] = MathF.Max(0f, _hold[b] - deltaSeconds);
            var down = (byte)(covers || _hold[b] > 0f ? 1 : 0);
            if (down != _wallsDown[b])
            {
                _wallsDown[b] = down;
                changed = true;
            }

            var hidden = (byte)(_covering[b] != 0 || _hold[b] > 0f ? 1 : 0);
            if (hidden != _hidden[b])
            {
                _hidden[b] = hidden;
                _alpha[b] = hidden != 0 ? 0f : 1f;
                changed = true;
            }

            if (hidden != 0 && b != Own)
                collapsed++;
        }

        CollapsedCount = collapsed;
        return changed;
    }

    /// <summary>
    /// After a relabel, carries each building's state over to its new id. A building is found again by its seed cell (the first cell the
    /// scan labels, see <see cref="Building"/>), else by its bounds' corner (an edit removed the seed cell), else by the old building whose
    /// bounds hold the new seed (the window now clips it). Before M7.7 only the corner was compared: two buildings sharing a corner
    /// swapped states and a clipped building lost its collapse.
    /// </summary>
    private void Remap(StructureMap structure)
    {
        if (ReferenceEquals(structure, _structure) && structure.Relabels == _relabels)
            return;
        var oldCount = _count;
        var oldReveal = RevealBuilding;
        RevealBuilding = 0;
        Array.Copy(_alpha, _oldAlpha, oldCount + 1);
        Array.Copy(_hold, _oldHold, oldCount + 1);
        Array.Copy(_hidden, _oldHidden, oldCount + 1);
        Array.Copy(_wallsDown, _oldWallsDown, oldCount + 1);
        Array.Copy(_keys, _oldKeys, oldCount + 1);
        _structure = structure;
        _relabels = structure.Relabels;
        _count = structure.BuildingCount;
        for (var b = 1; b <= _count; b++)
        {
            ref readonly var building = ref structure[b];
            _keys[b] = building;
            _alpha[b] = 1f;
            _hold[b] = 0f;
            _hidden[b] = 0;
            _wallsDown[b] = 0;
            var o = Match(building, oldCount);
            if (o == 0)
                continue;
            _alpha[b] = _oldAlpha[o];
            _hold[b] = _oldHold[o];
            _hidden[b] = _oldHidden[o];
            _wallsDown[b] = _oldWallsDown[o];
            if (o == oldReveal)
                RevealBuilding = b;
        }
    }

    /// <summary>The old id of a building after a relabel (see <see cref="Remap"/>), 0 when none matches.</summary>
    private int Match(in Building building, int oldCount)
    {
        for (var o = 1; o <= oldCount; o++)
        {
            if (_oldKeys[o].SeedX == building.SeedX && _oldKeys[o].SeedY == building.SeedY)
                return o;
        }

        for (var o = 1; o <= oldCount; o++)
        {
            if (_oldKeys[o].MinX == building.MinX && _oldKeys[o].MinY == building.MinY)
                return o;
        }

        for (var o = 1; o <= oldCount; o++)
        {
            ref readonly var old = ref _oldKeys[o];
            if (building.SeedX >= old.MinX && building.SeedX <= old.MaxX && building.SeedY >= old.MinY && building.SeedY <= old.MaxY)
                return o;
        }

        return 0;
    }
}
