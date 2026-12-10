using Game.Core.Iso;
using Game.Sim;
using Game.World;

namespace Game.Render;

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

    /// <param name="store">Entities to draw.</param>
    /// <param name="animations">Clip definitions.</param>
    /// <param name="frames">Atlas region for every frame of every clip: <c>frames[clip][frame]</c>.</param>
    public EntitySpriteBuilder(EntityStore store, AnimationSet animations, SpriteRegion[][] frames)
    {
        if (frames.Length != animations.Count)
            throw new ArgumentException("Need frame regions for every clip", nameof(frames));
        _store = store;
        _animations = animations;
        _frames = frames;
    }

    /// <summary>Writes visible entities; returns how many. <paramref name="total"/> counts the visible ones that wanted a slot.</summary>
    public int Build(Span<SpriteInstance> output, float alpha, float originX, float originY, float visibleWidth, float visibleHeight, int maxLevel, out int total) =>
        Build(output, alpha, originX, originY, visibleWidth, visibleHeight, maxLevel, null, out total);

    /// <summary>As the other overload; entities the player cannot see (see <see cref="Visibility.CanSee"/>) are skipped.</summary>
    public int Build(Span<SpriteInstance> output, float alpha, float originX, float originY, float visibleWidth, float visibleHeight, int maxLevel, Visibility? visibility, out int total) =>
        Build(output, alpha, originX, originY, visibleWidth, visibleHeight, maxLevel, visibility, null, out total);

    /// <summary>As the other overloads; entities are lit by <paramref name="light"/> (unlit when null).</summary>
    public int Build(Span<SpriteInstance> output, float alpha, float originX, float originY, float visibleWidth, float visibleHeight, int maxLevel, Visibility? visibility, EntityLight? light, out int total)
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
                Depth = IsoProjection.DepthKey(tileX, tileY, level, DEPTH_LAYER) + (x - tileX + y - tileY) * DEPTH_SUBTILE,
                Tint = SpriteInstance.WHITE,
                Flags = light?.SpriteFlags(x, y, level) ?? 0u,
            };
        }

        return count;
    }
}
