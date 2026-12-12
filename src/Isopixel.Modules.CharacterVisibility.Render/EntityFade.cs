using Isopixel.Core;
using Isopixel.Sim;
using Isopixel.Modules.BuildingInteriors;

namespace Isopixel.Modules.CharacterVisibility;

/// <summary>
/// How visible each entity is, 0..1 per store slot (M7.5, Project Zomboid: a character out of sight fades out, one that comes into
/// sight fades in). The target is 1 for the player, otherwise whether the player sees the entity's cell (see <see cref="Sees"/>);
/// alpha moves toward it in <c>seconds</c>. Builders skip entities at 0 and dither the ones in between. No allocation after construction.
/// </summary>
public sealed class EntityFade(int capacity)
{
    private readonly float[] _alpha = new float[capacity];

    /// <summary>Opacity per store slot, as the entity builders take it.</summary>
    public ReadOnlySpan<float> Values => _alpha;

    /// <summary>Opacity of the entity in a store slot.</summary>
    public float Alpha(int slot) => (uint)slot < (uint)_alpha.Length ? _alpha[slot] : 1f;

    /// <summary>
    /// Whether the player sees something standing at (x, y) on <paramref name="level"/>. Its level must be drawn by the view cut; then on
    /// the player's level its cell must be in sight, below it the cell of its column on the player's level (seen through the open air
    /// above it, the rule sprite.vert shades lower levels by), above it nothing more (the view cut decides). Everything is seen without
    /// a vision field (free camera).
    /// </summary>
    public static bool Sees(VisionField? vision, ViewCut? view, float x, float y, int level)
    {
        var cx = (int)MathF.Floor(x);
        var cy = (int)MathF.Floor(y);
        if (view is { Enabled: true } && !view.IsDrawn(cx, cy, level))
            return false;
        return vision is not { Enabled: true } || level > vision.Level || vision.CanSee(cx, cy);
    }

    /// <summary>Moves every live slot toward its target; dead slots drop to 0 so a new entity in the slot fades in.</summary>
    public void Update(EntityStore store, EntityId player, VisionField? vision, ViewCut? view, float deltaSeconds, float seconds = VisibilityTuning.ENTITY_FADE)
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
