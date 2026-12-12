using Isopixel.Core.Imaging;

namespace Isopixel.Render;

/// <summary>1-bit alpha mask of one sprite image: a texel is opaque where the sprite shader keeps it (alpha at least 0.5).</summary>
public sealed class SpriteMask
{
    private readonly ulong[] _bits;

    public SpriteMask(RgbaImage image)
    {
        ArgumentNullException.ThrowIfNull(image);
        Width = image.Width;
        Height = image.Height;
        _bits = new ulong[(Width * Height + 63) / 64];
        for (var i = 0; i < Width * Height; i++)
        {
            if (image.Pixels[i * 4 + 3] >= 128)
                _bits[i >> 6] |= 1UL << (i & 63);
        }
    }

    public int Width { get; }

    public int Height { get; }

    /// <summary>Opaque texel; false outside the image.</summary>
    public bool this[int x, int y] => (uint)x < (uint)Width && (uint)y < (uint)Height && (_bits[(y * Width + x) >> 6] & 1UL << ((y * Width + x) & 63)) != 0;

    public int OpaqueCount
    {
        get
        {
            var count = 0;
            foreach (var word in _bits)
                count += System.Numerics.BitOperations.PopCount(word);
            return count;
        }
    }
}

/// <summary>
/// Alpha masks of the atlas sprites, found again from a <see cref="SpriteInstance"/> by its page and UV corner. Lets
/// the occlusion audit (CharacterVisibility module) rasterise a frame on the CPU the way the sprite shader does.
/// </summary>
public sealed class SpriteMasks(int pageSize)
{
    private readonly Dictionary<long, SpriteMask> _masks = [];

    public int Count => _masks.Count;

    public void Add(in SpriteRegion region, RgbaImage image) => _masks[Key(region.Page, region.U0, region.V0)] = new SpriteMask(image);

    public SpriteMask? Get(in SpriteRegion region) => _masks.GetValueOrDefault(Key(region.Page, region.U0, region.V0));

    /// <summary>The mask of the image an instance draws (mirrored instances swap U0 and U1).</summary>
    public SpriteMask? Get(in SpriteInstance sprite) => _masks.GetValueOrDefault(Key((int)sprite.Layer, MathF.Min(sprite.U0, sprite.U1), sprite.V0));

    private long Key(int page, float u, float v)
    {
        var x = (long)MathF.Round(u * pageSize);
        var y = (long)MathF.Round(v * pageSize);
        return (long)page << 40 | y << 20 | x;
    }
}
