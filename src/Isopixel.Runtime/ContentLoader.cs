using Isopixel.Core.Atlas;
using Isopixel.Core.Content;
using Isopixel.Core.Imaging;
using Isopixel.Runtime.Input;

namespace Isopixel.Runtime;

/// <summary>
/// Loads a content root's files through its manifest (<see cref="SpriteManifest"/>): the only list of what is loaded, so the
/// atlas order never depends on the file system. Paths are relative to <see cref="GameContext.ContentPath"/>.
/// </summary>
public static class ContentLoader
{
    /// <summary>The manifest of the content root, <c>assets/sprites.json</c> by default.</summary>
    public const string MANIFEST = "sprites.json";

    /// <summary>
    /// Reads <paramref name="manifest"/> and adds every sprite to the context's atlas in manifest order (and its mask, unless
    /// <c>"mask": false</c>). A missing file is a <see cref="ContentException"/>.
    /// </summary>
    public static SpriteManifest LoadSprites(GameContext context, string manifest = MANIFEST)
    {
        var path = GameContext.ContentPath(manifest);
        if (!File.Exists(path))
            throw new ContentException(manifest, "", "file not found");
        var sprites = SpriteManifest.Parse(File.ReadAllText(path), manifest);
        for (var i = 0; i < sprites.Sprites.Count; i++)
        {
            var sprite = sprites.Sprites[i];
            var file = GameContext.ContentPath(sprite.File);
            if (!File.Exists(file))
                throw new ContentException(manifest, ContentException.EntryOf("sprites", i, sprite.Name), $"file '{sprite.File}' not found");
            var image = PngReader.Decode(File.ReadAllBytes(file));
            var region = context.Atlas.Add(sprite.Name, image);
            if (sprite.Mask)
                context.Masks.Add(region, image);
        }

        return sprites;
    }

    /// <summary>The game's input bindings, <c>assets/input.json</c> by default.</summary>
    public const string INPUT = "input.json";

    /// <summary>
    /// Reads the game's input bindings and has <see cref="GameContext.Input"/> use them (over the runtime's tool defaults). Call at load,
    /// before registering actions.
    /// </summary>
    public static InputBindings LoadInput(GameContext context, string file = INPUT)
    {
        var path = GameContext.ContentPath(file);
        if (!File.Exists(path))
            throw new ContentException(file, "", "file not found");
        var bindings = InputBindings.Parse(File.ReadAllText(path), file);
        context.Input.Use(bindings);
        return bindings;
    }

    /// <summary>The full path of the model of this name in <paramref name="manifest"/>.</summary>
    public static string ModelPath(SpriteManifest manifest, string name) => GameContext.ContentPath(manifest.ModelFile(name));
}
