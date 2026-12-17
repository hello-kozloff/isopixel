using Brutal.ImGuiApi;
using Brutal.Numerics;
using Isopixel.Core.Atlas;
using Isopixel.Core.Imaging;
using Isopixel.Render;
using Isopixel.World;

namespace Isopixel.Runtime;

/// <summary>
/// Small pictures of the tiles for tool windows: every tile's sprite, cropped to its opaque pixels, packed into one
/// <see cref="UiTexture"/> registered with ImGui. <see cref="Draw"/> fits a tile's picture into a square of the window's draw list.
/// Built once at load (decodes the tile PNGs again); dispose it with the game.
/// </summary>
public sealed class TileIcons : IDisposable
{
    private readonly FrameRenderer _renderer;
    private readonly UiTexture _texture;
    private readonly ImTextureRef _ref;
    private readonly (float2 Uv0, float2 Uv1, int Width, int Height)[] _icons;

    private TileIcons(FrameRenderer renderer, UiTexture texture, (float2, float2, int, int)[] icons)
    {
        _renderer = renderer;
        _texture = texture;
        _icons = icons;
        _ref = renderer.AddUiTexture(texture);
    }

    /// <summary>Builds the icons of every tile of <paramref name="tiles"/> from the sprite files named in <paramref name="sprites"/>.</summary>
    public static TileIcons Load(GameContext context, SpriteManifest sprites, TileRegistry tiles)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(sprites);
        ArgumentNullException.ThrowIfNull(tiles);
        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var sprite in sprites.Sprites)
            files[sprite.Name] = sprite.File;

        var images = new RgbaImage?[tiles.Count + 1];
        var decoded = new Dictionary<string, RgbaImage>(StringComparer.Ordinal);
        for (ushort id = 1; id <= tiles.Count; id++)
        {
            if (!tiles.IsDefined(id) || !files.TryGetValue(tiles[id].Sprite, out var file))
                continue;
            if (!decoded.TryGetValue(file, out var image))
            {
                image = Crop(PngReader.Decode(File.ReadAllBytes(GameContext.ContentPath(file))));
                decoded[file] = image;
            }

            images[id] = image;
        }

        for (var size = 256; ; size *= 2)
        {
            if (TryPack(images, size, out var sheet, out var icons))
                return new TileIcons(context.Renderer, new UiTexture(context.Vulkan, sheet), icons);
            if (size >= 4096)
                throw new InvalidOperationException("Tile icons do not fit a 4096 px sheet");
        }
    }

    /// <summary>
    /// Draws the tile's picture, scaled to fit a <paramref name="size"/> square at <paramref name="min"/> (screen position) and centred in it.
    /// False when the tile has no picture.
    /// </summary>
    public bool Draw(ImDrawListPtr drawList, ushort id, float2 min, float size)
    {
        if (id >= _icons.Length || _icons[id].Width == 0)
            return false;
        var (uv0, uv1, width, height) = _icons[id];
        var scale = size / Math.Max(width, height);
        var w = width * scale;
        var h = height * scale;
        var at = new float2(min.X + (size - w) * 0.5f, min.Y + (size - h) * 0.5f);
        drawList.AddImage(_ref, at, new float2(at.X + w, at.Y + h), uv0, uv1);
        return true;
    }

    public void Dispose()
    {
        _renderer.RemoveUiTexture(_ref);
        _texture.Dispose();
    }

    private static bool TryPack(RgbaImage?[] images, int size, out RgbaImage sheet, out (float2, float2, int, int)[] icons)
    {
        var packer = new ShelfPacker(size, 1);
        var pixels = new byte[size * size * 4];
        icons = new (float2, float2, int, int)[images.Length];
        var placed = new Dictionary<RgbaImage, (float2, float2, int, int)>(ReferenceEqualityComparer.Instance);
        sheet = new RgbaImage(size, size, pixels);
        for (var id = 1; id < images.Length; id++)
        {
            if (images[id] is not { } image)
                continue;
            if (placed.TryGetValue(image, out var known))
            {
                icons[id] = known;
                continue;
            }

            if (!packer.TryPack(image.Width, image.Height, out var rect))
                return false;
            for (var y = 0; y < image.Height; y++)
                image.Pixels.AsSpan(y * image.Width * 4, image.Width * 4).CopyTo(pixels.AsSpan(((rect.Y + y) * size + rect.X) * 4));
            var icon = (new float2(rect.X / (float)size, rect.Y / (float)size), new float2((rect.X + image.Width) / (float)size, (rect.Y + image.Height) / (float)size), image.Width, image.Height);
            placed[image] = icon;
            icons[id] = icon;
        }

        return true;
    }

    /// <summary>The image cut to its pixels with any alpha (an empty image stays 1x1).</summary>
    private static RgbaImage Crop(RgbaImage image)
    {
        int minX = image.Width, minY = image.Height, maxX = -1, maxY = -1;
        for (var y = 0; y < image.Height; y++)
        {
            for (var x = 0; x < image.Width; x++)
            {
                if (image.Pixels[(y * image.Width + x) * 4 + 3] == 0)
                    continue;
                minX = Math.Min(minX, x);
                maxX = Math.Max(maxX, x);
                minY = Math.Min(minY, y);
                maxY = Math.Max(maxY, y);
            }
        }

        if (maxX < 0)
            return new RgbaImage(1, 1, new byte[4]);
        var width = maxX - minX + 1;
        var height = maxY - minY + 1;
        var pixels = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
            image.Pixels.AsSpan(((minY + y) * image.Width + minX) * 4, width * 4).CopyTo(pixels.AsSpan(y * width * 4));
        return new RgbaImage(width, height, pixels);
    }
}
