using Isopixel.Core;
using Isopixel.Sim;

namespace Isopixel.Tests;

/// <summary>
/// Entity definitions of the tests, with the numbers of the sample's entities.json (person, wanderer, item stack). The tests read
/// speeds from here instead of engine constants. <see cref="JSON"/> has no jog clip (the tests' small animation sets have none);
/// <see cref="Shipped"/> is the sample's file, for tests that use the sample's animations.
/// </summary>
internal static class TestDefs
{
    public const ushort Person = 1;
    public const ushort Wanderer = 2;
    public const ushort ItemStack = 3;

    public const string JSON = """
        { "schema": 1, "entities": [
          { "id": 1, "name": "person", "body": "model", "speed": 1.5, "runSpeed": 3.5, "clips": { "idle": "person_idle", "walk": "person_walk" } },
          { "id": 2, "name": "wanderer", "body": "model", "speed": 1.5, "runSpeed": 3.5, "clips": { "idle": "person_idle", "walk": "person_walk" }, "behaviour": "wanderer" },
          { "id": 3, "name": "item_stack", "body": "none", "mobile": false }
        ] }
        """;

    public static readonly EntityDefRegistry Registry = EntityDefRegistry.Parse(JSON, "entities.json");

    public static readonly EntityDefRegistry Shipped =
        EntityDefRegistry.Parse(File.ReadAllText(Path.Combine(RepoRoot.SampleAssets, "defs", "entities.json")), "entities.json");

    /// <summary>Walk speed of a person (tiles per second).</summary>
    public static float WalkSpeed => Registry[Person].Speed;

    /// <summary>Run speed of a person.</summary>
    public static float RunSpeed => Registry[Person].RunSpeed;

    /// <summary>Wanted speed from which the sample's person plays the jog clip.</summary>
    public static float JogFrom => Shipped[Person].JogFrom;

    /// <summary>Creates an entity straight in the store (no spawn search) with a walk speed.</summary>
    public static EntityId Create(EntityStore store, ushort def, float x, float y, int level, float speed)
    {
        var id = store.Create(def, x, y, level);
        store.Speed[id.Index] = speed;
        return id;
    }
}
