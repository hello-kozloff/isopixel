using Isopixel.Core.Atlas;
using Isopixel.Core.Content;

namespace Sample.Character.Tests.Render;

/// <summary>The sprite manifest decides the atlas order (E1 phase 2).</summary>
public sealed class SpriteManifestTests
{
    private static SpriteManifest Shipped() =>
        SpriteManifest.Parse(File.ReadAllText(Path.Combine(RepoRoot.SampleAssets, "sprites.json")), "sprites.json");

    [Fact]
    public void ParsesSpritesInOrderWithMaskDefaultAndModels()
    {
        var manifest = SpriteManifest.Parse("""
            { "schema": 1, "sprites": [ { "name": "b", "file": "x/b.png" }, { "name": "a", "file": "x/a.png", "mask": false } ],
              "models": [ { "name": "m", "file": "models/m.glb" } ] }
            """, "sprites.json");
        Assert.Equal(["b", "a"], manifest.Sprites.Select(s => s.Name));
        Assert.True(manifest.Sprites[0].Mask);
        Assert.False(manifest.Sprites[1].Mask);
        Assert.Equal("models/m.glb", manifest.ModelFile("m"));
        Assert.Throws<KeyNotFoundException>(() => manifest.ModelFile("n"));
    }

    [Fact]
    public void RejectsDuplicatesUnknownPropertiesAndMissingFiles()
    {
        var e = Assert.Throws<ContentException>(() => SpriteManifest.Parse("""{ "schema": 1, "sprites": [ { "name": "a", "file": "a.png" }, { "name": "a", "file": "b.png" } ] }""", "sprites.json"));
        Assert.Equal("sprites.json: sprites[1] 'a': duplicate sprite name 'a'", e.Message);
        Assert.Throws<ContentException>(() => SpriteManifest.Parse("""{ "schema": 1, "sprites": [ { "name": "a" } ] }""", "sprites.json"));
        Assert.Throws<ContentException>(() => SpriteManifest.Parse("""{ "schema": 1, "sprites": [ { "name": "a", "file": "a.png", "page": 2 } ] }""", "sprites.json"));
        Assert.Throws<ContentException>(() => SpriteManifest.Parse("""{ "schema": 1, "sprites": [], "models": [ { "name": "m", "file": "a" }, { "name": "m", "file": "b" } ] }""", "sprites.json"));
        Assert.Throws<ContentException>(() => SpriteManifest.Parse("""{ "sprites": [] }""", "sprites.json"));
    }

    [Fact]
    public void EveryPngOfTheSampleIsListedOnceAndEveryListedFileExists()
    {
        var manifest = Shipped();
        var listed = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var sprite in manifest.Sprites)
        {
            Assert.True(File.Exists(Path.Combine(RepoRoot.SampleAssets, sprite.File)), sprite.File);
            listed[sprite.File] = listed.GetValueOrDefault(sprite.File) + 1;
        }

        foreach (var path in Directory.GetFiles(Path.Combine(RepoRoot.SampleAssets, "test"), "*.png"))
        {
            var file = "test/" + Path.GetFileName(path);
            Assert.True(listed.TryGetValue(file, out var count) && count == 1, $"{file} is listed {count} times in sprites.json");
        }

        foreach (var model in manifest.Models)
            Assert.True(File.Exists(Path.Combine(RepoRoot.SampleAssets, model.File)), model.File);
    }

    [Fact]
    public void ManifestOrderIsTheOldOrdinalFolderOrder()
    {
        // Before E1 the sample loaded every assets/test/*.png in ordinal order; the capture hashes depend on that atlas order.
        var scanned = Directory.GetFiles(Path.Combine(RepoRoot.SampleAssets, "test"), "*.png").Order(StringComparer.Ordinal)
            .Select(Path.GetFileNameWithoutExtension).ToArray();
        Assert.Equal(scanned, Shipped().Sprites.Select(s => s.Name).ToArray());
    }
}
