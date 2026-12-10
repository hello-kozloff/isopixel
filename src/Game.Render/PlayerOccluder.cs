using Game.Core.Iso;

namespace Game.Render;

/// <summary>
/// Where the player is on screen, for the occlusion hole in the sprite shader (M7.5: a small x-ray for what the cutaway and the
/// collapse leave, like Project Zomboid's player stencil): sprites nearer than the player that can cover a person (tall ones, and
/// anything on a higher level), that are not cut down to a stub and stand within <see cref="DIAGONALS"/> diagonals south-east of
/// the player's cell, turn see-through inside a circle around the player's chest. <see cref="X"/> and <see cref="Y"/> are art
/// pixels, <see cref="Depth"/> an <see cref="IsoProjection.DepthKey"/> value, the cell is the one the player stands in.
/// </summary>
public readonly record struct PlayerOccluder(float X, float Y, float Depth, int CellX = 0, int CellY = 0, int Level = 0, float HoleRadius = PlayerOccluder.RADIUS, float CoreAlpha = PlayerOccluder.MIN_ALPHA)
{
    /// <summary>Art pixels from the feet up to the centre of the hole.</summary>
    public const float CHEST_HEIGHT = 20f;

    /// <summary>Radius of the round hole in art pixels: 1.75 cells, about the player's silhouette.</summary>
    public const float RADIUS = 112f;

    /// <summary>Opacity of occluders in the clear core of the hole; the outer quarter of the radius blends back to opaque.</summary>
    public const float MIN_ALPHA = 0f;

    /// <summary>How far south-east of the player (in diagonals, x + y steps of 2) an occluder may stand.</summary>
    public const int DIAGONALS = 3;

    /// <summary>The occluder for a player at a (possibly interpolated) position; <paramref name="z"/> is level plus stair lift, <paramref name="level"/> the whole level.</summary>
    public static PlayerOccluder At(float x, float y, float z, int level)
    {
        var (sx, sy) = IsoProjection.ToScreen(x, y, z);
        return new PlayerOccluder(sx, sy - CHEST_HEIGHT, IsoProjection.EntityDepthKey(x, y, level), (int)MathF.Floor(x), (int)MathF.Floor(y), level);
    }

    /// <summary>
    /// Whether a sprite standing on <paramref name="cell"/> (see <see cref="SpriteInstance.PackCell"/>) is close enough south-east of
    /// the player to be an occluder: a valid cell on the player's level or above, at most one cell north or west, at most
    /// <see cref="DIAGONALS"/> diagonals ahead. sprite.vert repeats this.
    /// </summary>
    public bool InRange(uint cell)
    {
        if (cell >> 31 == 0)
            return false;
        var dx = Wrap((int)(cell & 4095) - CellX);
        var dy = Wrap((int)(cell >> 12 & 4095) - CellY);
        var dl = (int)(cell >> 24 & 15) - Level;
        return dl >= 0 && dx >= -1 && dy >= -1 && dx + dy <= 2 * DIAGONALS;
    }

    private static int Wrap(int d) => ((d + 2048) & 4095) - 2048;
}
