using System.Text;
using Isopixel.Core.Imaging;

namespace Isopixel.Tests.Core;

public sealed class PngWriterTests
{
    [Fact]
    public void Crc32MatchesTheStandardCheckValue() => Assert.Equal(0xCBF43926u, PngWriter.Crc32(Encoding.ASCII.GetBytes("123456789")));

    [Fact]
    public void EncodedImageDecodesToTheSamePixels()
    {
        var pixels = new byte[7 * 5 * 4];
        for (var i = 0; i < pixels.Length; i++)
            pixels[i] = (byte)(i * 37 + 11);
        var image = new RgbaImage(7, 5, pixels);
        var decoded = PngReader.Decode(PngWriter.Encode(image));
        Assert.Equal(7, decoded.Width);
        Assert.Equal(5, decoded.Height);
        Assert.Equal(pixels, decoded.Pixels);
    }

    [Fact]
    public void SameImageGivesTheSameBytes()
    {
        var image = new RgbaImage(16, 16, new byte[16 * 16 * 4]);
        Assert.Equal(PngWriter.Encode(image), PngWriter.Encode(image));
    }
}
