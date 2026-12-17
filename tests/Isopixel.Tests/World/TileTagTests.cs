using Isopixel.Core.Content;
using Isopixel.Sim;
using Isopixel.World;

namespace Isopixel.Tests.World;

/// <summary>Tile shapes, tags and movement properties (E1 phase 1, ADR 0010).</summary>
public sealed class TileTagTests
{
    private static TileRegistry Parse(string tiles) => TileRegistry.Parse($$"""{ "schema": 1, "tiles": [ {{tiles}} ] }""", "tiles.json");

    [Fact]
    public void TagsAreInternedPerRegistryIntoOneBitEach()
    {
        var tiles = Parse("""{ "name": "a", "tags": ["wet", "cold"] }, { "name": "b", "tags": ["cold"] }, { "name": "c" }""");
        var wet = tiles.Tag("wet");
        var cold = tiles.Tag("cold");
        Assert.NotEqual(wet, cold);
        Assert.Equal(1, System.Numerics.BitOperations.PopCount(wet.Mask));
        Assert.True(tiles[1].Has(wet) && tiles[1].Has(cold));
        Assert.True(!tiles[2].Has(wet) && tiles[2].Has(cold));
        Assert.False(tiles[3].Has(cold));
        Assert.False(tiles.TryTag("hot", out var hot));
        Assert.False(tiles[1].Has(hot)); // the default tag is no tag
        Assert.Throws<KeyNotFoundException>(() => tiles.Tag("hot"));
    }

    [Fact]
    public void SixtyFifthTagIsAnError()
    {
        var names = new string[TileRegistry.MAX_TAGS];
        for (var i = 0; i < names.Length; i++)
            names[i] = $"\"t{i}\"";
        _ = Parse($$"""{ "name": "a", "tags": [{{string.Join(", ", names)}}] }""");
        var e = Assert.Throws<ContentException>(() => Parse($$"""{ "name": "a", "tags": [{{string.Join(", ", names)}}] }, { "name": "b", "tags": ["one_more"] }"""));
        Assert.Contains("tiles[1] 'b'", e.Message);
        Assert.Contains("64", e.Message);
    }

    [Fact]
    public void DoorAndWindowTagsAreForWallsOnly()
    {
        _ = Parse("""{ "name": "d", "shape": "wall", "spriteWest": "w", "tags": ["door"] }, { "name": "w", "shape": "wall", "spriteWest": "w", "transparent": true, "solid": true, "tags": ["window"] }""");
        Assert.Throws<ContentException>(() => Parse("""{ "name": "d", "tags": ["door"] }"""));
        Assert.Throws<ContentException>(() => Parse("""{ "name": "w", "shape": "stairs", "climb": "+x", "tags": ["window"] }"""));
        var e = Assert.Throws<ContentException>(() => Parse("""{ "name": "w", "shape": "wall", "spriteWest": "w", "solid": true, "tags": ["window"] }"""));
        Assert.Contains("transparent", e.Message);
        Assert.Throws<ContentException>(() => Parse("""{ "name": "o", "opening": { "left": 0, "right": 1, "bottom": 0, "top": 1 } }"""));
    }

    [Fact]
    public void CostDefaultsToOneAndMustBeAtLeastOne()
    {
        var tiles = Parse("""{ "name": "a" }, { "name": "mud", "cost": 2.5 }""");
        Assert.Equal(1f, tiles[1].Cost);
        Assert.Equal(2.5f, tiles[2].Cost);
        Assert.Throws<ContentException>(() => Parse("""{ "name": "a", "cost": 0.5 }"""));
        Assert.Throws<ContentException>(() => Parse("""{ "name": "a", "cost": "high" }"""));
    }

    [Fact]
    public void OldKindAndWaterPropertiesAreRejectedWithTheReplacement()
    {
        var e = Assert.Throws<ContentException>(() => Parse("""{ "name": "w", "kind": "wall", "spriteWest": "w" }"""));
        Assert.Equal("tiles.json: tiles[0] 'w': unknown property 'kind' (schema 1 uses \"shape\")", e.Message);
        e = Assert.Throws<ContentException>(() => Parse("""{ "name": "a" }, { "name": "water", "water": true }"""));
        Assert.Equal("tiles.json: tiles[1] 'water': unknown property 'water' (schema 1 uses \"walk\": false and \"tags\": [\"water\"])", e.Message);
    }

    [Fact]
    public void FloorThatIsNotWalkIsNotStandable()
    {
        var tiles = Parse("""{ "name": "grass" }, { "name": "water", "walk": false, "tags": ["water"] }""");
        var world = new WorldMap(new FlatGenerator(1));
        var anims = AnimationSet.Parse("""{ "schema": 1, "clips": [ { "name": "person_idle", "fps": 1, "frames": ["p"] }, { "name": "person_walk", "fps": 5, "frames": ["p"] } ] }""", "animations.json", EntitySimulation.TICK_RATE);
        var sim = new EntitySimulation(world, tiles, TestDefs.Registry, anims, new EntityStore(4), 1);
        world.GetOrCreate(new ChunkCoord(0, 0), out _);
        Assert.True(sim.Standable(3, 3, 0));
        world.SetTile(3, 3, 0, 2);
        Assert.False(sim.Standable(3, 3, 0));
    }

    [Fact]
    public void DoorTagMatchesTheOldDerivedDoorsInTheSampleTiles()
    {
        var tiles = TileRegistry.Parse(File.ReadAllText(Path.Combine(RepoRoot.SampleAssets, "defs", "tiles.json")), "tiles.json");
        var door = tiles.Tag("door");
        var doors = 0;
        for (ushort id = 1; id <= tiles.Count; id++)
        {
            if (!tiles.IsDefined(id))
                continue;
            var def = tiles[id];
            var oldRule = def.Shape == TileShape.Wall && !def.Solid && !def.Post;
            Assert.Equal(oldRule, def.Has(door));
            doors += oldRule ? 1 : 0;
        }

        Assert.Equal(1, doors);
        Assert.False(tiles[tiles.IdOf("water")].Walk);
        Assert.True(tiles[tiles.IdOf("wall_window")].Has(tiles.Tag("window")));
    }

    private sealed class FlatGenerator(ushort tile) : ITerrainGenerator
    {
        public void Generate(Chunk chunk)
        {
            for (var y = 0; y < Chunk.SIZE; y++)
            {
                for (var x = 0; x < Chunk.SIZE; x++)
                    chunk.Set(x, y, 0, tile);
            }
        }
    }
}
