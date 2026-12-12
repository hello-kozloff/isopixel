using Isopixel.Core.Imaging;

namespace Isopixel.Tests.Core;

public sealed class PngReaderTests
{
    private static string Asset(string name) => Path.Combine(RepoRoot.Path, "assets", "test", name);

    [Fact]
    public void DecodesGeneratedTileWithTransparentCorners()
    {
        var image = PngReader.Decode(File.ReadAllBytes(Asset("grass_a.png")));
        Assert.Equal(64, image.Width);
        Assert.Equal(32, image.Height);
        Assert.Equal(64 * 32 * 4, image.Pixels.Length);
        Assert.Equal(0, image.Pixels[3]); // top-left corner is outside the diamond
        var center = (16 * 64 + 32) * 4;
        Assert.Equal(255, image.Pixels[center + 3]);
        Assert.True(image.Pixels[center + 1] > image.Pixels[center]); // grass is green dominant
    }

    [Fact]
    public void RejectsNonPng()
    {
        Assert.Throws<InvalidDataException>(() => PngReader.Decode(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9 }));
    }

    [Fact]
    public void DecodesBlockSizedForOneTileFootprint()
    {
        var image = PngReader.Decode(File.ReadAllBytes(Asset("block_brick.png")));
        Assert.Equal((64, 128), (image.Width, image.Height));
    }
}
