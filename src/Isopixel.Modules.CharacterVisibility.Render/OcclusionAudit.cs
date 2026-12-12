using Isopixel.Core.Iso;
using Isopixel.Render;

namespace Isopixel.Modules.CharacterVisibility;

/// <summary>A person's outline on screen for <see cref="OcclusionAudit"/>: top-left in art pixels, the draw depth key and the sprite mask.</summary>
public readonly record struct Silhouette(float X, float Y, float Depth, SpriteMask Mask)
{
    /// <summary>The silhouette of a person standing at a world position, drawn with a sprite of the given mask (feet at the bottom centre).</summary>
    public static Silhouette At(float x, float y, float z, int level, SpriteMask mask)
    {
        var (sx, sy) = IsoProjection.ToScreen(x, y, z);
        return new Silhouette(sx - mask.Width / 2f, sy - mask.Height, IsoProjection.EntityDepthKey(x, y, z, level), mask);
    }
}

/// <summary>
/// CPU replica of what the sprite shader keeps of a frame, to measure how much of a person is visible: for each opaque
/// pixel of the silhouette, is any nearer sprite opaque there after the shader's rules (alpha test, tint alpha with ordered
/// dither on art pixels, the occlusion hole around the player)? Pure CPU, used by captures and tests; not on the frame path.
/// </summary>
public static class OcclusionAudit
{
    private static ReadOnlySpan<float> Bayer => [0f, 8f, 2f, 10f, 12f, 4f, 14f, 6f, 3f, 11f, 1f, 9f, 15f, 7f, 13f, 5f];

    /// <summary>Share of the silhouette's opaque pixels that no nearer sprite covers, 0..1 (1 for an empty silhouette).</summary>
    public static float VisibleFraction(ReadOnlySpan<SpriteInstance> sprites, SpriteMasks masks, in Silhouette target, SeeThroughHole? hole)
    {
        var mask = target.Mask;
        var left = target.X;
        var top = target.Y;
        var right = left + mask.Width;
        var bottom = top + mask.Height;
        var total = 0;
        var visible = 0;
        for (var ty = 0; ty < mask.Height; ty++)
        {
            for (var tx = 0; tx < mask.Width; tx++)
            {
                if (!mask[tx, ty])
                    continue;
                total++;
                var px = left + tx + 0.5f;
                var py = top + ty + 0.5f;
                var covered = false;
                foreach (ref readonly var s in sprites)
                {
                    if (s.Depth <= target.Depth || s.X >= right || s.X + s.Width <= left || s.Y >= bottom || s.Y + s.Height <= top)
                        continue;
                    if (Covers(s, masks, px, py, hole))
                    {
                        covered = true;
                        break;
                    }
                }

                if (!covered)
                    visible++;
            }
        }

        return total == 0 ? 1f : visible / (float)total;
    }

    /// <summary>Whether the sprite shader writes this sprite at an art-pixel point (sprite.frag, same rules and constants).</summary>
    public static bool Covers(in SpriteInstance s, SpriteMasks masks, float px, float py, SeeThroughHole? hole)
    {
        if (px < s.X || px >= s.X + s.Width || py < s.Y || py >= s.Y + s.Height)
            return false;
        var mask = masks.Get(s);
        if (mask is null)
            return false;
        var tx = (int)MathF.Floor((px - s.X) / s.Width * mask.Width);
        var ty = (int)MathF.Floor((py - s.Y) / s.Height * mask.Height);
        if (s.U0 > s.U1)
            tx = mask.Width - 1 - tx;
        if (!mask[tx, ty])
            return false;

        if ((s.Cut & 0xFF) != SpriteInstance.UNCUT)
        {
            // Wall cut to a stub: the shader discards what lies more than the stub above the front face's base.
            var cx = MathF.Floor(px) + 0.5f;
            var cy = MathF.Floor(py) + 0.5f;
            var height = SpriteInstance.CutBase(SpriteInstance.CutSlot(s.Cut), s.X + s.Width / 2f, s.Y + s.Height - IsoProjection.TILE_HEIGHT, cx) - cy;
            if (height > (s.Cut & 0xFF))
                return false;
        }

        var alpha = (s.Tint >> 24) / 255f;
        if (hole is { } h)
        {
            var ahead = s.Depth - h.Depth;
            var covers = (s.Height > SeeThroughHole.TALL_SPRITE_PX || ahead > SeeThroughHole.HALF_LEVEL_DEPTH) && (s.Cut & 0xFF) == SpriteInstance.UNCUT && h.InRange(s.Cell) && h.Overlaps(s);
            var occ = covers ? Math.Clamp(ahead / IsoProjection.DEPTH_PER_DIAGONAL, 0f, 1f) : 0f;
            if (occ > 0f)
            {
                var dx = px - h.X;
                var dy = py - h.Y;
                var r = MathF.Sqrt(dx * dx + dy * dy) / h.HoleRadius;
                var t = Math.Clamp((r - SeeThroughHole.HOLE_SOFT_START) / (1f - SeeThroughHole.HOLE_SOFT_START), 0f, 1f);
                var smooth = t * t * (3f - 2f * t);
                var holeAlpha = h.CoreAlpha + (1f - h.CoreAlpha) * smooth;
                alpha = MathF.Min(alpha, 1f + (holeAlpha - 1f) * occ);
            }
        }

        if (alpha < 0.999f)
        {
            var ix = (int)MathF.Floor(px) & 3;
            var iy = (int)MathF.Floor(py) & 3;
            if (alpha <= (Bayer[iy * 4 + ix] + 0.5f) / 16f)
                return false;
        }

        return true;
    }

    /// <summary>Sprites drawn see-through or cut down this frame (tint alpha below 1, or a wall cut to a stub).</summary>
    public static int CountCut(ReadOnlySpan<SpriteInstance> sprites)
    {
        var count = 0;
        foreach (ref readonly var s in sprites)
        {
            if (s.Tint >> 24 != 255 || (s.Cut & 0xFF) != SpriteInstance.UNCUT)
                count++;
        }

        return count;
    }
}
