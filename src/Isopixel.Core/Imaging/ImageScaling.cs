namespace Isopixel.Core.Imaging;

public static class ImageScaling
{
    /// <summary>
    /// Shrinks an image by an integer factor with a box filter. Color is averaged weighted by alpha so transparent
    /// pixels do not darken the edges. Used to scale the BRUTAL logo to atlas size (the license allows scaling only).
    /// </summary>
    public static RgbaImage BoxDownscale(RgbaImage source, int factor)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(factor, 1);
        if (source.Width % factor != 0 || source.Height % factor != 0)
            throw new ArgumentException($"{source.Width}x{source.Height} is not divisible by {factor}", nameof(factor));

        var width = source.Width / factor;
        var height = source.Height / factor;
        var pixels = new byte[width * height * 4];
        var samples = factor * factor;

        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                long r = 0;
                long g = 0;
                long b = 0;
                long a = 0;
                for (var dy = 0; dy < factor; dy++)
                {
                    for (var dx = 0; dx < factor; dx++)
                    {
                        var i = ((y * factor + dy) * source.Width + x * factor + dx) * 4;
                        var alpha = source.Pixels[i + 3];
                        r += source.Pixels[i] * alpha;
                        g += source.Pixels[i + 1] * alpha;
                        b += source.Pixels[i + 2] * alpha;
                        a += alpha;
                    }
                }

                var o = (y * width + x) * 4;
                if (a > 0)
                {
                    pixels[o] = (byte)((r + a / 2) / a);
                    pixels[o + 1] = (byte)((g + a / 2) / a);
                    pixels[o + 2] = (byte)((b + a / 2) / a);
                }

                pixels[o + 3] = (byte)((a + samples / 2) / samples);
            }
        }

        return new RgbaImage(width, height, pixels);
    }
}
