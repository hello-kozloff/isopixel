using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Isopixel.Modules.BuildingInteriors;
using Isopixel.Modules.CharacterVisibility;
using Isopixel.Render;

namespace Isopixel.Modules.FogOfWar;

/// <summary>
/// What the sprite shader needs of the line of sight (M7.5): one byte per cell of a <see cref="SIDE"/> x <see cref="SIDE"/> window
/// around the player, packed four to a uint for a storage buffer: 2 in sight now, 1 seen before, 0 never seen. The shader dims seen
/// cells (x0.45, desaturated) and nearly blacks out unseen ones, on the player's level only, without touching the mesh cache. Updated
/// only when the vision field recomputes: the window's origin snaps to 16 cells, so usually only the vision field's square changes
/// (cells that were visible become seen, cells in sight become visible); a moved origin or level rebuilds it from the seen memory.
/// The shader does not read the states but a shade per cell (<see cref="ShadeAt"/>: 0 never seen, 128 seen, 255 in sight) that
/// <see cref="Animate"/> moves toward the state over <see cref="FadeSeconds"/>, so cells at the cone edge, behind a door frame or across
/// a level change fade instead of switching in one frame. No allocation after construction.
/// </summary>
public sealed class SightWindow
{
    /// <summary>
    /// Cells per side. At zoom 1 on a Retina screen (3200x1800 art px) the screen corners are 53 cells from the player, and roofs of
    /// higher storeys sit three cells further per level; with the origin snapped to 16 cells the margin around the player is 80..96
    /// cells (M7.7: 128 left only 48..64, so remembered ground at the corners went black in a hard square).
    /// </summary>
    public const int SIDE = SightMask.SIDE;
    public const byte UNSEEN = 0;
    public const byte SEEN = 1;
    public const byte VISIBLE = 2;

    /// <summary>Seconds a cell's shade takes from never seen to in sight (half that from seen to in sight; live tuning).</summary>
    public float FadeSeconds { get; set; } = VisibilityTuning.SIGHT_FADE;

    private const int SNAP = 16;

    private const int AREA = SIDE * SIDE;

    // One state byte per cell (UNSEEN, SEEN, VISIBLE), row-major from the origin.
    private readonly byte[] _state = new byte[AREA];

    // What the GPU reads, as is (bytes in the order unpacking four to a little-endian uint gives): the cells' shades, then the second
    // half for other buildings (see ShadePacked). Nothing is repacked per frame.
    private readonly byte[] _shade = new byte[2 * AREA];
    private readonly byte[] _scratch = new byte[AREA];
    private bool _animating;

    // Grid cells (inclusive) that may still have to move toward their state: grown by Set, shrunk by Animate.
    private int _dirtyMinX = SIDE;
    private int _dirtyMinY = SIDE;
    private int _dirtyMaxX = -1;
    private int _dirtyMaxY = -1;
    private StructureMap? _structure;
    private int _own;
    private long _relabels = -1;
    private int _visionX;
    private int _visionY;

    public SightWindow()
    {
        // Compile the rarely called loops at load time (AggressiveOptimization compiles on first call: 1..2 ms each in a frame otherwise).
        Pack();
        ShiftShade(0, 0);
        Animate(0f);
    }

    /// <summary>World cell of the window's top-left corner.</summary>
    public int OriginX { get; private set; }

    public int OriginY { get; private set; }

    public int Level { get; private set; }

    /// <summary>False without a player to see through: the shader then leaves every cell alone.</summary>
    public bool Enabled { get; private set; }

    /// <summary>Bumped on every rebuild, so per-frame GPU copies can skip unchanged data.</summary>
    public int Version { get; private set; }

    /// <summary>The states, four cells to a uint (little-endian: the first cell in the low byte).</summary>
    public ReadOnlySpan<uint> Packed => MemoryMarshal.Cast<byte, uint>(_state);

