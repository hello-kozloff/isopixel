using Isopixel.Core.Content;
using Isopixel.Modules.Items;
using Isopixel.Sim;
using Isopixel.World;

namespace Isopixel.Tests.Sim;

/// <summary>Entity definitions replace the closed entity kind enum (E1 phase 3, ADR 0010).</summary>
public sealed class EntityDefTests
{
    private const string TILES = """{ "schema": 1, "tiles": [ { "name": "grass" } ] }""";

    private const string ANIMS = """
        { "schema": 1, "clips": [
          { "name": "person_idle", "fps": 1, "frames": ["p"] },
          { "name": "person_walk", "fps": 5, "frames": ["p"] },
          { "name": "person_jog", "fps": 7, "frames": ["p"] }
        ] }
        """;

    private static EntityDefRegistry Parse(string entities) => EntityDefRegistry.Parse($$"""{ "schema": 1, "entities": [ {{entities}} ] }""", "entities.json");

    private static EntitySimulation Sim(EntityDefRegistry defs, int capacity = 8)
    {
        var world = new WorldMap(new Flat());
        world.GetOrCreate(new ChunkCoord(0, 0), out _);
        return new EntitySimulation(world, TileRegistry.Parse(TILES, "tiles.json"), defs, AnimationSet.Parse(ANIMS, "animations.json", EntitySimulation.TICK_RATE), new EntityStore(capacity), 3);
    }

    [Fact]
    public void ShippedSpeedsAreExactlyTheOldFloatLiterals()
    {
        // The JSON decimal rounds to the nearest float, as the C# literal did: the tour depends on these bits.
        var person = TestDefs.Shipped[TestDefs.Shipped.IdOf("person")];
        Assert.Equal(BitConverter.SingleToInt32Bits(1.5f), BitConverter.SingleToInt32Bits(person.Speed));
        Assert.Equal(BitConverter.SingleToInt32Bits(3.5f), BitConverter.SingleToInt32Bits(person.RunSpeed));
        Assert.Equal(BitConverter.SingleToInt32Bits(2.6f), BitConverter.SingleToInt32Bits(person.JogFrom));
        var wanderer = TestDefs.Shipped[TestDefs.Shipped.IdOf("wanderer")];
        Assert.Equal(person with { Id = wanderer.Id, Name = wanderer.Name, Behaviour = wanderer.Behaviour }, wanderer);
        Assert.Equal("wanderer", wanderer.Behaviour);
        var stack = TestDefs.Shipped[TestDefs.Shipped.IdOf("item_stack")];
        Assert.False(stack.Mobile);
        Assert.Equal(EntityBody.None, stack.Body);
    }

    [Fact]
    public void DefaultsRunSpeedToSpeedAndJogToWalk()
    {
        var defs = Parse("""{ "name": "slug", "body": "sprite", "speed": 0.5, "clips": { "idle": "i", "walk": "w" } }""");
        var slug = defs[1];
        Assert.True(slug.Mobile);
        Assert.Equal(0.5f, slug.RunSpeed);
        Assert.Equal("w", slug.Jog);
        Assert.Equal(float.PositiveInfinity, slug.JogFrom);
        Assert.Null(slug.Behaviour);
        Assert.Equal(1, defs.IdOf("slug"));
        Assert.Equal("entities[0] 'slug'", defs.EntryOf(1));
    }

