namespace Isopixel.World;

/// <summary>A point light on one level: tile cell, colour (0..255 per channel) and reach in tiles.</summary>
public readonly record struct LightSource(int X, int Y, int Level, byte R, byte G, byte B, int Radius);

/// <summary>
/// Time of day to light: sun colour and a faint ambient floor, both as linear multipliers (1 = unlit white).
/// Piecewise linear through hand-picked keyframes; pure functions of the hour (0..24, wraps).
/// </summary>
public static class DayCycle
{
    private static readonly (float Hour, float R, float G, float B)[] _keys =
    [
        (0f, 0.10f, 0.13f, 0.28f),
        (5f, 0.12f, 0.15f, 0.30f),
        (6.5f, 0.95f, 0.55f, 0.35f),
        (8f, 1.00f, 0.92f, 0.82f),
        (12f, 1.00f, 1.00f, 1.00f),
        (17f, 1.00f, 0.95f, 0.85f),
        (19f, 1.00f, 0.50f, 0.30f),
        (20.5f, 0.14f, 0.16f, 0.32f),
        (24f, 0.10f, 0.13f, 0.28f),
    ];

    /// <summary>Colour of the sun (or moon) light for an hour of the day.</summary>
    public static (float R, float G, float B) Sun(float hour)
    {
        hour -= MathF.Floor(hour / 24f) * 24f;
        for (var i = 1; i < _keys.Length; i++)
        {
            var b = _keys[i];
            if (hour > b.Hour)
                continue;
            var a = _keys[i - 1];
            var t = (hour - a.Hour) / (b.Hour - a.Hour);
            return (a.R + (b.R - a.R) * t, a.G + (b.G - a.G) * t, a.B + (b.B - a.B) * t);
        }

        return (_keys[0].R, _keys[0].G, _keys[0].B);
    }

    /// <summary>Light that is always there, so nothing is pure black.</summary>
    public static (float R, float G, float B) Ambient => (0.035f, 0.04f, 0.07f);
}
