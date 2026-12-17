using Isopixel.Core.Content;
using Isopixel.Modules.Items;
using Isopixel.Sim;
using Isopixel.World;

namespace Isopixel.Tests.Core;

/// <summary>Schema versions and content errors shared by every definition file (ADR 0010).</summary>
public sealed class ContentSchemaTests
{
    public static TheoryData<string> Registries => ["tiles", "items", "clips"];

    private static void Parse(string array, string json)
    {
        switch (array)
        {
            case "tiles":
                TileRegistry.Parse(json, "tiles.json");
                break;
            case "items":
                ItemRegistry.Parse(json, "items.json");
                break;
            default:
                AnimationSet.Parse(json, "animations.json", EntitySimulation.TICK_RATE);
                break;
        }
    }

    private static string Entry(string array) => array == "clips"
        ? """{ "name": "a", "fps": 1, "frames": ["x"] }"""
        : """{ "name": "a" }""";

    [Theory]
    [MemberData(nameof(Registries))]
    public void ValidFileParses(string array) => Parse(array, $$"""{ "schema": 1, "{{array}}": [ {{Entry(array)}} ] }""");

    [Theory]
    [MemberData(nameof(Registries))]
    public void MissingSchemaIsAnError(string array)
    {
        var e = Assert.Throws<ContentException>(() => Parse(array, $$"""{ "{{array}}": [ {{Entry(array)}} ] }"""));
        Assert.Contains("missing \"schema\"", e.Message);
        Assert.Equal("", e.Entry);
    }

    [Theory]
    [MemberData(nameof(Registries))]
    public void OtherSchemaVersionIsAnError(string array)
    {
        var e = Assert.Throws<ContentException>(() => Parse(array, $$"""{ "schema": 2, "{{array}}": [ {{Entry(array)}} ] }"""));
        Assert.Contains("unsupported schema 2", e.Message);
    }

    [Theory]
    [MemberData(nameof(Registries))]
    public void UnknownRootPropertyIsAnError(string array)
    {
        var e = Assert.Throws<ContentException>(() => Parse(array, $$"""{ "schema": 1, "extra": 0, "{{array}}": [ {{Entry(array)}} ] }"""));
        Assert.Contains("unknown property 'extra'", e.Message);
    }

    [Theory]
    [MemberData(nameof(Registries))]
    public void UnknownEntryPropertyNamesFileIndexAndName(string array)
    {
        var second = Entry(array).Replace("\"a\"", "\"b\"", StringComparison.Ordinal).Replace(" }", ", \"colour\": 1 }", StringComparison.Ordinal);
        var e = Assert.Throws<ContentException>(() => Parse(array, $$"""{ "schema": 1, "{{array}}": [ {{Entry(array)}}, {{second}} ] }"""));
        var file = array switch
        {
            "tiles" => "tiles.json",
            "items" => "items.json",
            _ => "animations.json",
        };
        Assert.Equal(file, e.File);
        Assert.Equal($"{array}[1] 'b'", e.Entry);
        Assert.Equal($"{file}: {array}[1] 'b': unknown property 'colour'", e.Message);
    }

    [Fact]
    public void ValueErrorsNameTheEntry()
    {
        var e = Assert.Throws<ContentException>(() => TileRegistry.Parse("""{ "schema": 1, "tiles": [ { "name": "a" }, { "name": "b", "layer": 16 } ] }""", "tiles.json"));
        Assert.Equal("tiles.json: tiles[1] 'b': layer 16 is outside 0..15", e.Message);
        e = Assert.Throws<ContentException>(() => ItemRegistry.Parse("""{ "schema": 1, "items": [ { "name": "a", "stack": "many" } ] }""", "items.json"));
        Assert.Equal("items.json: items[0] 'a': 'stack' must be an integer", e.Message);
        e = Assert.Throws<ContentException>(() => AnimationSet.Parse("""{ "schema": 1, "clips": [ { "name": "a", "fps": 0, "frames": ["x"] } ] }""", "animations.json", 20));
        Assert.Equal("animations.json: clips[0] 'a': fps must be in (0, 20]", e.Message);
    }

    [Fact]
    public void MalformedJsonNamesTheFile()
    {
        var e = Assert.Throws<ContentException>(() => TileRegistry.Parse("{ \"schema\": 1, ", "tiles.json"));
        Assert.StartsWith("tiles.json: not valid JSON", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void EveryShippedContentFileHasSchemaOneAndParses()
    {
        // Every definition file of every sample, plus the manifests at the content root: a new file needs a parser here.
        var files = 0;
        foreach (var assets in Directory.GetDirectories(Path.Combine(RepoRoot.Path, "samples"), "assets", SearchOption.AllDirectories))
        {
            var paths = new List<string>(Directory.GetFiles(Path.Combine(assets, "defs"), "*.json"))
            {
                Path.Combine(assets, "sprites.json"),
                Path.Combine(assets, "input.json"),
            };
            if (File.Exists(Path.Combine(assets, "builder-input.json")))
                paths.Add(Path.Combine(assets, "builder-input.json"));
            var tiles = TileRegistry.Parse(File.ReadAllText(Path.Combine(assets, "defs", "tiles.json")), "tiles.json");
            foreach (var path in paths)
            {
                var json = File.ReadAllText(path);
                var name = Path.GetFileName(path);
                _ = name switch
                {
                    "tiles.json" => TileRegistry.Parse(json, name),
                    "items.json" => ItemRegistry.Parse(json, name),
                    "animations.json" => AnimationSet.Parse(json, name, EntitySimulation.TICK_RATE),
                    "entities.json" => EntityDefRegistry.Parse(json, name),
                    "sprites.json" => Isopixel.Core.Atlas.SpriteManifest.Parse(json, name),
                    "input.json" or "builder-input.json" => (object)Isopixel.Runtime.Input.InputBindings.Parse(json, name),
                    "palette.json" => Isopixel.Runtime.TilePalette.Parse(json, name, tiles),
                    _ => throw new InvalidOperationException($"No parser for content file {path}"),
                };
                files++;
            }
        }

        Assert.True(files >= 6, $"{files} files");
    }

    [Fact]
    public void ShippedDefinitionFilesHaveSchemaOne()
    {
        var defs = Path.Combine(RepoRoot.SampleAssets, "defs");
        _ = TileRegistry.Parse(File.ReadAllText(Path.Combine(defs, "tiles.json")), "tiles.json");
        _ = ItemRegistry.Parse(File.ReadAllText(Path.Combine(defs, "items.json")), "items.json");
        _ = AnimationSet.Parse(File.ReadAllText(Path.Combine(defs, "animations.json")), "animations.json", EntitySimulation.TICK_RATE);
    }
}
