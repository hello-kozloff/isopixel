using System.Runtime.CompilerServices;
using Game.World;

namespace Game.Render;

/// <summary>
/// What the sprite shader needs of the line of sight (M7.5): one byte per cell of a <see cref="SIDE"/> x <see cref="SIDE"/> window
/// around the player, packed four to a uint for a storage buffer: 2 in sight now, 1 seen before, 0 never seen. The shader dims seen
/// cells (x0.45, desaturated) and nearly blacks out unseen ones, on the player's level only, without touching the mesh cache. Updated
/// only when the vision field recomputes: the window's origin snaps to 16 cells, so usually only the vision field's square changes
/// (cells that were visible become seen, cells in sight become visible); a moved origin or level rebuilds it from the seen memory.
/// No allocation after construction.
/// </summary>
public sealed class SightWindow
{
    public const int SIDE = 128;
    public const byte UNSEEN = 0;
    public const byte SEEN = 1;
    public const byte VISIBLE = 2;

    private const int SNAP = 16;

    private readonly uint[] _packed = new uint[SIDE * SIDE / 4];
    private int _visionX;
    private int _visionY;

    /// <summary>World cell of the window's top-left corner.</summary>
    public int OriginX { get; private set; }

    public int OriginY { get; private set; }

    public int Level { get; private set; }

    /// <summary>False without a player to see through: the shader then leaves every cell alone.</summary>
    public bool Enabled { get; private set; }

    /// <summary>Bumped on every rebuild, so per-frame GPU copies can skip unchanged data.</summary>
    public int Version { get; private set; }

    public ReadOnlySpan<uint> Packed => _packed;

    public void Disable()
    {
        if (!Enabled)
            return;
        Enabled = false;
        Version++;
    }

    /// <summary>Brings the window up to date after the vision field recomputed (see the class summary).</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public void Update(VisionField vision, SeenMemory seen)
    {
        var originX = ((vision.CenterX - SIDE / 2) >> 4) << 4;
        var originY = ((vision.CenterY - SIDE / 2) >> 4) << 4;
        if (!Enabled || originX != OriginX || originY != OriginY || vision.Level != Level)
        {
            Build(vision, seen);
            return;
        }

        Version++;
        // The previous square: what was in sight is now only seen.
        for (var gy = 0; gy < VisionField.SIDE; gy++)
        {
            for (var gx = 0; gx < VisionField.SIDE; gx++)
            {
                if (StateAt(_visionX + gx, _visionY + gy) == VISIBLE)
                    Set(_visionX + gx, _visionY + gy, SEEN);
            }
        }

        MarkVisible(vision);
    }

    /// <summary>Rebuilds the whole window from the vision field and the seen memory.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public void Build(VisionField vision, SeenMemory seen)
    {
        Enabled = true;
        Version++;
        OriginX = ((vision.CenterX - SIDE / 2) >> 4) << 4;
        OriginY = ((vision.CenterY - SIDE / 2) >> 4) << 4;
        Level = vision.Level;
        Array.Clear(_packed);
        for (var gy = 0; gy < SIDE; gy++)
        {
            var y = OriginY + gy;
            for (var gx = 0; gx < SIDE; gx++)
            {
                var x = OriginX + gx;
                if (seen.IsSeen(x, y, Level))
                    Set(x, y, SEEN);
            }
        }

        MarkVisible(vision);
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void MarkVisible(VisionField vision)
    {
        (_visionX, _visionY) = (vision.OriginX, vision.OriginY);
        for (var gy = 0; gy < VisionField.SIDE; gy++)
        {
            for (var gx = 0; gx < VisionField.SIDE; gx++)
            {
                if (vision.CanSee(_visionX + gx, _visionY + gy))
                    Set(_visionX + gx, _visionY + gy, VISIBLE);
            }
        }
    }

    private void Set(int x, int y, byte state)
    {
        var gx = x - OriginX;
        var gy = y - OriginY;
        if ((uint)gx >= SIDE || (uint)gy >= SIDE)
            return;
        var index = gy * SIDE + gx;
        var shift = (index & 3) * 8;
        _packed[index >> 2] = (_packed[index >> 2] & ~(255u << shift)) | (uint)state << shift;
    }

    /// <summary>State of a cell (what the shader reads); <see cref="UNSEEN"/> outside the window.</summary>
    public byte StateAt(int x, int y)
    {
        var gx = x - OriginX;
        var gy = y - OriginY;
        if ((uint)gx >= SIDE || (uint)gy >= SIDE)
            return UNSEEN;
        var index = gy * SIDE + gx;
        return (byte)(_packed[index >> 2] >> ((index & 3) * 8));
    }
}
