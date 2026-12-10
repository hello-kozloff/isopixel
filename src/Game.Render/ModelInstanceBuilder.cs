using Game.Core.Iso;
using Game.Core.Models;
using Game.Sim;
using Game.World;

namespace Game.Render;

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

    /// <param name="store">Entities to draw.</param>
    /// <param name="animations">Sim clips; each names the model clip it plays.</param>
    /// <param name="model">The model, to resolve clip names.</param>
    /// <param name="palette">Pre-sampled poses of <paramref name="model"/>.</param>
    public ModelInstanceBuilder(EntityStore store, AnimationSet animations, ModelData model, AnimationPalette palette)
    {
        _store = store;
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
        Build(output, alpha, originX, originY, visibleWidth, visibleHeight, maxLevel, null, out total);

    /// <summary>As the other overload; entities the player cannot see (see <see cref="Visibility.CanSee"/>) are skipped.</summary>
    public int Build(Span<ModelInstance> output, float alpha, float originX, float originY, float visibleWidth, float visibleHeight, int maxLevel, Visibility? visibility, out int total) =>
        Build(output, alpha, originX, originY, visibleWidth, visibleHeight, maxLevel, visibility, null, out total);

    /// <summary>As the other overloads; entities are lit by <paramref name="light"/> (unlit when null).</summary>
    public int Build(Span<ModelInstance> output, float alpha, float originX, float originY, float visibleWidth, float visibleHeight, int maxLevel, Visibility? visibility, EntityLight? light, out int total)
    {
        var s = _store;
        var count = 0;
        total = 0;
        for (var i = 0; i < s.HighWater; i++)
        {
            if (!s.IsAliveAt(i) || s.Kind[i] == EntityKind.Item)
                continue;

            var x = s.PrevX[i] + (s.X[i] - s.PrevX[i]) * alpha;
            var y = s.PrevY[i] + (s.Y[i] - s.PrevY[i]) * alpha;
            var level = s.Level[i];
            if (level > maxLevel || (visibility is not null && !visibility.CanSee((int)MathF.Floor(x), (int)MathF.Floor(y), level)))
                continue;
            var (sx, sy) = IsoProjection.ToScreen(x, y, level + s.Lift[i]);
            if (sx + CULL_HALF_WIDTH < originX || sx - CULL_HALF_WIDTH > originX + visibleWidth || sy + 40f < originY || sy - CULL_HEIGHT > originY + visibleHeight)
                continue;

            total++;
            if (count >= output.Length)
                continue;

            var clip = s.Clip[i];
            var animation = _animations[clip];
            var rate = animation.RefSpeed > 0f ? s.Speed[i] / animation.RefSpeed : 1f;
            var seconds = (s.AnimTicks[i] - 1 + alpha) * EntitySimulation.TICK_SECONDS * rate;
            _palette.Locate(_modelClip[clip], seconds, out var frameA, out var frameB, out var blend);

            var tileX = MathF.Floor(x);
            var tileY = MathF.Floor(y);
            output[count++] = new ModelInstance
            {
                BaseX = sx,
                BaseY = sy,
                Depth = IsoProjection.DepthKey(tileX, tileY, level, DEPTH_LAYER) + (x - tileX + y - tileY) * DEPTH_SUBTILE,
                Yaw = _yaw[s.Facing[i]],
                FrameA = (uint)frameA,
                FrameB = (uint)frameB,
                Blend = blend,
                Tint = light?.ModelTint(x, y, level) ?? SpriteInstance.WHITE,
            };
        }

        return count;
    }

    private static float[] BuildYaw()
    {
        var yaw = new float[8];
        for (var k = 0; k < 8; k++)
            yaw[k] = MathF.Atan2(Facing8.Dy(k), Facing8.Dx(k));
        return yaw;
    }
}
