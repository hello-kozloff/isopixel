using Isopixel.Core.Content;

namespace Isopixel.Core.Atlas;

/// <summary>One sprite of a manifest: its atlas name, its file (relative to the content root) and whether it gets a hit mask.</summary>
public sealed record SpriteEntry(string Name, string File, bool Mask);

/// <summary>One model of a manifest: its name and its file (relative to the content root).</summary>
public sealed record ModelEntry(string Name, string File);

/// <summary>
/// The list of sprites and models of a content root (<c>assets/sprites.json</c>):
/// <c>{ "schema": 1, "sprites": [ { "name", "file", "mask"? (default true) } ], "models"?: [ { "name", "file" } ] }</c>.
/// Atlas order is manifest order, so atlas pages (and every capture) are a function of this file, not of the file system.
/// Pure parsing (no I/O; <c>source</c> names the file in errors); duplicate names are errors.
/// </summary>
public sealed class SpriteManifest
{
    private static readonly string[] _spriteProperties = ["name", "file", "mask"];
    private static readonly string[] _modelProperties = ["name", "file"];

    private readonly Dictionary<string, int> _models;

    private SpriteManifest(SpriteEntry[] sprites, ModelEntry[] models, Dictionary<string, int> modelIndex)
    {
        Sprites = sprites;
        Models = models;
        _models = modelIndex;
    }

    /// <summary>The sprites in atlas order.</summary>
    public IReadOnlyList<SpriteEntry> Sprites { get; }

    public IReadOnlyList<ModelEntry> Models { get; }

    /// <summary>The file of the model of this name (relative to the content root).</summary>
    public string ModelFile(string name) =>
        _models.TryGetValue(name, out var index) ? Models[index].File : throw new KeyNotFoundException($"No model named '{name}' in the sprite manifest");

    public static SpriteManifest Parse(string json, string source)
    {
        using var document = JsonContent.Parse(json, source);
        var root = document.RootElement;
        JsonContent.RequireRoot(root, source, "sprites", "models");
        var spritesElement = JsonContent.RequireArray(root, "sprites", source);

        var sprites = new SpriteEntry[spritesElement.GetArrayLength()];
        var names = new HashSet<string>(StringComparer.Ordinal);
        var index = 0;
        foreach (var element in spritesElement.EnumerateArray())
        {
            var entry = ContentException.EntryOf("sprites", index);
            JsonContent.RequireObject(element, source, entry);
            var name = JsonContent.RequiredString(element, "name", source, entry);
            entry = ContentException.EntryOf("sprites", index, name);
            JsonContent.RejectUnknown(element, source, entry, _spriteProperties);
            if (!names.Add(name))
                throw new ContentException(source, entry, $"duplicate sprite name '{name}'");
            sprites[index++] = new SpriteEntry(name, JsonContent.RequiredString(element, "file", source, entry), JsonContent.GetBool(element, "mask", true, source, entry));
        }

        var models = Array.Empty<ModelEntry>();
        var modelIndex = new Dictionary<string, int>(StringComparer.Ordinal);
        if (root.TryGetProperty("models", out _))
        {
            var modelsElement = JsonContent.RequireArray(root, "models", source);
            models = new ModelEntry[modelsElement.GetArrayLength()];
            index = 0;
            foreach (var element in modelsElement.EnumerateArray())
            {
                var entry = ContentException.EntryOf("models", index);
                JsonContent.RequireObject(element, source, entry);
                var name = JsonContent.RequiredString(element, "name", source, entry);
                entry = ContentException.EntryOf("models", index, name);
                JsonContent.RejectUnknown(element, source, entry, _modelProperties);
                if (!modelIndex.TryAdd(name, index))
                    throw new ContentException(source, entry, $"duplicate model name '{name}'");
                models[index++] = new ModelEntry(name, JsonContent.RequiredString(element, "file", source, entry));
            }
        }

        return new SpriteManifest(sprites, models, modelIndex);
    }
}
