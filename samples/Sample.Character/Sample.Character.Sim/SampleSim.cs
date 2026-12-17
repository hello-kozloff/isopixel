using Isopixel.Sim;
using Isopixel.World;

namespace Sample.Character;

/// <summary>The sample's simulation: the engine's <see cref="EntitySimulation"/> with the sample's behaviours registered.</summary>
public static class SampleSim
{
    /// <summary>Creates the simulation and registers <see cref="WandererBehaviour"/> for the "wanderer" definition, before anything spawns.</summary>
    public static EntitySimulation Create(WorldMap world, TileRegistry tiles, EntityDefRegistry defs, AnimationSet animations, EntityStore store, uint seed)
    {
        var sim = new EntitySimulation(world, tiles, defs, animations, store, seed);
        sim.SetBehaviour(defs.IdOf("wanderer"), new WandererBehaviour(store));
        return sim;
    }
}
