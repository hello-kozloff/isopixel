using Isopixel.Sim;
using Isopixel.World;

namespace Sample.Character.Tests.Sim;

/// <summary>
/// The sample's wanderers (<see cref="WandererBehaviour"/>) on the engine simulation. Moved verbatim from the engine's
/// EntityTests when the wander rules left the engine (E0 phase 3); only the setup registers the behaviour (SampleSim.Create).
/// </summary>
public sealed class WandererTests
{
    private const string TILES = """
        { "schema": 1, "tiles": [
          { "name": "grass_a" }, { "name": "grass_b" }, { "name": "grass_c" }, { "name": "dirt" }, { "name": "stone" },
          { "name": "block_brick", "solid": true }, { "name": "block_stone", "solid": true }
        ] }
        """;

    private const string ANIMS = """
        { "schema": 1, "clips": [
          { "name": "person_idle", "fps": 1, "frames": ["a"] },
          { "name": "person_walk", "fps": 5, "frames": ["w0", "a", "w1", "a"] }
        ] }
        """;

    private sealed class Flat(ushort tile) : ITerrainGenerator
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

    private static (WorldMap World, EntitySimulation Sim, TileRegistry Tiles, AnimationSet Anims) Setup(int capacity = 64, uint seed = 1)
    {
        var tiles = TileRegistry.Parse(TILES, "tiles.json");
        var world = new WorldMap(new Flat(1));
        for (var y = -1; y <= 1; y++)
        {
            for (var x = -1; x <= 1; x++)
                world.GetOrCreate(new ChunkCoord(x, y), out _);
        }

        var anims = AnimationSet.Parse(ANIMS, "animations.json", EntitySimulation.TICK_RATE);
        return (world, SampleSim.Create(world, tiles, TestDefs.Registry, anims, new EntityStore(capacity), seed), tiles, anims);
    }

    [Fact]
    public void WanderersAreDeterministicForASeedAndDifferAcrossSeeds()
    {
        static float[] Run(uint seed)
        {
            var (_, sim, _, _) = Setup(seed: seed);
            for (var i = 0; i < 10; i++)
                sim.SpawnNear(TestDefs.Wanderer, 10 + i, 10, 0);
            for (var t = 0; t < 400; t++)
                sim.Tick();
            return [.. sim.Store.X.AsSpan(0, 10), .. sim.Store.Y.AsSpan(0, 10)];
        }

        Assert.Equal(Run(5), Run(5));
        Assert.NotEqual(Run(5), Run(6));
    }

    [Fact]
    public void WanderersStayInsideLoadedAreaAndOutOfWalls()
    {
        var (world, sim, tiles, _) = Setup(256);
        var wall = tiles.IdOf("block_brick");
        for (var i = 0; i < 40; i++)
            world.SetTile(10 + i % 8, 10 + i / 8, 0, wall);
        for (var i = 0; i < 100; i++)
            sim.SpawnNear(TestDefs.Wanderer, Chunk.SIZE / 2f + i % 10, Chunk.SIZE / 2f + i / 10, 0);

        for (var t = 0; t < 1000; t++)
        {
            sim.Tick();
            for (var e = 0; e < sim.Store.HighWater; e++)
                Assert.False(sim.IsBlocked(sim.Store.X[e], sim.Store.Y[e], 0), $"entity {e} inside a solid tile at tick {t}");
        }
    }

    [Fact]
    public void CreatingAndTickingTenThousandEntitiesDoesNotAllocatePerTick()
    {
        var (_, sim, _, _) = Setup(10_000);
        for (var i = 0; i < 10_000; i++)
            sim.SpawnNear(TestDefs.Wanderer, 10 + i % 90, 10 + i / 90, 0, 1);
        sim.Tick(); // warm up
        Assert.Equal(0, Allocations.Fewest(() =>
        {
            for (var t = 0; t < 20; t++)
                sim.Tick();
        }, 3));
    }
}
