using Game.World;

namespace Game.Tests.World;

public sealed class WorldTests
{
    private const string TILES = """
        { "tiles": [
          { "name": "grass_a" }, { "name": "grass_b" }, { "name": "grass_c" }, { "name": "dirt" }, { "name": "stone" },
          { "name": "block_brick", "offsetY": -96, "layer": 4, "solid": true },
          { "name": "block_stone", "offsetY": -96, "layer": 4, "solid": true },
          { "name": "floor_wood" },
          { "name": "wall_brick", "kind": "wall", "spriteWest": "wall_brick_w", "solid": true },
          { "name": "wall_door", "kind": "wall", "spriteWest": "wall_door_w" },
          { "name": "stairs_px", "kind": "stairs", "climb": "+x" },
          { "name": "wall_brick_head", "kind": "wall", "spriteWest": "wall_brick_w_head", "solid": true },
          { "name": "wall_post", "kind": "wall", "spriteWest": "wall_post" }
        ] }
        """;

    private static TileRegistry Tiles() => TileRegistry.Parse(TILES);

    private static WorldMap NewWorld(uint seed = 1) => new(new TerrainGenerator(seed, Tiles()));

    [Theory]
    [InlineData(0, 0, 0, 0, 0, 0)]
    [InlineData(31, 31, 0, 0, 31, 31)]
    [InlineData(32, 32, 1, 1, 0, 0)]
    [InlineData(-1, -1, -1, -1, 31, 31)]
    [InlineData(-32, -33, -1, -2, 0, 31)]
    public void ChunkAndLocalCoordinatesFloorTowardNegativeInfinity(int x, int y, int cx, int cy, int lx, int ly)
    {
        Assert.Equal(new ChunkCoord(cx, cy), ChunkCoord.OfTile(x, y));
        Assert.Equal(lx, x & Chunk.MASK);
        Assert.Equal(ly, y & Chunk.MASK);
    }

    [Fact]
    public void SetTileRoundTripsAcrossChunkBorders()
    {
        var world = NewWorld();
        foreach (var (x, y) in new[] { (0, 0), (31, 31), (32, 0), (-1, -1), (-33, 70) })
        {
            Assert.True(world.SetTile(x, y, 3, 2));
            Assert.Equal(2, world.GetTile(x, y, 3));
        }
    }

    [Fact]
    public void RedundantAndOutOfRangeEditsChangeNothing()
    {
        var world = NewWorld();
        var chunk = world.GetOrCreate(new ChunkCoord(0, 0), out _);
        var version = chunk.Version;
        Assert.False(world.SetTile(5, 5, 4, TileRegistry.EMPTY));
        Assert.False(world.SetTile(5, 5, Chunk.LEVELS, 1));
        Assert.False(world.SetTile(5, 5, -1, 1));
        Assert.Equal(version, chunk.Version);
        Assert.Equal(TileRegistry.EMPTY, world.GetTile(5, 5, Chunk.LEVELS));
    }

    [Fact]
    public void EditBumpsVersionAndMarksChunkModified()
    {
        var world = NewWorld();
        var chunk = world.GetOrCreate(new ChunkCoord(0, 0), out var generated);
        Assert.True(generated);
        Assert.False(chunk.Modified);
        var version = chunk.Version;
        Assert.True(world.SetTile(1, 1, 1, 3));
        Assert.True(chunk.Modified);
        Assert.NotEqual(version, chunk.Version);
        Assert.Equal(1, chunk.HighestLevel);
    }

    [Fact]
    public void GetTileDoesNotGenerate()
    {
        var world = NewWorld();
        Assert.Equal(TileRegistry.EMPTY, world.GetTile(1000, 1000, 0));
        Assert.Equal(0, world.ChunkCount);
    }

    [Fact]
    public void GenerationIsDeterministicAndIndependentOfLoadOrder()
    {
        var a = NewWorld(7);
        var b = NewWorld(7);
        a.GetOrCreate(new ChunkCoord(2, -3), out _);
        b.GetOrCreate(new ChunkCoord(-9, 4), out _);
        var chunkA = a.GetOrCreate(new ChunkCoord(0, 0), out _);
        var chunkB = b.GetOrCreate(new ChunkCoord(0, 0), out _);
        Assert.Equal(chunkA.Tiles, chunkB.Tiles);
        Assert.NotEqual(NewWorld(8).GetOrCreate(new ChunkCoord(0, 0), out _).Tiles, chunkA.Tiles);
    }

    [Fact]
    public void GeneratedGroundIsFullAtLevelZeroAndEmptyAbove()
    {
        var chunk = NewWorld().GetOrCreate(new ChunkCoord(-1, 5), out _);
        for (var y = 0; y < Chunk.SIZE; y++)
        {
            for (var x = 0; x < Chunk.SIZE; x++)
            {
                Assert.NotEqual(TileRegistry.EMPTY, chunk.Get(x, y, 0));
                Assert.Equal(TileRegistry.EMPTY, chunk.Get(x, y, 1));
            }
        }
    }

    [Fact]
    public void UnloadKeepsRectangleAndModifiedChunks()
    {
        var world = NewWorld();
        for (var y = -2; y <= 2; y++)
        {
            for (var x = -2; x <= 2; x++)
                world.GetOrCreate(new ChunkCoord(x, y), out _);
        }

        world.SetTile(-2 * Chunk.SIZE, 0, 1, 5); // edit in chunk (-2, 0), outside the kept rectangle
        var removed = new List<ChunkCoord>();
        var count = world.UnloadOutside(new ChunkRect(-1, -1, 1, 1), removed);

        Assert.Equal(25 - 9 - 1, count);
        Assert.Equal(count, removed.Count);
        Assert.True(world.TryGetChunk(new ChunkCoord(-2, 0), out _));
        Assert.False(world.TryGetChunk(new ChunkCoord(2, 2), out _));
        Assert.Equal(10, world.ChunkCount);
    }

    [Fact]
    public void RegistryAssignsIdsInFileOrderAndRejectsBadFiles()
    {
        var tiles = Tiles();
        Assert.Equal(13, tiles.Count);
        Assert.Equal(1, tiles.IdOf("grass_a"));
        Assert.Equal(-96, tiles[tiles.IdOf("block_brick")].OffsetY);
        Assert.Equal("grass_a", tiles[1].Sprite);
        Assert.Throws<KeyNotFoundException>(() => tiles.IdOf("lava"));
        Assert.Throws<FormatException>(() => TileRegistry.Parse("""{ "tiles": [ { "name": "a" }, { "name": "a" } ] }"""));
        Assert.Throws<FormatException>(() => TileRegistry.Parse("""{ "tiles": [ { "name": "a", "layer": 16 } ] }"""));
        Assert.Throws<FormatException>(() => TileRegistry.Parse("""{ "tiles": [ { "sprite": "a" } ] }"""));
    }

    [Fact]
    public void ShippedTileFileParses()
    {
        var json = File.ReadAllText(Path.Combine(RepoRoot.Path, "assets", "defs", "tiles.json"));
        var tiles = TileRegistry.Parse(json);
        _ = new TerrainGenerator(1, tiles); // resolves every name the generator needs
        Assert.True(tiles.Count >= 11);
    }
}
