using Isopixel.Sim;
using Isopixel.World;

namespace Sample.Character;

/// <summary>The sample's simulation: the engine's <see cref="EntitySimulation"/> with the sample's behaviours registered.</summary>
public static class SampleSim
{
    /// <summary>Creates the simulation and registers <see cref="WandererBehaviour"/> for wanderers, before anything spawns.</summary>
    public static EntitySimulation Create(WorldMap world, TileRegistry tiles, AnimationSet animations, EntityStore store, uint seed)
    {
        var sim = new EntitySimulation(world, tiles, animations, store, seed);
        sim.SetBehaviour(EntityKind.Wanderer, new WandererBehaviour());
        return sim;
    }
}
