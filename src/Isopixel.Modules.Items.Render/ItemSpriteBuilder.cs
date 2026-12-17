using Isopixel.Core.Iso;
using Isopixel.Sim;
using Isopixel.Render;

namespace Isopixel.Modules.Items;

/// <summary>
/// Turns item entities (loose stacks on the ground) into sprite instances, one sprite per stack, standing on the cell centre. The same visibility,
/// level and viewport rules as <see cref="EntitySpriteBuilder"/>; people (sprite or model) are drawn by the other builders and skip items.
/// </summary>
public sealed class ItemSpriteBuilder
{
    // Under people (layer 8) standing in the same tile, above the floor and above wall and block layers of that tile.
    private const int DEPTH_LAYER = 6;

    private readonly EntityStore _store;
    private readonly SpriteRegion[] _regions;
    private readonly ItemColumns _items;

    /// <param name="store">Entities to draw; only item stacks are used.</param>
    /// <param name="items">The item columns of <paramref name="store"/> (stack definition, item kind per slot).</param>
    /// <param name="regions">Atlas region per item id (index 0 unused).</param>
    public ItemSpriteBuilder(EntityStore store, ItemColumns items, SpriteRegion[] regions)
    {
        _store = store;
        _items = items;
        _regions = regions;
    }

    /// <summary>Writes visible item sprites; returns how many. <paramref name="total"/> counts the visible ones that wanted a slot.</summary>
    public int Build(Span<SpriteInstance> output, float originX, float originY, float visibleWidth, float visibleHeight, int maxLevel, ReadOnlySpan<float> opacities, EntityLight? light, out int total)
    {
        var s = _store;
        var count = 0;
        total = 0;
        for (var i = 0; i < s.HighWater; i++)
        {
            if (!s.IsAliveAt(i) || s.Def[i] != _items.Def)
                continue;

            var x = s.X[i];
            var y = s.Y[i];
            var level = s.Level[i];
            var opacity = (uint)i < (uint)opacities.Length ? opacities[i] : 1f;
            if (level > maxLevel || opacity <= 0f)
                continue;
            var region = _regions[_items.Item[i]];
            var (sx, sy) = IsoProjection.ToScreen(x, y, level);
            var left = sx - region.Width / 2f;
            var top = sy - region.Height;
            if (left + region.Width < originX || left > originX + visibleWidth || top + region.Height < originY || top > originY + visibleHeight)
                continue;

            total++;
            if (count >= output.Length)
                continue;

            var tileX = MathF.Floor(x);
            var tileY = MathF.Floor(y);
            output[count++] = new SpriteInstance
            {
                X = left,
                Y = top,
                Width = region.Width,
                Height = region.Height,
                U0 = region.U0,
                V0 = region.V0,
                U1 = region.U1,
                V1 = region.V1,
                Layer = region.Page,
                Depth = IsoProjection.DepthKey(tileX, tileY, level, DEPTH_LAYER),
                Tint = opacity >= 1f ? SpriteInstance.WHITE : SpriteInstance.PackTint(255, 255, 255, (byte)(opacity * 255f)),
                Flags = light?.SpriteFlags(x, y, level) ?? 0u,
            };
        }

        return count;
    }
}
