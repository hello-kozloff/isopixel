using Isopixel.World;

namespace Sample.Character.Tests.World;

public sealed class FlatGroundTests
{
    [Fact]
    public void FillsLevelZeroWithGrassAndNothingAbove()
    {
        var tiles = TileRegistry.Parse(File.ReadAllText(Path.Combine(RepoRoot.SampleAssets, "defs", "tiles.json")), "tiles.json");
        var world = new WorldMap(new FlatGround(tiles));
        var chunk = world.GetOrCreate(new ChunkCoord(-1, 2), out _);
        var grass = tiles.IdOf(FlatGround.DEFAULT_TILE);
        for (var i = 0; i < Chunk.VOLUME; i++)
            Assert.Equal(i < Chunk.AREA ? grass : TileRegistry.EMPTY, chunk.Tiles[i]);
        Assert.False(chunk.Modified);
        Assert.Equal(0, chunk.HighestLevel);
    }
}
