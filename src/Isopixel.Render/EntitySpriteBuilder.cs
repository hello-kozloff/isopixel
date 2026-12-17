using Isopixel.Core.Iso;
using Isopixel.Sim;

namespace Isopixel.Render;

/// <summary>
/// Turns entities into sprite instances: position interpolated between the last two ticks, animation frame from the
/// clip, mirrored when facing left, feet on the entity's ground point. Entities outside the viewport are skipped.
/// </summary>
public sealed class EntitySpriteBuilder
{
    private const int DEPTH_LAYER = 8;
    private const float DEPTH_SUBTILE = 3f;

    private readonly EntityStore _store;
    private readonly AnimationSet _animations;
    private readonly SpriteRegion[][] _frames;
    private readonly bool[] _drawn;

    /// <param name="store">Entities to draw.</param>
    /// <param name="defs">Entity definitions: those without a body (<see cref="EntityBody.None"/>) are skipped.</param>
    /// <param name="animations">Clip definitions.</param>
    /// <param name="frames">Atlas region for every frame of every clip: <c>frames[clip][frame]</c>.</param>
    public EntitySpriteBuilder(EntityStore store, EntityDefRegistry defs, AnimationSet animations, SpriteRegion[][] frames)
    {
        if (frames.Length != animations.Count)
            throw new ArgumentException("Need frame regions for every clip", nameof(frames));
        _store = store;
        _animations = animations;
        _frames = frames;
        _drawn = EntityBodies.Drawn(defs);
    }

    /// <summary>Writes visible entities; returns how many. <paramref name="total"/> counts the visible ones that wanted a slot.</summary>
    public int Build(Span<SpriteInstance> output, float alpha, float originX, float originY, float visibleWidth, float visibleHeight, int maxLevel, out int total) =>
        Build(output, alpha, originX, originY, visibleWidth, visibleHeight, maxLevel, default, out total);

    /// <summary>As the other overload; entities are faded by <paramref name="opacities"/>, indexed by store slot (skipped at 0, dithered in between; slots past the end and an empty span are opaque).</summary>
    public int Build(Span<SpriteInstance> output, float alpha, float originX, float originY, float visibleWidth, float visibleHeight, int maxLevel, ReadOnlySpan<float> opacities, out int total) =>
        Build(output, alpha, originX, originY, visibleWidth, visibleHeight, maxLevel, opacities, null, out total);

    /// <summary>Device pixels per art pixel to round entity positions to (see ModelInstanceBuilder.PixelZoom); 0 leaves them unrounded.</summary>
    public int PixelZoom { get; set; }

    /// <summary>As the other overloads; entities are lit by <paramref name="light"/> (unlit when null).</summary>
    public int Build(Span<SpriteInstance> output, float alpha, float originX, float originY, float visibleWidth, float visibleHeight, int maxLevel, ReadOnlySpan<float> opacities, EntityLight? light, out int total)
    {
        var s = _store;
        var count = 0;
        total = 0;
        for (var i = 0; i < s.HighWater; i++)
        {
            if (!s.IsAliveAt(i) || !_drawn[s.Def[i]])
                continue;

            var x = s.RenderX(i, alpha);
            var y = s.RenderY(i, alpha);
            var level = s.Level[i];
            var opacity = (uint)i < (uint)opacities.Length ? opacities[i] : 1f;
            if (level > maxLevel || opacity <= 0f)
                continue;
            var (sx, sy) = IsoProjection.ToScreen(x, y, s.RenderHeight(i, alpha));
            if (PixelZoom > 0)
                (sx, sy) = (MathF.Round(sx * PixelZoom) / PixelZoom, MathF.Round(sy * PixelZoom) / PixelZoom);
            var clip = s.Clip[i];
            var region = _frames[clip][_animations.FrameAt(clip, s.AnimTicks[i])];
            var left = sx - region.Width / 2f;
            var top = sy - region.Height;
            if (left + region.Width < originX || left > originX + visibleWidth || top + region.Height < originY || top > originY + visibleHeight)
                continue;

            total++;
            if (count >= output.Length)
                continue;

            var tileX = MathF.Floor(x);
            var tileY = MathF.Floor(y);
            var mirrored = s.FaceX[i] < 0;
            output[count++] = new SpriteInstance
            {
                X = left,
                Y = top,
                Width = region.Width,
                Height = region.Height,
                U0 = mirrored ? region.U1 : region.U0,
                V0 = region.V0,
                U1 = mirrored ? region.U0 : region.U1,
                V1 = region.V1,
                Layer = region.Page,
                // Order by the tile the entity stands in (blocks of that diagonal are not in front of it), refined inside the tile.
                Depth = IsoProjection.EntityDepthKey(x, y, s.RenderHeight(i, alpha), level),
                Tint = opacity >= 1f ? SpriteInstance.WHITE : SpriteInstance.PackTint(255, 255, 255, (byte)(opacity * 255f)),
                Flags = light?.SpriteFlags(x, y, level) ?? 0u,
            };
        }

        return count;
    }
}
