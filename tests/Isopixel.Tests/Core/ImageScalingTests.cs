using Isopixel.Core.Imaging;

namespace Isopixel.Tests.Core;

public sealed class ImageScalingTests
{
    [Fact]
    public void AveragesOpaqueBlock()
    {
        var pixels = new byte[2 * 2 * 4];
        for (var p = 0; p < 4; p++)
        {
            pixels[p * 4] = (byte)(p * 60);
            pixels[p * 4 + 3] = 255;
        }

        var result = ImageScaling.BoxDownscale(new RgbaImage(2, 2, pixels), 2);
        Assert.Equal((1, 1), (result.Width, result.Height));
        Assert.Equal(90, result.Pixels[0]);
        Assert.Equal(255, result.Pixels[3]);
    }

    [Fact]
    public void TransparentPixelsDoNotDarkenColor()
    {
        // Left column opaque white, right column fully transparent black.
        byte[] pixels = [255, 255, 255, 255, 0, 0, 0, 0, 255, 255, 255, 255, 0, 0, 0, 0];
        var result = ImageScaling.BoxDownscale(new RgbaImage(2, 2, pixels), 2);
        Assert.Equal(255, result.Pixels[0]);
        Assert.Equal(128, result.Pixels[3]);
    }

    [Fact]
    public void RejectsIndivisibleSize()
    {
        Assert.Throws<ArgumentException>(() => ImageScaling.BoxDownscale(new RgbaImage(3, 2, new byte[24]), 2));
    }

    [Fact]
    public void BrandLogoIsRgba4096x896()
    {
        var logo = PngReader.Decode(File.ReadAllBytes(Path.Combine(RepoRoot.Path, "src", "Isopixel.Runtime", "assets", "brand", "LOGO_BRUTAL_WHT.png")));
        Assert.Equal((4096, 896), (logo.Width, logo.Height));
    }
}