    /// <summary>
    /// The shade of every cell (row-major from the origin, four per uint) for the GPU, see the class summary; then, in a second
    /// <see cref="SIDE"/> x <see cref="SIDE"/> half, the shade of buildings other than the player's: a cell of one takes at least the
    /// brightest shade of the cells around it (its roof is lit when a facade is), a cell on its south or east side the brightest shade
    /// along that side (the walls standing there are shaded as one facade).
    /// </summary>
    public ReadOnlySpan<uint> ShadePacked => MemoryMarshal.Cast<byte, uint>(_shade);

    /// <summary>The window as the renderer takes it (see <see cref="SpriteRenderer.SetSight"/>).</summary>
    public SightMask Mask => new(ShadePacked, Version, OriginX, OriginY, Level);

    /// <summary>Shade of a cell, 0..255 (see the class summary); 0 outside the window.</summary>
    public byte ShadeAt(int x, int y)
    {
        var gx = x - OriginX;
        var gy = y - OriginY;
        return (uint)gx >= SIDE || (uint)gy >= SIDE ? (byte)0 : _shade[gy * SIDE + gx];
    }

    /// <summary>
    /// Moves every cell's shade toward its state by one frame. The first build after <see cref="Disable"/> starts settled; a rebuild for
    /// another origin carries the shades of the cells both windows hold.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public void Animate(float deltaSeconds)
    {
        if (!_animating || !Enabled)
            return;
        var step = FadeSeconds <= 0f ? 255 : Math.Max(1, (int)(255f * deltaSeconds / FadeSeconds));
        // Only the cells whose state changed since they last settled can move (usually the vision field's square, not the window).
        int minX = SIDE, minY = SIDE, maxX = -1, maxY = -1;
        for (var gy = _dirtyMinY; gy <= _dirtyMaxY; gy++)
        {
            var row = gy * SIDE;
            for (var gx = _dirtyMinX; gx <= _dirtyMaxX; gx++)
            {
                var index = row + gx;
                var target = Target(index);
                var shade = _shade[index];
                if (shade == target)
                    continue;
                shade = shade < target ? (byte)Math.Min(target, shade + step) : (byte)Math.Max(target, shade - step);
                _shade[index] = shade;
                if (shade == target)
                    continue;
                minX = Math.Min(minX, gx);
                maxX = Math.Max(maxX, gx);
                minY = Math.Min(minY, gy);
                maxY = Math.Max(maxY, gy);
            }
        }

        (_dirtyMinX, _dirtyMinY, _dirtyMaxX, _dirtyMaxY) = (minX, minY, maxX, maxY);
        Pack();
        _animating = maxX >= 0;
        Version++;
    }

    /// <summary>Marks every cell as possibly moving (a rebuild or a shifted window).</summary>
    private void DirtyAll() => (_dirtyMinX, _dirtyMinY, _dirtyMaxX, _dirtyMaxY) = (0, 0, SIDE - 1, SIDE - 1);

    private static ReadOnlySpan<byte> Shades => [0, 128, 255];

