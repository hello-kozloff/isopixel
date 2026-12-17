using Isopixel.Core.Iso;
using Isopixel.Core.Models;
using Isopixel.Sim;

namespace Isopixel.Render;

/// <summary>
/// Turns entities into model instances: position interpolated between ticks, yaw from the 8-way facing, palette frames
/// from the entity's animation clip (time scaled by speed / refSpeed for movement clips), culled to the viewport.
/// </summary>
public sealed class ModelInstanceBuilder
{
    private const int DEPTH_LAYER = 8;
    private const float DEPTH_SUBTILE = 3f;
    private const float CULL_HALF_WIDTH = 64f;
    private const float CULL_HEIGHT = 200f;

    private static readonly float[] _yaw = BuildYaw();

    private readonly EntityStore _store;
    private readonly AnimationSet _animations;
    private readonly AnimationPalette _palette;
    private readonly int[] _modelClip;
    private readonly bool[] _drawn;

    /// <param name="store">Entities to draw.</param>
    /// <param name="defs">Entity definitions: those without a body (<see cref="EntityBody.None"/>) are skipped.</param>
    /// <param name="animations">Sim clips; each names the model clip it plays.</param>
    /// <param name="model">The model, to resolve clip names.</param>
    /// <param name="palette">Pre-sampled poses of <paramref name="model"/>.</param>
    public ModelInstanceBuilder(EntityStore store, EntityDefRegistry defs, AnimationSet animations, ModelData model, AnimationPalette palette)
    {
        _store = store;
        _drawn = EntityBodies.Drawn(defs);
        _animations = animations;
        _palette = palette;
        _modelClip = new int[animations.Count];
        for (var i = 0; i < animations.Count; i++)
        {
            var name = animations[i].ModelClip ?? throw new InvalidOperationException($"Animation clip '{animations[i].Name}' has no modelClip");
            _modelClip[i] = model.ClipIndex(name);
        }
    }

    /// <summary>Yaw of a facing index in radians.</summary>
    public static float YawOf(int facing) => _yaw[facing];

    public int Build(Span<ModelInstance> output, float alpha, float originX, float originY, float visibleWidth, float visibleHeight, int maxLevel, out int total) =>
        Build(output, alpha, originX, originY, visibleWidth, visibleHeight, maxLevel, default, out total);

    /// <summary>As the other overload; entities are faded by <paramref name="opacities"/>, indexed by store slot (skipped at 0, dithered in between; slots past the end and an empty span are opaque).</summary>
    public int Build(Span<ModelInstance> output, float alpha, float originX, float originY, float visibleWidth, float visibleHeight, int maxLevel, ReadOnlySpan<float> opacities, out int total) =>
        Build(output, alpha, originX, originY, visibleWidth, visibleHeight, maxLevel, opacities, null, out total);

    /// <summary>
    /// Device pixels per art pixel to round entity positions to (the camera zoom), so entities sit on whole device pixels like the tiles and
    /// a followed entity keeps its screen pixel (see IsoCamera.Anchor); 0 leaves them unrounded.
    /// </summary>
    public int PixelZoom { get; set; }

    /// <summary>Smoothed yaw and clip cross-fades; null draws the 8-way facing and the current clip as they are.</summary>
    public EntityPose? Pose { get; set; }

    /// <summary>As the other overloads; entities are lit by <paramref name="light"/> (unlit when null).</summary>
    public int Build(Span<ModelInstance> output, float alpha, float originX, float originY, float visibleWidth, float visibleHeight, int maxLevel, ReadOnlySpan<float> opacities, EntityLight? light, out int total)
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
            if (sx + CULL_HALF_WIDTH < originX || sx - CULL_HALF_WIDTH > originX + visibleWidth || sy + 40f < originY || sy - CULL_HEIGHT > originY + visibleHeight)
                continue;

            total++;
            if (count >= output.Length)
                continue;

            var clip = s.Clip[i];
            var seconds = s.PrevAnimTime[i] + (s.AnimTime[i] - s.PrevAnimTime[i]) * alpha;
            _palette.Locate(_modelClip[clip], seconds, out var frameA, out var frameB, out var blend);
            if (Pose is { } pose)
            {
                var nearest = blend < 0.5f ? frameA : frameB;
                if (pose.Fading(i, out var fromFrame, out var weight))
                    (frameA, frameB, blend) = (fromFrame, nearest, weight);
                else
                    pose.Drew(i, nearest);
            }

            var tileX = MathF.Floor(x);
            var tileY = MathF.Floor(y);
            output[count++] = new ModelInstance
            {
                BaseX = sx,
                BaseY = sy,
                Depth = IsoProjection.EntityDepthKey(x, y, s.RenderHeight(i, alpha), level),
                Yaw = Pose?.Yaw(i) ?? _yaw[s.Facing[i]],
                FrameA = (uint)frameA,
                FrameB = (uint)frameB,
                Blend = blend,
                Tint = WithAlpha(light?.ModelTint(x, y, level) ?? SpriteInstance.WHITE, opacity),
            };
        }

        return count;
    }

    private static uint WithAlpha(uint tint, float opacity) => opacity >= 1f ? tint : (tint & 0x00FFFFFFu) | (uint)(opacity * 255f) << 24;

    private static float[] BuildYaw()
    {
        var yaw = new float[8];
        for (var k = 0; k < 8; k++)
            yaw[k] = MathF.Atan2(Facing8.Dy(k), Facing8.Dx(k));
        return yaw;
    }
}
