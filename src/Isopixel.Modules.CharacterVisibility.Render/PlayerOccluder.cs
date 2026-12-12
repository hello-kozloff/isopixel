using Isopixel.Core.Iso;
using Isopixel.Render;

namespace Isopixel.Modules.CharacterVisibility;

/// <summary>
/// The see-through hole (<see cref="SeeThroughHole"/>) around the player's chest; the constants are the hole's, aliased for the
/// character code that names them.
/// </summary>
public static class PlayerOccluder
{
    public const float CHEST_HEIGHT = SeeThroughHole.CHEST_HEIGHT;
    public const float RADIUS = SeeThroughHole.RADIUS;
    public const float MIN_ALPHA = SeeThroughHole.MIN_ALPHA;
    public const int DIAGONALS = SeeThroughHole.DIAGONALS;
    public const float BODY_HALF_WIDTH = SeeThroughHole.BODY_HALF_WIDTH;
    public const float BODY_HEIGHT = SeeThroughHole.BODY_HEIGHT;
    public const float TALL_SPRITE_PX = SeeThroughHole.TALL_SPRITE_PX;
    public const float HOLE_SOFT_START = SeeThroughHole.HOLE_SOFT_START;
    public const float HALF_LEVEL_DEPTH = SeeThroughHole.HALF_LEVEL_DEPTH;

    /// <summary>The hole for a player at a (possibly interpolated) position; <paramref name="z"/> is level plus stair lift, <paramref name="level"/> the whole level.</summary>
    public static SeeThroughHole At(float x, float y, float z, int level)
    {
        var (sx, sy) = IsoProjection.ToScreen(x, y, z);
        return new SeeThroughHole(sx, sy - CHEST_HEIGHT, IsoProjection.EntityDepthKey(x, y, z, level), (int)MathF.Floor(x), (int)MathF.Floor(y), level);
    }
}