    private byte Target(int index) => Shades[_state[index]];

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void Pack()
    {
        _shade.AsSpan(0, AREA).CopyTo(_shade.AsSpan(AREA));
        if (_structure is not { BuildingCount: > 0 } structure)
            return;

        // Other buildings (not the player's own): every cell takes the brightest shade on the ring of cells around the building (roofs,
        // inside walls), and each cell on the ring south and east of it the brightest shade along that side, so a facade (the walls the
        // camera sees, standing on those cells) is shaded as a whole instead of in stripes cell by cell.
        for (var b = 1; b <= structure.BuildingCount; b++)
        {
            if (b == _own)
                continue;
            ref readonly var building = ref structure[b];
            byte ring = 0, south = 0, east = 0;
            // The ring leaves out the four diagonal corner cells: from there no wall of the building is seen face on.
            for (var x = building.MinX; x <= building.MaxX; x++)
                ring = Math.Max(ring, Math.Max(ShadeAt(x, building.MinY - 1), ShadeAt(x, building.MaxY + 1)));
            for (var y = building.MinY; y <= building.MaxY; y++)
                ring = Math.Max(ring, Math.Max(ShadeAt(building.MinX - 1, y), ShadeAt(building.MaxX + 1, y)));
            // The facade cells: per column the cell south of the building's southernmost cell, per row the cell east of its easternmost
            // one (an L-shaped building has facade cells in its notch too, not only on its bounds' south row and east column).
            for (var x = building.MinX; x <= building.MaxX; x++)
            {
                var y = SouthEdge(structure, b, x, building.MinY, building.MaxY);
                if (y >= 0)
                    south = Math.Max(south, ShadeAt(x, y + 1));
            }

            for (var y = building.MinY; y <= building.MaxY; y++)
            {
                var x = EastEdge(structure, b, y, building.MinX, building.MaxX);
                if (x >= 0)
                    east = Math.Max(east, ShadeAt(x + 1, y));
            }

            for (var y = building.MinY; y <= building.MaxY; y++)
            {
                for (var x = building.MinX; x <= building.MaxX; x++)
                {
                    if (structure.BuildingAt(x, y) == b)
                        Raise(x, y, ring);
                }
            }

            for (var x = building.MinX; x <= building.MaxX; x++)
            {
                var y = SouthEdge(structure, b, x, building.MinY, building.MaxY);
                if (y >= 0 && structure.BuildingAt(x, y + 1) == 0)
                    Raise(x, y + 1, south);
            }

            for (var y = building.MinY; y <= building.MaxY; y++)
            {
                var x = EastEdge(structure, b, y, building.MinX, building.MaxX);
                if (x >= 0 && structure.BuildingAt(x + 1, y) == 0)
                    Raise(x + 1, y, east);
            }
        }

    }

    /// <summary>The southernmost cell of building <paramref name="b"/> in column <paramref name="x"/>, or -1.</summary>
    private static int SouthEdge(StructureMap structure, int b, int x, int minY, int maxY)
    {
        for (var y = maxY; y >= minY; y--)
        {
            if (structure.BuildingAt(x, y) == b)
                return y;
        }

        return -1;
    }

    /// <summary>The easternmost cell of building <paramref name="b"/> in row <paramref name="y"/>, or -1.</summary>
    private static int EastEdge(StructureMap structure, int b, int y, int minX, int maxX)
    {
        for (var x = maxX; x >= minX; x--)
        {
            if (structure.BuildingAt(x, y) == b)
                return x;
        }

        return -1;
    }

    private void Raise(int x, int y, byte shade)
    {
        var gx = x - OriginX;
        var gy = y - OriginY;
        if ((uint)gx < SIDE && (uint)gy < SIDE)
            _shade[AREA + gy * SIDE + gx] = Math.Max(_shade[AREA + gy * SIDE + gx], shade);
    }

    public void Disable()
    {
        if (!Enabled)
            return;
        Enabled = false;
        Version++;
    }

    /// <summary>Brings the window up to date after the vision field recomputed (see the class summary).</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public void Update(VisionField vision, SeenMemory seen, StructureMap? structure = null)
    {
        var originX = ((vision.CenterX - SIDE / 2) >> 4) << 4;
        var originY = ((vision.CenterY - SIDE / 2) >> 4) << 4;
        var own = structure?.BuildingAt(vision.CenterX, vision.CenterY) ?? 0;
        var relabels = structure?.Relabels ?? -1;
        var buildingsChanged = vision.Level > 0 && (structure != _structure || own != _own || relabels != _relabels);
        (_structure, _own, _relabels) = (structure, own, relabels);
        if (!Enabled || originX != OriginX || originY != OriginY || vision.Level != Level || buildingsChanged)
        {
            Build(vision, seen);
            return;
        }

        Version++;
        _animating = true;
        // The previous square: what was in sight is now only seen.
        for (var gy = 0; gy < VisionField.SIDE; gy++)
        {
            for (var gx = 0; gx < VisionField.SIDE; gx++)
            {
                if (StateAt(_visionX + gx, _visionY + gy) == VISIBLE && !Exempt(_visionX + gx, _visionY + gy))
                    Set(_visionX + gx, _visionY + gy, SEEN);
            }
        }

        MarkVisible(vision);
    }

