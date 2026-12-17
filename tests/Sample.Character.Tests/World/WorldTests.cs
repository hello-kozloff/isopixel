using Isopixel.Core.Content;
using Isopixel.World;

namespace Sample.Character.Tests.World;

public sealed class WorldTests
{
    private const string TILES = """
        { "schema": 1, "tiles": [
          { "name": "grass_a" }, { "name": "grass_b" }, { "name": "grass_c" }, { "name": "dirt" }, { "name": "stone" },
          { "name": "block_brick", "offsetY": -96, "layer": 4, "solid": true },
          { "name": "block_stone", "offsetY": -96, "layer": 4, "solid": true },
          { "name": "floor_wood" },
          { "name": "wall_brick", "shape": "wall", "spriteWest": "wall_brick_w", "solid": true },
          { "name": "wall_door", "shape": "wall", "tags": ["door"], "spriteWest": "wall_door_w" },
          { "name": "stairs_px", "shape": "stairs", "climb": "+x" },
          { "name": "wall_brick_head", "shape": "wall", "spriteWest": "wall_brick_w_head", "solid": true },
          { "name": "wall_post", "shape": "wall", "spriteWest": "wall_post" },
          { "id": 17, "name": "sand" },
          { "name": "water", "walk": false, "tags": ["water"] },
          { "name": "wall_window", "shape": "wall", "tags": ["window"], "spriteWest": "wall_window_w", "solid": true, "transparent": true },
          { "name": "stairs_px_0", "shape": "stairs", "climb": "+x", "step": 0, "steps": 3 },
          { "name": "stairs_px_1", "shape": "stairs", "climb": "+x", "step": 1, "steps": 3 },
          { "name": "stairs_px_2", "shape": "stairs", "climb": "+x", "step": 2, "steps": 3 },
          { "name": "stairs_nx_0", "shape": "stairs", "climb": "-x", "step": 0, "steps": 3 },
          { "name": "stairs_nx_1", "shape": "stairs", "climb": "-x", "step": 1, "steps": 3 },
          { "name": "stairs_nx_2", "shape": "stairs", "climb": "-x", "step": 2, "steps": 3 }
        ] }
        """;

    private static TileRegistry Tiles() => TileRegistry.Parse(TILES, "tiles.json");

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
    public void APooledChunkComesBackExactlyLikeAFreshOne()
    {
        var (world, _, _) = Town.Build();
        var fresh = Town.Build().World;
        var keep = new ChunkRect(5, 5, 5, 5);
        var removed = new List<ChunkCoord>();
        var unloaded = world.UnloadOutside(keep, removed);
        Assert.True(unloaded > 0);
        Assert.Equal(unloaded, world.PooledCount);
        // Chunks with houses, lights and walls come back from the pool for other coordinates, and for their own.
        foreach (var coord in removed)
        {
            var chunk = world.GetOrCreate(coord, out var generated);
            Assert.True(generated);
            Assert.True(fresh.TryGetChunk(coord, out var expected));
            Assert.Equal(expected.Tiles, chunk.Tiles);
            Assert.Equal(expected.WallNorth, chunk.WallNorth);
            Assert.Equal(expected.WallWest, chunk.WallWest);
            Assert.Equal(expected.Lights!.Count, chunk.Lights!.Count);
            Assert.Equal(expected.HighestLevel, chunk.HighestLevel);
            Assert.False(chunk.Modified);
        }

        Assert.Equal(0, world.PooledCount);
    }

    [Fact]
    public void RegistryAssignsIdsInFileOrderAndRejectsBadFiles()
    {
        var tiles = Tiles();
        Assert.Equal(25, tiles.Count);
        Assert.Equal(17, tiles.IdOf("sand"));
        Assert.Equal(2, tiles[tiles.IdOf("stairs_px_2")].StairStep);
        Assert.Equal(3, tiles[tiles.IdOf("stairs_px_2")].StairSteps);
        Assert.Throws<ContentException>(() => TileRegistry.Parse("""{ "schema": 1, "tiles": [ { "name": "s", "shape": "stairs", "climb": "+x", "step": 3, "steps": 3 } ] }""", "tiles.json"));
        Assert.Equal(18, tiles.IdOf("water"));
        Assert.False(tiles[18].Walk);
        Assert.True(tiles[18].Has(tiles.Tag("water")));
        Assert.False(tiles.IsDefined(14)); // explicit ids leave gaps
        Assert.Throws<ArgumentOutOfRangeException>(() => tiles[14]);
        Assert.Throws<ContentException>(() => TileRegistry.Parse("""{ "schema": 1, "tiles": [ { "id": 3, "name": "a" }, { "id": 3, "name": "b" } ] }""", "tiles.json"));
        Assert.Equal(1, tiles.IdOf("grass_a"));
        Assert.Equal(-96, tiles[tiles.IdOf("block_brick")].OffsetY);
        Assert.Equal("grass_a", tiles[1].Sprite);
        Assert.Throws<KeyNotFoundException>(() => tiles.IdOf("lava"));
        Assert.Throws<ContentException>(() => TileRegistry.Parse("""{ "schema": 1, "tiles": [ { "name": "a" }, { "name": "a" } ] }""", "tiles.json"));
        Assert.Throws<ContentException>(() => TileRegistry.Parse("""{ "schema": 1, "tiles": [ { "name": "a", "layer": 16 } ] }""", "tiles.json"));
        Assert.Throws<ContentException>(() => TileRegistry.Parse("""{ "schema": 1, "tiles": [ { "sprite": "a" } ] }""", "tiles.json"));
    }

    [Fact]
    public void LakesHaveSandShoresAndNeverFloodTheSpawnOrHouses()
    {
        var tiles = Tiles();
        var water = tiles.IdOf("water");
        var sand = tiles.IdOf("sand");
        var world = NewWorld(7);
        var waterCells = 0;
        var sandCells = 0;
        var floodedHouseCells = 0;
        for (var cy = -3; cy <= 3; cy++)
        {
            for (var cx = -3; cx <= 3; cx++)
                world.GetOrCreate(new ChunkCoord(cx, cy), out _);
        }

        for (var y = -3 * Chunk.SIZE; y < 4 * Chunk.SIZE; y++)
        {
            for (var x = -3 * Chunk.SIZE; x < 4 * Chunk.SIZE; x++)
            {
                var ground = world.GetTile(x, y, 0);
                waterCells += ground == water ? 1 : 0;
                sandCells += ground == sand ? 1 : 0;
                if (ground == water && (world.GetWall(x, y, 0, WallEdge.North) != 0 || world.GetWall(x, y, 0, WallEdge.West) != 0 || world.GetTile(x, y, 1) != 0))
                    floodedHouseCells++;
                if (x is >= -16 and < 48 && y is >= -16 and < 48)
                    Assert.NotEqual(water, ground);
            }
        }

        Assert.True(waterCells > 200, $"water {waterCells}");
        Assert.True(sandCells > 100, $"sand {sandCells}");
        Assert.Equal(0, floodedHouseCells);
    }

    [Fact]
    public void ShippedTileFileParses()
    {
        var json = File.ReadAllText(Path.Combine(RepoRoot.SampleAssets, "defs", "tiles.json"));
        var tiles = TileRegistry.Parse(json, "tiles.json");
        _ = new TerrainGenerator(1, tiles); // resolves every name the generator needs
        Assert.True(tiles.Count >= 11);
    }
}
