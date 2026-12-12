using System.Buffers.Binary;
using System.IO.Compression;

namespace Isopixel.Core.Imaging;

/// <summary>Decoded image: tightly packed RGBA8, row 0 at the top.</summary>
public sealed record RgbaImage(int Width, int Height, byte[] Pixels);

/// <summary>
/// Minimal PNG decoder for the content pipeline: 8-bit RGBA (color type 6) or RGB (2), non-interlaced.
/// That is what Aseprite and the test generator export; anything else fails loudly instead of rendering wrong.
/// Colors stay sRGB encoded (the atlas texture is an sRGB format and decodes them in hardware).
/// </summary>
public static class PngReader
{
    private static ReadOnlySpan<byte> Signature => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    public static RgbaImage Decode(ReadOnlySpan<byte> data)
    {
        if (data.Length < 8 || !data[..8].SequenceEqual(Signature))
            throw new InvalidDataException("Not a PNG file");

        var position = 8;
        var width = 0;
        var height = 0;
        var channels = 0;
        using var compressed = new MemoryStream();
        var sawHeader = false;

        while (position + 12 <= data.Length)
        {
            var length = (int)BinaryPrimitives.ReadUInt32BigEndian(data[position..]);
            var type = data.Slice(position + 4, 4);
            if (length < 0 || position + 12 + length > data.Length)
                throw new InvalidDataException("Truncated PNG chunk");
            var body = data.Slice(position + 8, length);
            position += 12 + length;

            if (type.SequenceEqual("IHDR"u8))
            {
                width = (int)BinaryPrimitives.ReadUInt32BigEndian(body);
                height = (int)BinaryPrimitives.ReadUInt32BigEndian(body[4..]);
                var bitDepth = body[8];
                var colorType = body[9];
                var interlace = body[12];
                if (bitDepth != 8 || interlace != 0 || colorType is not (2 or 6))
                    throw new NotSupportedException(
                        $"PNG must be 8-bit RGB or RGBA, not interlaced (bit depth {bitDepth}, color type {colorType}, interlace {interlace})"
                    );
                if (width <= 0 || height <= 0)
                    throw new InvalidDataException("PNG has no pixels");
                channels = colorType == 6 ? 4 : 3;
                sawHeader = true;
            }
            else if (type.SequenceEqual("IDAT"u8))
            {
                compressed.Write(body);
            }
            else if (type.SequenceEqual("IEND"u8))
            {
                break;
            }
        }

        if (!sawHeader)
            throw new InvalidDataException("PNG has no IHDR");

        var stride = width * channels;
        var raw = new byte[(stride + 1) * height];
        compressed.Position = 0;
        using (var zlib = new ZLibStream(compressed, CompressionMode.Decompress))
            zlib.ReadExactly(raw);

        var pixels = new byte[width * height * 4];
        var previous = new byte[stride];
        var current = new byte[stride];
        for (var y = 0; y < height; y++)
        {
            var rowStart = y * (stride + 1);
            var filter = raw[rowStart];
            raw.AsSpan(rowStart + 1, stride).CopyTo(current);
            Unfilter(filter, current, previous, channels);

            var output = pixels.AsSpan(y * width * 4, width * 4);
            for (var x = 0; x < width; x++)
            {
                output[x * 4] = current[x * channels];
                output[x * 4 + 1] = current[x * channels + 1];
                output[x * 4 + 2] = current[x * channels + 2];
                output[x * 4 + 3] = channels == 4 ? current[x * channels + 3] : (byte)255;
            }

            (previous, current) = (current, previous);
        }

        return new RgbaImage(width, height, pixels);
    }

    private static void Unfilter(byte filter, Span<byte> row, ReadOnlySpan<byte> previous, int bytesPerPixel)
    {
        for (var i = 0; i < row.Length; i++)
        {
            var left = i >= bytesPerPixel ? row[i - bytesPerPixel] : 0;
            var up = previous[i];
            var upLeft = i >= bytesPerPixel ? previous[i - bytesPerPixel] : 0;
            row[i] = filter switch
            {
                0 => row[i],
                1 => (byte)(row[i] + left),
                2 => (byte)(row[i] + up),
                3 => (byte)(row[i] + ((left + up) >> 1)),
                4 => (byte)(row[i] + Paeth(left, up, upLeft)),
                _ => throw new InvalidDataException($"Unknown PNG filter {filter}"),
            };
        }
    }

    private static int Paeth(int a, int b, int c)
    {
        var p = a + b - c;
        var pa = Math.Abs(p - a);
        var pb = Math.Abs(p - b);
        var pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }
}
