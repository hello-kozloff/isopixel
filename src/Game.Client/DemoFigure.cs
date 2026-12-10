using Game.Core.Iso;
using Game.Render;

namespace Game.Client;

/// <summary>A figure walking in a circle, to check depth order against terrain. Stands in until entities exist (M3).</summary>
internal sealed class DemoFigure(SpriteRegion region, float centerX, float centerY)
{
    public SpriteInstance At(double seconds)
    {
        var angle = (float)(seconds * 0.6);
        var x = centerX + MathF.Cos(angle) * 6f;
        var y = centerY + MathF.Sin(angle) * 6f;
        var (sx, sy) = IsoProjection.ToScreen(x, y, 0);
        return new SpriteInstance
        {
            X = sx - region.Width / 2f,
            // Feet on the tile center: the center is half a tile below the diamond's top corner.
            Y = sy + IsoProjection.TILE_HEIGHT / 2f - region.Height,
            Width = region.Width,
            Height = region.Height,
            U0 = region.U0,
            V0 = region.V0,
            U1 = region.U1,
            V1 = region.V1,
            Layer = region.Page,
            Depth = IsoProjection.DepthKey(x, y, 0, 8),
            Tint = SpriteInstance.WHITE,
        };
    }
}
