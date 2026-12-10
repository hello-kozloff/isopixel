using Game.Core.Iso;

namespace Game.Render;

/// <summary>
/// Where the player is on screen, for the occlusion hole in the sprite shader: sprites nearer than the player that can cover a person
/// (tall ones, and anything on a higher level) turn see-through inside an ellipse around the player's chest.
/// <see cref="X"/> and <see cref="Y"/> are art pixels, <see cref="Depth"/> an <see cref="IsoProjection.DepthKey"/> value.
/// </summary>
public readonly record struct PlayerOccluder(float X, float Y, float Depth)
{
    /// <summary>Art pixels from the feet up to the centre of the hole.</summary>
    public const float CHEST_HEIGHT = 20f;

    public const float RADIUS_X = 56f;
    public const float RADIUS_Y = 72f;

    /// <summary>Opacity of occluders at the very centre of the hole (the rim is opaque).</summary>
    public const float MIN_ALPHA = 0.2f;

    /// <summary>The occluder for a player at a (possibly interpolated) position; <paramref name="z"/> is level plus stair lift, <paramref name="level"/> the whole level.</summary>
    public static PlayerOccluder At(float x, float y, float z, int level)
    {
        var (sx, sy) = IsoProjection.ToScreen(x, y, z);
        return new PlayerOccluder(sx, sy - CHEST_HEIGHT, IsoProjection.DepthKey(x, y, level, 0));
    }
}
