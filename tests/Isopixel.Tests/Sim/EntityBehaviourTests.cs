using Isopixel.Core.Content;
using Isopixel.Modules.Items;
using Isopixel.Sim;
using Isopixel.World;

namespace Isopixel.Tests.Sim;

/// <summary>The behaviour hook of <see cref="EntitySimulation"/> (<see cref="IEntityBehaviour"/>), bound by name from entity definitions.</summary>
public sealed class EntityBehaviourTests
{
    private const string TILES = """{ "schema": 1, "tiles": [ { "name": "grass_a" } ] }""";

    private const string ANIMS = """
        { "schema": 1, "clips": [
          { "name": "person_idle", "fps": 1, "frames": ["a"] },
          { "name": "person_walk", "fps": 5, "frames": ["w0", "a", "w1", "a"] }
        ] }
        """;

    private const string DEFS = """
        { "schema": 1, "entities": [
          { "id": 1, "name": "person", "body": "model", "speed": 1.5, "clips": { "idle": "person_idle", "walk": "person_walk" }, "behaviour": "recorder" },
          { "id": 2, "name": "wanderer", "body": "model", "speed": 1.5, "clips": { "idle": "person_idle", "walk": "person_walk" }, "behaviour": "recorder" },
          { "id": 3, "name": "item_stack", "body": "none", "mobile": false },
          { "id": 4, "name": "statue", "body": "model", "speed": 1, "clips": { "idle": "person_idle", "walk": "person_walk" } }
        ] }
        """;

    private sealed class Flat : ITerrainGenerator
    {
        public void Generate(Chunk chunk)
        {
            for (var y = 0; y < Chunk.SIZE; y++)
            {
                for (var x = 0; x < Chunk.SIZE; x++)
                    chunk.Set(x, y, 0, 1);
            }
        }
    }

    /// <summary>Records (phase, index, tick) of every call into a preallocated log; phase 0 is before, 1 after the move.</summary>
    private sealed class Recorder(int capacity) : IEntityBehaviour
    {
        public readonly (int Phase, int Index, long Tick)[] Calls = new (int, int, long)[capacity];
        public int Count;

        public void BeforeMove(EntitySimulation sim, int index) => Calls[Count++ % Calls.Length] = (0, index, sim.TickNumber);

        public void AfterMove(EntitySimulation sim, int index, bool moved) => Calls[Count++ % Calls.Length] = (1, index, sim.TickNumber);
    }

    private static EntitySimulation Setup(int capacity, string defs = DEFS)
    {
        var world = new WorldMap(new Flat());
        world.GetOrCreate(new ChunkCoord(0, 0), out _);
        return new EntitySimulation(world, TileRegistry.Parse(TILES, "tiles.json"), EntityDefRegistry.Parse(defs, "entities.json"), AnimationSet.Parse(ANIMS, "animations.json", EntitySimulation.TICK_RATE), new EntityStore(capacity), 7);
    }

    [Fact]
    public void BehavioursRunBeforeAndAfterTheMoveOfEveryLiveEntityOfTheirKindInIndexOrder()
    {
        var sim = Setup(16);
        var recorder = new Recorder(64);
        sim.BindBehaviour("recorder", recorder);
        sim.Validate();
        Assert.Equal(7u, sim.Seed);
        var stacks = ItemColumns.Register(sim.Store, TestDefs.ItemStack);
        var player = sim.SpawnNear(TestDefs.Person, 4.5f, 4.5f, 0);
        stacks.CreateItem(1, 1, 5.5f, 5.5f, 0);
        var gone = sim.SpawnNear(TestDefs.Wanderer, 6.5f, 6.5f, 0);
        var wanderer = sim.SpawnNear(TestDefs.Wanderer, 8.5f, 8.5f, 0);
        sim.Store.Destroy(gone);

        sim.Tick();
        sim.Tick();

        int p = player.Index, w = wanderer.Index;
        Assert.True(p < w);
        (int, int, long)[] expected = [(0, p, 0), (1, p, 0), (0, w, 0), (1, w, 0), (0, p, 1), (1, p, 1), (0, w, 1), (1, w, 1)];
        Assert.Equal(expected, recorder.Calls.AsSpan(0, recorder.Count).ToArray());
    }

    [Fact]
    public void DefinitionsWithoutABehaviourAreNotCalled()
    {
        var sim = Setup(4);
        var recorder = new Recorder(8);
        sim.BindBehaviour("recorder", recorder);
        sim.SpawnNear(4, 2.5f, 2.5f, 0);
        sim.Tick();
        Assert.Equal(0, recorder.Count);
    }

    [Fact]
    public void AnUnboundBehaviourFailsValidationNamingTheDefinitionAndFile()
    {
        var sim = Setup(4);
        var e = Assert.Throws<ContentException>(sim.Validate);
        Assert.Equal("entities.json: entities[0] 'person': behaviour 'recorder' is not bound (the game binds it with BindBehaviour)", e.Message);
    }

    [Fact]
    public void BindingAnUnusedNameTwiceOrOnAnImmobileDefinitionIsAnError()
    {
        var sim = Setup(4);
        Assert.Throws<ArgumentException>(() => sim.BindBehaviour("nobody", new Recorder(1)));
        sim.BindBehaviour("recorder", new Recorder(1));
        Assert.Throws<InvalidOperationException>(() => sim.BindBehaviour("recorder", new Recorder(1)));
        // Items never move, so their definitions cannot name a behaviour to bind.
        Assert.Throws<ContentException>(() => EntityDefRegistry.Parse("""{ "schema": 1, "entities": [ { "name": "item_stack", "body": "none", "mobile": false, "behaviour": "recorder" } ] }""", "entities.json"));
    }

    [Fact]
    public void ATickWithBehavioursDoesNotAllocate()
    {
        var sim = Setup(1024);
        var recorder = new Recorder(16);
        sim.BindBehaviour("recorder", recorder);
        for (var i = 0; i < 1000; i++)
            sim.SpawnNear(TestDefs.Wanderer, 1 + i % 30, 1 + i / 30, 0, 1);
        sim.Tick(); // warm up
        Assert.Equal(0, Allocations.Fewest(() =>
        {
            for (var t = 0; t < 20; t++)
                sim.Tick();
        }, 3));
    }
}