    /// <summary>Rebuilds the whole window from the vision field and the seen memory.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public void Build(VisionField vision, SeenMemory seen)
    {
        var settled = !Enabled;
        var oldX = OriginX;
        var oldY = OriginY;
        Enabled = true;
        Version++;
        OriginX = ((vision.CenterX - SIDE / 2) >> 4) << 4;
        OriginY = ((vision.CenterY - SIDE / 2) >> 4) << 4;
        Level = vision.Level;
        if (!settled && (OriginX != oldX || OriginY != oldY))
            ShiftShade(OriginX - oldX, OriginY - oldY);
        Array.Clear(_state);
        DirtyAll();
        for (var gy = 0; gy < SIDE; gy++)
        {
            var y = OriginY + gy;
            for (var gx = 0; gx < SIDE; gx++)
            {
                var x = OriginX + gx;
                if (Exempt(x, y))
                    Set(x, y, VISIBLE);
                else if (seen.IsSeen(x, y, Level))
                    Set(x, y, SEEN);
            }
        }

        MarkVisible(vision);
        if (settled)
        {
            for (var index = 0; index < SIDE * SIDE; index++)
                _shade[index] = Target(index);
            Pack();
            _animating = false;
            (_dirtyMinX, _dirtyMinY, _dirtyMaxX, _dirtyMaxY) = (SIDE, SIDE, -1, -1);
        }
        else
        {
            _animating = true;
        }
    }

    /// <summary>Moves the shades with the window; cells new to it (80 cells or more from the player, off screen) start at never seen.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void ShiftShade(int dx, int dy)
    {
        for (var gy = 0; gy < SIDE; gy++)
        {
            for (var gx = 0; gx < SIDE; gx++)
            {
                var sx = gx + dx;
                var sy = gy + dy;
                _scratch[gy * SIDE + gx] = (uint)sx < SIDE && (uint)sy < SIDE ? _shade[sy * SIDE + sx] : (byte)0;
            }
        }

        _scratch.CopyTo(_shade, 0);
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void MarkVisible(VisionField vision)
    {
        (_visionX, _visionY) = (vision.OriginX, vision.OriginY);
        for (var gy = 0; gy < VisionField.SIDE; gy++)
        {
            for (var gx = 0; gx < VisionField.SIDE; gx++)
            {
                if (vision.CanSee(_visionX + gx, _visionY + gy) || Exempt(_visionX + gx, _visionY + gy))
                    Set(_visionX + gx, _visionY + gy, VISIBLE);
            }
        }
    }

    /// <summary>
    /// Above the ground other buildings are not shaded: their cells on the player's storey count as in sight, so their walls stay lit
    /// like the ground below and the roofs (seen from upstairs through a few windows they would otherwise be black bands). Open air keeps
    /// line of sight, so the player's own outer walls still look at what is outside them.
    /// </summary>
    private bool Exempt(int x, int y)
    {
        if (Level == 0 || _structure is not { } structure || structure.Level != Level)
            return false;
        var building = structure.BuildingAt(x, y);
        return building != 0 && building != _own;
    }

    private void Set(int x, int y, byte state)
    {
        var gx = x - OriginX;
        var gy = y - OriginY;
        if ((uint)gx >= SIDE || (uint)gy >= SIDE)
            return;
        var index = gy * SIDE + gx;
        if (_state[index] == state)
            return;
        _state[index] = state;
        _dirtyMinX = Math.Min(_dirtyMinX, gx);
        _dirtyMaxX = Math.Max(_dirtyMaxX, gx);
        _dirtyMinY = Math.Min(_dirtyMinY, gy);
        _dirtyMaxY = Math.Max(_dirtyMaxY, gy);
    }

    /// <summary>State of a cell (what the shader reads); <see cref="UNSEEN"/> outside the window.</summary>
    public byte StateAt(int x, int y)
    {
        var gx = x - OriginX;
        var gy = y - OriginY;
        if ((uint)gx >= SIDE || (uint)gy >= SIDE)
            return UNSEEN;
        return _state[gy * SIDE + gx];
    }
}