    [Fact]
    public void RejectsIncompleteAndContradictoryDefinitions()
    {
        Assert.Throws<ContentException>(() => Parse("""{ "name": "a", "speed": 1, "clips": { "idle": "i", "walk": "w" } }""")); // no body
        Assert.Throws<ContentException>(() => Parse("""{ "name": "a", "body": "ghost", "speed": 1, "clips": { "idle": "i", "walk": "w" } }"""));
        Assert.Throws<ContentException>(() => Parse("""{ "name": "a", "body": "model", "clips": { "idle": "i", "walk": "w" } }""")); // no speed
        Assert.Throws<ContentException>(() => Parse("""{ "name": "a", "body": "model", "speed": 0, "clips": { "idle": "i", "walk": "w" } }"""));
        Assert.Throws<ContentException>(() => Parse("""{ "name": "a", "body": "model", "speed": 1, "clips": { "idle": "i" } }"""));
        Assert.Throws<ContentException>(() => Parse("""{ "name": "a", "body": "model", "speed": 1, "clips": { "idle": "i", "walk": "w", "jog": "j" } }""")); // jog without jogFrom
        Assert.Throws<ContentException>(() => Parse("""{ "name": "a", "body": "model", "speed": 1, "clips": { "idle": "i", "walk": "w", "run": "r" } }"""));
        var e = Assert.Throws<ContentException>(() => Parse("""{ "name": "a", "body": "none", "mobile": false }, { "name": "rock", "body": "none", "mobile": false, "speed": 1 }"""));
        Assert.Equal("entities.json: entities[1] 'rock': an immobile definition takes no 'speed'", e.Message);
        Assert.Throws<ContentException>(() => Parse("""{ "id": 2, "name": "a", "body": "none", "mobile": false }, { "id": 2, "name": "b", "body": "none", "mobile": false }"""));
        Assert.Throws<ContentException>(() => Parse("""{ "name": "a", "body": "none", "mobile": false }, { "name": "a", "body": "none", "mobile": false }"""));
    }

    [Fact]
    public void UnknownClipFailsWhenTheSimulationIsBuiltNamingTheDefinition()
    {
        var defs = Parse("""{ "name": "rock", "body": "none", "mobile": false }, { "name": "crab", "body": "sprite", "speed": 1, "clips": { "idle": "person_idle", "walk": "crab_walk" } }""");
        var e = Assert.Throws<ContentException>(() => Sim(defs));
        Assert.Equal("entities.json: entities[1] 'crab': no clip named 'crab_walk' in the animation set", e.Message);
    }

    [Fact]
    public void SpawnTakesTheWalkSpeedOfTheDefinitionAndRunsAtItsRunSpeed()
    {
        var defs = Parse("""{ "name": "slow", "body": "sprite", "speed": 0.75, "runSpeed": 1.25, "clips": { "idle": "person_idle", "walk": "person_walk" } }""");
        var sim = Sim(defs);
        var id = sim.SpawnNear(1, 10.5f, 10.5f, 0);
        Assert.Equal(0.75f, sim.Store.Speed[id.Index]);
        Assert.Equal(1, sim.Store.Def[id.Index]);
        sim.SetRunning(id, true);
        sim.SetIntent(id, 1f, 0f);
        for (var i = 0; i < EntitySimulation.TICK_RATE; i++)
            sim.Tick();
        Assert.Equal(10.5f + 1.25f, sim.Store.X[id.Index], 1e-3f);
    }

    [Fact]
    public void GaitFollowsTheDefinitionsJogThreshold()
    {
        var defs = Parse("""{ "name": "p", "body": "model", "speed": 1.5, "runSpeed": 3.5, "jogFrom": 2.6, "clips": { "idle": "person_idle", "walk": "person_walk", "jog": "person_jog" } }""");
        var sim = Sim(defs);
        var anims = AnimationSet.Parse(ANIMS, "animations.json", EntitySimulation.TICK_RATE);
        var id = sim.SpawnNear(1, 10.5f, 10.5f, 0);
        sim.Tick();
        Assert.Equal(anims.IndexOf("person_idle"), sim.Store.Clip[id.Index]);
        sim.SetIntent(id, 1f, 0f);
        sim.Tick();
        Assert.Equal(anims.IndexOf("person_walk"), sim.Store.Clip[id.Index]);
        sim.SetRunning(id, true);
        sim.Tick();
        Assert.Equal(anims.IndexOf("person_jog"), sim.Store.Clip[id.Index]);
    }

    [Fact]
    public void ImmobileDefinitionsNeverMoveButKeepTheirPreviousPosition()
    {
        var sim = Sim(TestDefs.Registry);
        var stack = ItemColumns.Register(sim.Store, TestDefs.ItemStack).CreateItem(1, 2, 6.5f, 6.5f, 0);
        sim.Store.MoveX[stack.Index] = 1f; // ignored: immobile
        sim.Store.Lift[stack.Index] = 0.5f;
        sim.Tick();
        Assert.Equal(6.5f, sim.Store.X[stack.Index]);
        Assert.Equal(0.5f, sim.Store.PrevHeight[stack.Index]); // written before the skip, as for items before E1
        Assert.Throws<ArgumentOutOfRangeException>(() => sim.SetBehaviour(TestDefs.ItemStack, null));
    }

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
}
