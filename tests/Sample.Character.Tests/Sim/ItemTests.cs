using Isopixel.Core.Content;
using Isopixel.Render;
using Isopixel.Sim;
using Isopixel.World;
using Isopixel.Modules.Items;

namespace Sample.Character.Tests.Sim;

public sealed class ItemTests
{
    private const string TILES = """
        { "schema": 1, "tiles": [
          { "name": "grass_a" },
          { "name": "water", "walk": false, "tags": ["water"] }
        ] }
        """;

    private const string ITEMS = """
        { "schema": 1, "items": [
          { "id": 1, "name": "apple", "stack": 4 },
          { "name": "plank", "sprite": "item_plank", "stack": 10 },
          { "id": 9, "name": "key" }
        ] }
        """;

    private const string ANIMS = """
        { "schema": 1, "clips": [
          { "name": "person_idle", "fps": 1, "frames": ["a"] },
          { "name": "person_walk", "fps": 5, "frames": ["w0", "a", "w1", "a"] }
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

    private static (WorldMap World, EntitySimulation Sim, ItemRegistry Items, ItemColumns Columns) Setup()
    {
        var tiles = TileRegistry.Parse(TILES, "tiles.json");
        var world = new WorldMap(new Flat());
        for (var y = -1; y <= 1; y++)
        {
            for (var x = -1; x <= 1; x++)
                world.GetOrCreate(new ChunkCoord(x, y), out _);
        }

        var sim = new EntitySimulation(world, tiles, TestDefs.Registry, AnimationSet.Parse(ANIMS, "animations.json", EntitySimulation.TICK_RATE), new EntityStore(256), 1);
        return (world, sim, ItemRegistry.Parse(ITEMS, "items.json"), ItemColumns.Register(sim.Store, TestDefs.ItemStack));
    }

    [Fact]
    public void RegistryKeepsStableIdsAndRejectsBadFiles()
    {
        var items = ItemRegistry.Parse(ITEMS, "items.json");
        Assert.Equal(9, items.Count);
        Assert.Equal(2, items.IdOf("plank"));
        Assert.Equal(10, items[2].StackMax);
        Assert.Equal(1, items[9].StackMax);
        Assert.False(items.IsDefined(5));
        Assert.Throws<ContentException>(() => ItemRegistry.Parse("""{ "schema": 1, "items": [ { "name": "a" }, { "id": 1, "name": "b" } ] }""", "items.json"));
        Assert.Throws<ContentException>(() => ItemRegistry.Parse("""{ "schema": 1, "items": [ { "name": "a" }, { "name": "a" } ] }""", "items.json"));
        Assert.Throws<ContentException>(() => ItemRegistry.Parse("""{ "schema": 1, "items": [ { "name": "a", "stack": 0 } ] }""", "items.json"));
    }

    [Fact]
    public void ShippedItemFileParsesAndItsSpritesExist()
    {
        var items = ItemRegistry.Parse(File.ReadAllText(Path.Combine(RepoRoot.SampleAssets, "defs", "items.json")), "items.json");
        Assert.True(items.Count >= 3);
        for (ushort id = 1; id <= items.Count; id++)
        {
            if (items.IsDefined(id))
                Assert.True(File.Exists(Path.Combine(RepoRoot.SampleAssets, "test", items[id].Sprite + ".png")), items[id].Sprite);
        }
    }

    [Fact]
    public void InventoryFillsPartialStacksFirstAndReportsWhatDidNotFit()
    {
        var items = ItemRegistry.Parse(ITEMS, "items.json");
        var inventory = new Inventory(items, 2);
        Assert.Equal(0, inventory.Add(1, 3));
        Assert.Equal(0, inventory.Add(1, 3)); // 1 tops up slot 0, 2 go to slot 1
        Assert.Equal(4, inventory.AmountAt(0));
        Assert.Equal(2, inventory.AmountAt(1));
        Assert.Equal(6, inventory.CountOf(1));
        Assert.Equal(11, inventory.Add(2, 11)); // both slots hold apples, so no planks fit
        Assert.Equal(1, inventory.Remove(1, 1));
        Assert.Equal(1, inventory.AmountAt(1));
        Assert.Equal(1, inventory.Remove(1, 5));
        Assert.Equal(ItemRegistry.NONE, inventory.ItemAt(1));
    }

    [Fact]
    public void ItemsStandStillAndDoNotAnimate()
    {
        var (_, sim, items, columns) = Setup();
        var id = columns.CreateItem(items.IdOf("apple"), 2, 10.5f, 10.5f, 0);
        for (var i = 0; i < 40; i++)
            sim.Tick();
        Assert.Equal(10.5f, sim.Store.X[id.Index]);
        Assert.Equal(0, sim.Store.AnimTicks[id.Index]);
        Assert.Equal(TestDefs.ItemStack, sim.Store.Def[id.Index]);
    }

    [Fact]
    public void PickUpTakesTheNearestStackInReachOnTheSameLevel()
    {
        var (_, sim, items, columns) = Setup();
        var inventory = new Inventory(items, 4);
        var player = sim.SpawnNear(TestDefs.Person, 10.5f, 10.5f, 0);
        var far = columns.CreateItem(1, 1, 14.5f, 10.5f, 0);
        var near = columns.CreateItem(2, 3, 11f, 10.5f, 0);
        var upstairs = columns.CreateItem(1, 1, 10.5f, 10.5f, 1);

        var item = ItemActions.PickUp(sim, columns, player, inventory, 1.25f, out var taken);

        Assert.Equal(2, item);
        Assert.Equal(3, taken);
        Assert.False(sim.Store.IsAlive(near));
        Assert.True(sim.Store.IsAlive(far));
        Assert.True(sim.Store.IsAlive(upstairs));
        Assert.Equal(ItemRegistry.NONE, ItemActions.PickUp(sim, columns, player, inventory, 1.25f, out _));
    }

    [Fact]
    public void PickUpLeavesWhatDoesNotFitOnTheGround()
    {
        var (_, sim, items, columns) = Setup();
        var inventory = new Inventory(items, 1);
        inventory.Add(1, 3);
        var player = sim.SpawnNear(TestDefs.Person, 10.5f, 10.5f, 0);
        var stack = columns.CreateItem(1, 5, 10.5f, 10.5f, 0);

        Assert.Equal(1, ItemActions.PickUp(sim, columns, player, inventory, 1.25f, out var taken));
        Assert.Equal(1, taken);
        Assert.Equal(4, inventory.AmountAt(0));
        Assert.True(sim.Store.IsAlive(stack));
        Assert.Equal(4, columns.Amount[stack.Index]);
        Assert.Equal(ItemRegistry.NONE, ItemActions.PickUp(sim, columns, player, inventory, 1.25f, out taken));
        Assert.Equal(0, taken);
    }

    [Fact]
    public void DropPutsTheStackAtTheFeetAndCanBePickedUpAgain()
    {
        var (_, sim, items, columns) = Setup();
        var inventory = new Inventory(items, 2);
        var player = sim.SpawnNear(TestDefs.Person, 10.5f, 10.5f, 0);
        inventory.Add(2, 7);

        Assert.Equal(7, ItemActions.Drop(sim, columns, player, inventory, 0, int.MaxValue));
        Assert.Equal(ItemRegistry.NONE, inventory.ItemAt(0));
        Assert.Equal(0, ItemActions.Drop(sim, columns, player, inventory, 0, 1));

        Assert.Equal(2, ItemActions.PickUp(sim, columns, player, inventory, 0.5f, out var taken));
        Assert.Equal(7, taken);
        Assert.Equal(7, inventory.CountOf(2));
    }

    [Fact]
    public void WaterCannotBeWalkedInto()
    {
        var (world, sim, _, columns) = Setup();
        for (var x = 12; x < 20; x++)
        {
            for (var y = 0; y < 20; y++)
                world.SetTile(x, y, 0, 2);
        }

        var player = sim.SpawnNear(TestDefs.Person, 10.5f, 10.5f, 0);
        Assert.False(sim.Standable(12, 10, 0));
        Assert.True(sim.Standable(11, 10, 0));
        for (var i = 0; i < 100; i++)
        {
            sim.SetIntent(player, 1f, 0f);
            sim.Tick();
        }

        Assert.True(sim.Store.X[player.Index] < 12f);
        Assert.True(sim.Store.X[player.Index] > 11f);
    }

    [Fact]
    public void ScatterIsDeterministicAndOnlyUsesStandableGround()
    {
        var (world, sim, items, columns) = Setup();
        for (var x = 10; x < 14; x++)
        {
            for (var y = 10; y < 14; y++)
                world.SetTile(x, y, 0, 2);
        }

        var count = ItemScatter.Around(sim, columns, items, 12, 12, 10, 20, 5);
        Assert.True(count > 10);
        var again = Setup();
        for (var x = 10; x < 14; x++)
        {
            for (var y = 10; y < 14; y++)
                again.World.SetTile(x, y, 0, 2);
        }

        Assert.Equal(count, ItemScatter.Around(again.Sim, again.Columns, again.Items, 12, 12, 10, 20, 5));

        var store = sim.Store;
        var seen = 0;
        for (var i = 0; i < store.HighWater; i++)
        {
            if (!store.IsAliveAt(i) || store.Def[i] != TestDefs.ItemStack)
                continue;
            seen++;
            Assert.True(sim.Standable((int)MathF.Floor(store.X[i]), (int)MathF.Floor(store.Y[i]), store.Level[i]));
            Assert.True(items.IsDefined(columns.Item[i]));
            Assert.InRange(columns.Amount[i], 1, items[columns.Item[i]].StackMax);
        }

        Assert.Equal(count, seen);
    }

    [Fact]
    public void ItemSpritesAreOneInstancePerStackAndPeopleBuildersSkipThem()
    {
        var (_, sim, items, columns) = Setup();
        columns.CreateItem(1, 2, 10.5f, 10.5f, 0);
        columns.CreateItem(2, 2, 12.5f, 10.5f, 0);
        var regions = new SpriteRegion[items.Count + 1];
        regions[1] = new SpriteRegion(0, 0, 0, 1, 1, 10, 10);
        regions[2] = new SpriteRegion(0, 0, 0, 1, 1, 16, 8);
        var builder = new ItemSpriteBuilder(sim.Store, columns, regions);
        var output = new SpriteInstance[8];

        var count = builder.Build(output, -1e5f, -1e5f, 2e5f, 2e5f, 7, default, null, out var total);
        Assert.Equal(2, count);
        Assert.Equal(2, total);
        Assert.Equal(10, output[0].Width);

        var frames = new[] { new[] { regions[1] }, new[] { regions[1], regions[1], regions[1], regions[1] } };
        var people = new EntitySpriteBuilder(sim.Store, TestDefs.Registry, AnimationSet.Parse(ANIMS, "animations.json", EntitySimulation.TICK_RATE), frames);
        Assert.Equal(0, people.Build(output, 0f, -1e5f, -1e5f, 2e5f, 2e5f, 7, out _));
    }
}
