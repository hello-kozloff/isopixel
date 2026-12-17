using Isopixel.Core.Content;
using Isopixel.Runtime;
using Isopixel.World;

namespace Isopixel.Tests.Tools;

public sealed class TilePaletteTests
{
    private static readonly TileRegistry _tiles = TileRegistry.Parse("""
        { "schema": 1, "tiles": [ { "name": "grass" }, { "name": "wall", "shape": "wall", "spriteWest": "w" }, { "name": "dirt" } ] }
        """, "tiles.json");

    private static TilePalette Parse(string groups) => TilePalette.Parse($$"""{ "schema": 1, "groups": [ {{groups}} ] }""", "palette.json", _tiles);

    [Fact]
    public void GroupsKeepTheirOrderAndUnlistedTilesGoToOther()
    {
        var palette = Parse("""{ "name": "Ground", "tiles": ["dirt", "grass"] }""");
        Assert.Equal(2, palette.Count);
        Assert.Equal("Ground", palette[0].Name);
        Assert.Equal([_tiles.IdOf("dirt"), _tiles.IdOf("grass")], palette[0].Tiles);
        Assert.Equal("Other", palette[1].Name);
        Assert.Equal([_tiles.IdOf("wall")], palette[1].Tiles);
        Assert.Equal("Ground (2)\0"u8.ToArray(), palette[0].Label);
        Assert.Equal("dirt\0"u8.ToArray(), palette.Label(_tiles.IdOf("dirt")).ToArray());
    }

    [Fact]
    public void UnknownOrRepeatedTilesAreContentErrors()
    {
        Assert.Contains("'roof'", Assert.Throws<ContentException>(() => Parse("""{ "name": "A", "tiles": ["roof"] }""")).Message);
        Assert.Contains("already", Assert.Throws<ContentException>(() => Parse("""{ "name": "A", "tiles": ["dirt"] }, { "name": "B", "tiles": ["dirt"] }""")).Message);
    }

    [Fact]
    public void ByShapeSplitsFloorsWallsAndStairs()
    {
        var palette = TilePalette.ByShape(_tiles);
        Assert.Equal(["Floors", "Walls"], [palette[0].Name, palette[1].Name]);
    }

    [Fact]
    public void TheSamplePaletteNamesEveryShippedTile()
    {
        var tiles = TileRegistry.Parse(File.ReadAllText(Path.Combine(RepoRoot.SampleAssets, "defs", "tiles.json")), "tiles.json");
        var palette = TilePalette.Parse(File.ReadAllText(Path.Combine(RepoRoot.SampleAssets, "defs", "palette.json")), "palette.json", tiles);
        for (var g = 0; g < palette.Count; g++)
            Assert.NotEqual("Other", palette[g].Name);
    }
}
