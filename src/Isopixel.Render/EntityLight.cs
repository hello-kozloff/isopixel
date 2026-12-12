using Isopixel.World;

namespace Isopixel.Render;

/// <summary>
/// Light for things that move: samples the sky above and the nearby lamps (ignoring walls) at an entity's position and
/// turns it into sprite flags or a model tint, using the current <see cref="Sun"/>.
/// </summary>
public sealed class EntityLight(WorldMap world)
{
    /// <summary>Sun and ambient for the current frame.</summary>
    public SceneLight Sun { get; set; } = SceneLight.Full;

    /// <summary>Sprite flags (lit bit, sky, lamp colour) for the sprite shader, which applies <see cref="Sun"/> itself.</summary>
    public uint SpriteFlags(float x, float y, int level)
    {
        LightField.Sample(world, x, y, level, out var sky, out var r, out var g, out var b);
        var lamp = (uint)Math.Min(255, (int)(r * 255f)) << 8 | (uint)Math.Min(255, (int)(g * 255f)) << 16 | (uint)Math.Min(255, (int)(b * 255f)) << 24;
        return SpriteInstance.PackLight(sky > 0.5f ? 127u : 0u, lamp);
    }

    /// <summary>Final light as a tint for models (their shader has no light of its own). Gamma-corrected because tints multiply in sRGB space.</summary>
    public uint ModelTint(float x, float y, int level)
    {
        LightField.Sample(world, x, y, level, out var sky, out var lr, out var lg, out var lb);
        var s = Sun;
        var k = sky + (1f - sky) * 0.35f;
        return SpriteInstance.PackTint(Encode(s.SunR * k + lr + s.AmbientR), Encode(s.SunG * k + lg + s.AmbientG), Encode(s.SunB * k + lb + s.AmbientB), 255);
    }

    private static byte Encode(float linear) => (byte)(MathF.Pow(Math.Clamp(linear, 0f, 1f), 1f / 2.2f) * 255f + 0.5f);
}
