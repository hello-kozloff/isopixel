namespace Isopixel.World;

/// <summary>Wall heights of a wall cut (see the renderer's IWallCut), in percent of a storey.</summary>
public static class WallCut
{
    /// <summary>An uncut wall's height.</summary>
    public const float FULL = 100f;
}

/// <summary>
/// How one wall edge is cut: <see cref="Height"/> art pixels kept above its base (<see cref="WallCut.FULL"/> when uncut) inside the
/// screen window <see cref="Left"/>..<see cref="Right"/> (art pixel x). Outside the window the wall stands whole; at the window's
/// ends the cut line rises to a vertical edge through a rounded corner (the cut's corner radius), so a room's cut front walls end
/// in a rounded notch at the room's left and right corners instead of a hard step.
/// </summary>
public readonly record struct WallCutState(float Height, float Left, float Right)
{
    /// <summary>A whole wall.</summary>
    public static WallCutState Uncut => new(WallCut.FULL, 0f, 0f);
}
