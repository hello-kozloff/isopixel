using Isopixel.Core.Iso;
using Isopixel.World;

namespace Isopixel.Render;

/// <summary>
/// A see-through hole in the sprite shader around one subject on screen (M7.5: a small x-ray for what the cutaway and the collapse
/// leave, like Project Zomboid's player stencil): sprites nearer than the subject that can cover a person (tall ones, and anything
/// on a higher level), that are not cut down to a stub and stand within <see cref="DIAGONALS"/> diagonals south-east of the
/// subject's cell, turn see-through inside a circle around its chest. <see cref="X"/> and <see cref="Y"/> are art pixels,
/// <see cref="Depth"/> an <see cref="IsoProjection.DepthKey"/> value, the cell is the one the subject stands in. The body box
/// (<see cref="BODY_HALF_WIDTH"/>, <see cref="BODY_HEIGHT"/>, <see cref="CHEST_HEIGHT"/>) is still one character's, mirrored in
/// Shaders/constants.glsl; E2 makes holes data.
/// </summary>
public readonly record struct SeeThroughHole(float X, float Y, float Depth, int CellX = 0, int CellY = 0, int Level = 0, float HoleRadius = SeeThroughHole.RADIUS, float CoreAlpha = SeeThroughHole.MIN_ALPHA)
{
    /// <summary>Art pixels from the feet up to the centre of the hole.</summary>
    public const float CHEST_HEIGHT = 20f;

    /// <summary>Radius of the round hole in art pixels: 1.75 cells, about the player's silhouette.</summary>
    public const float RADIUS = 112f;

    /// <summary>Opacity of occluders in the clear core of the hole; the outer quarter of the radius blends back to opaque.</summary>
    public const float MIN_ALPHA = 0f;

    /// <summary>How far south-east of the player (in diagonals, x + y steps of 2) an occluder may stand.</summary>
    public const int DIAGONALS = 3;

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

    /// <summary>Half the width of the player's body on screen, art pixels (shoulders of the 1.83 m model).</summary>
    public const float BODY_HALF_WIDTH = 12f;

    /// <summary>Height of the player's body on screen, art pixels (1.83 m at 39.2 px per meter, plus a little hair).</summary>
    public const float BODY_HEIGHT = 74f;

    /// <summary>
    /// Whether an art pixel point lies on the player's body box, grown by a pixel: a cut wall's opening outline is not drawn there, so
    /// it never strikes through the player standing behind it. sprite.frag repeats this.
    /// </summary>
    public bool InBody(float px, float py)
    {
        var feet = Y + CHEST_HEIGHT;
        return px >= X - BODY_HALF_WIDTH - 1f && px <= X + BODY_HALF_WIDTH + 1f && py >= feet - BODY_HEIGHT - 1f && py <= feet + 1f;
    }

    /// <summary>Art pixels of wall height above its base line (one storey).</summary>
    private const float WALL_HEIGHT = IsoProjection.LEVEL_HEIGHT;

    /// <summary>Sprites taller than this (walls, blocks, stairs, trees) can cover a person; flat tiles and items cannot.</summary>
    public const float TALL_SPRITE_PX = 48f;

    /// <summary>Share of the hole radius that is fully clear; the rest blends back to opaque.</summary>
    public const float HOLE_SOFT_START = 0.75f;

    /// <summary>Depth keys ahead of the player at which anything (on a higher level) counts as able to cover them: half a level.</summary>
    public const float HALF_LEVEL_DEPTH = IsoProjection.DEPTH_PER_LEVEL / 2f;

    /// <summary>
    /// Whether a sprite's drawn shape can overlap the player's body box on screen: a wall (a north or west <see cref="WallSlot"/>) is the
    /// parallelogram of its slab, one storey high above the edge line; anything else its whole quad. Only sprites that pass open the
    /// hole, so a side wall next to the player stays solid (before, every tall sprite within the radius turned see-through).
    /// sprite.vert repeats this.
    /// </summary>
    public bool Overlaps(in SpriteInstance s)
    {
        var feet = Y + CHEST_HEIGHT;
        var left = X - BODY_HALF_WIDTH;
        var right = X + BODY_HALF_WIDTH;
        var top = feet - BODY_HEIGHT;
        var slot = SpriteInstance.CellSlot(s.Cell);
        if (slot != WallSlot.None)
        {
            // A corner post stands on a north edge and is tested like a north wall.
            var north = slot != WallSlot.West;
            var ax = s.X + s.Width / 2f;
            var ay = s.Y + s.Height - IsoProjection.TILE_HEIGHT;
            var dir = north ? 1f : -1f;
            var lo = MathF.Max(north ? ax : ax - IsoProjection.TILE_HEIGHT, left);
            var hi = MathF.Min(north ? ax + IsoProjection.TILE_HEIGHT : ax, right);
            if (lo > hi)
                return false;
            var b1 = ay + dir * (lo - ax) * 0.5f;
            var b2 = ay + dir * (hi - ax) * 0.5f;
            return MathF.Max(b1, b2) >= top && MathF.Min(b1, b2) - WALL_HEIGHT <= feet;
        }

        return s.X < right && s.X + s.Width > left && s.Y < feet && s.Y + s.Height > top;
    }

    private static int Wrap(int d) => ((d + 2048) & 4095) - 2048;
}
