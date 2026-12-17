using Isopixel.Render;
using Isopixel.World;

namespace Isopixel.Tests.Render;

public sealed class ChunkMeshCacheTests
{
    private const string TILES = """{ "schema": 1, "tiles": [ { "name": "floor" }, { "name": "block", "offsetY": -96, "layer": 4 } ] }""";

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

    private static (WorldMap World, ChunkMeshCache Cache) Setup()
    {
        var tiles = TileRegistry.Parse(TILES, "tiles.json");
        SpriteRegion[] regions = [default, new(0, 0, 0, 0.1f, 0.1f, 64, 32), new(1, 0, 0, 0.1f, 0.2f, 64, 128)];
        return (new WorldMap(new FlatGenerator(1)), new ChunkMeshCache(tiles, regions, regions));
    }

    private static int Collect(WorldMap world, ChunkMeshCache cache, Span<SpriteInstance> output, out int total) =>
        cache.Collect(world, output, -100000f, -100000f, 200000f, 200000f, 7, out total);

    [Fact]
    public void BuildsOneInstancePerTileAndReusesMeshWhenUnchanged()
    {
        var (world, cache) = Setup();
        world.GetOrCreate(new ChunkCoord(0, 0), out _);
        var output = new SpriteInstance[4096];

        var count = Collect(world, cache, output, out var total);
        Assert.Equal(Chunk.AREA, count);
        Assert.Equal(count, total);
        Assert.Equal(1, cache.Rebuilds);

        cache.ResetFrameStats();
        Collect(world, cache, output, out _);
        Assert.Equal(0, cache.Rebuilds);
    }

    [Fact]
    public void EditRebuildsOnlyItsChunk()
    {
        var (world, cache) = Setup();
        world.GetOrCreate(new ChunkCoord(0, 0), out _);
        world.GetOrCreate(new ChunkCoord(1, 0), out _);
        var output = new SpriteInstance[4096];
        Collect(world, cache, output, out _);
        cache.ResetFrameStats();

        world.SetTile(40, 3, 0, 2);
        var count = Collect(world, cache, output, out _);

        Assert.Equal(1, cache.Rebuilds);
        Assert.Equal(2 * Chunk.AREA, count);
        var block = output.AsSpan(0, count).ToArray().Single(i => i.Layer == 1f);
        Assert.Equal(128f, block.Height);
        Assert.Equal(4f, block.Depth - (40 + 3) * 16f);
    }

    [Fact]
    public void FullOutputCountsDroppedInstancesInTotal()
    {
        var (world, cache) = Setup();
        world.GetOrCreate(new ChunkCoord(0, 0), out _);
        var output = new SpriteInstance[100];
        var count = Collect(world, cache, output, out var total);
        Assert.Equal(100, count);
        Assert.Equal(Chunk.AREA, total);
    }

    [Fact]
    public void ChunksOutsideViewportAreSkippedAndNotBuilt()
    {
        var (world, cache) = Setup();
        world.GetOrCreate(new ChunkCoord(0, 0), out _);
        world.GetOrCreate(new ChunkCoord(30, 30), out _);
        var output = new SpriteInstance[4096];
        // Viewport around the origin chunk only: chunk (30,30) lies about 30000 art pixels further down.
        var count = cache.Collect(world, output, -2048f, -200f, 4096f, 1500f, 7, out _);
        Assert.Equal(Chunk.AREA, count);
        Assert.Equal(1, cache.MeshCount);
    }

    [Fact]
    public void RetainDropsMeshesOfUnloadedChunks()
    {
        var (world, cache) = Setup();
        world.GetOrCreate(new ChunkCoord(0, 0), out _);
        world.GetOrCreate(new ChunkCoord(1, 0), out _);
        Collect(world, cache, new SpriteInstance[4096], out _);
        Assert.Equal(2, cache.MeshCount);

        world.UnloadOutside(new ChunkRect(0, 0, 0, 0), []);
        cache.Retain(world);
        Assert.Equal(1, cache.MeshCount);
    }

    [Fact]
    public void RejectsRegionTableOfWrongLength()
    {
        Assert.Throws<ArgumentException>(() => new ChunkMeshCache(TileRegistry.Parse(TILES, "tiles.json"), [default], [default]));
    }
}
