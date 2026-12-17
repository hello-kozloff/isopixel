using Isopixel.Sim;
using Isopixel.World;

namespace Sample.Character.Tests.World;

/// <summary>The demo town on the shipped tile and animation definitions, seed 1, with the chunks around it loaded.</summary>
internal static class Town
{
    public static (WorldMap World, EntitySimulation Sim, TileRegistry Tiles) Build()
    {
        var tiles = TileRegistry.Parse(File.ReadAllText(Path.Combine(RepoRoot.SampleAssets, "defs", "tiles.json")), "tiles.json");
        var generator = new TerrainGenerator(1, tiles);
        var world = new WorldMap(generator);
        for (var cy = -2; cy <= 3; cy++)
        {
            for (var cx = -2; cx <= 3; cx++)
                world.GetOrCreate(new ChunkCoord(cx, cy), out _);
        }

        DemoTown.Build(world, generator);
        var animations = AnimationSet.Parse(File.ReadAllText(Path.Combine(RepoRoot.SampleAssets, "defs", "animations.json")), "animations.json", EntitySimulation.TICK_RATE);
        var sim = new EntitySimulation(world, tiles, TestDefs.Shipped, animations, new EntityStore(64), 1);
        return (world, sim, tiles);
    }
}
