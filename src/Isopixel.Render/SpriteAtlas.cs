using Isopixel.Core.Atlas;
using Isopixel.Core.Imaging;

namespace Isopixel.Render;

/// <summary>A sprite's place in the texture array: page (layer), UV rectangle and size in texels.</summary>
public readonly record struct SpriteRegion(int Page, float U0, float V0, float U1, float V1, int Width, int Height);

/// <summary>Packs images into the pages of a <see cref="TextureArray"/> and remembers where each name went.</summary>
public sealed class SpriteAtlas(TextureArray texture)
{
    private readonly ShelfPacker _packer = new(texture.PageSize, texture.PageCount);
    private readonly Dictionary<string, SpriteRegion> _regions = new(StringComparer.Ordinal);

    public int PageCount => _packer.PageCount;

    public SpriteRegion Add(string name, RgbaImage image)
    {
        if (_regions.ContainsKey(name))
            throw new InvalidOperationException($"Sprite '{name}' is already in the atlas");
        if (!_packer.TryPack(image.Width, image.Height, out var rect))
            throw new InvalidOperationException($"Atlas is full ({texture.PageCount} pages of {texture.PageSize}), cannot add '{name}'");

        texture.Upload(rect.Page, rect.X, rect.Y, image.Width, image.Height, image.Pixels);

        var size = (float)texture.PageSize;
        var region = new SpriteRegion(
            rect.Page,
            rect.X / size,
            rect.Y / size,
            (rect.X + rect.Width) / size,
            (rect.Y + rect.Height) / size,
            image.Width,
            image.Height
        );
        _regions.Add(name, region);
        return region;
    }

    public SpriteRegion Get(string name) =>
        _regions.TryGetValue(name, out var region) ? region : throw new KeyNotFoundException($"No sprite '{name}' in the atlas");
}
