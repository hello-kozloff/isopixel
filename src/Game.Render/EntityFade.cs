using Game.Core;
using Game.Sim;
using Game.World;

namespace Game.Render;

/// <summary>
/// How visible each entity is, 0..1 per store slot (M7.5, Project Zomboid: a character out of sight fades out, one that comes into
/// sight fades in). The target is 1 for the player, otherwise whether the player sees the entity's cell (see <see cref="Sees"/>);
/// alpha moves toward it in <c>seconds</c>. Builders skip entities at 0 and dither the ones in between. No allocation after construction.
/// </summary>
public sealed class EntityFade(int capacity)
{
    public const float SECONDS = 0.3f;

    private readonly float[] _alpha = new float[capacity];

    /// <summary>Opacity of the entity in a store slot.</summary>
    public float Alpha(int slot) => (uint)slot < (uint)_alpha.Length ? _alpha[slot] : 1f;

    /// <summary>
    /// Whether the player sees something standing at (x, y) on <paramref name="level"/>: its levels are drawn by the view cut, and on the
    /// player's level its cell is in sight. Everything is seen without a vision field (free camera).
    /// </summary>
    public static bool Sees(VisionField? vision, ViewCut? view, float x, float y, int level)
    {
        var cx = (int)MathF.Floor(x);
        var cy = (int)MathF.Floor(y);
        if (view is { Enabled: true } && !view.IsDrawn(cx, cy, level))
            return false;
        return vision is not { Enabled: true } || level != vision.Level || vision.CanSee(cx, cy);
    }

    /// <summary>Moves every live slot toward its target; dead slots drop to 0 so a new entity in the slot fades in.</summary>
    public void Update(EntityStore store, EntityId player, VisionField? vision, ViewCut? view, float deltaSeconds, float seconds = SECONDS)
    {
        var step = seconds <= 0f ? 1f : deltaSeconds / seconds;
        var count = Math.Min(store.HighWater, _alpha.Length);
        for (var i = 0; i < count; i++)
        {
            if (!store.IsAliveAt(i))
            {
                _alpha[i] = 0f;
                continue;
            }

            var target = i == player.Index || Sees(vision, view, store.X[i], store.Y[i], store.Level[i]) ? 1f : 0f;
            var a = _alpha[i];
            a = a < target ? MathF.Min(target, a + step) : MathF.Max(target, a - step);
            _alpha[i] = MathF.Abs(a - target) < 1e-4f ? target : a; // no float residue: a full fade ends exactly
        }
    }

    /// <summary>Sets every slot to fully visible (tests, free camera start).</summary>
    public void ShowAll() => Array.Fill(_alpha, 1f);
}
