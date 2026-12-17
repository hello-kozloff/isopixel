using Isopixel.Sim;
using Isopixel.World;

namespace Sample.Character;

/// <summary>The sample's simulation: the engine's <see cref="EntitySimulation"/> with the sample's behaviours bound.</summary>
public static class SampleSim
{
    /// <summary>
    /// Creates the simulation, binds <see cref="WandererBehaviour"/> to the name "wanderer" (before anything spawns, so its column is
    /// registered in time) and validates that every behaviour the definitions name is bound.
    /// </summary>
    public static EntitySimulation Create(WorldMap world, TileRegistry tiles, EntityDefRegistry defs, AnimationSet animations, EntityStore store, uint seed)
    {
        var sim = new EntitySimulation(world, tiles, defs, animations, store, seed);
        sim.BindBehaviour("wanderer", new WandererBehaviour(store));
        sim.Validate();
        return sim;
    }
}
