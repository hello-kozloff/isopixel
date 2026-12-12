using Isopixel.Core;
using Isopixel.Render;
using Isopixel.Sim;
using Isopixel.World;

namespace Isopixel.Tests.Sim;

public sealed class EntityTests
{
    private const string TILES = """
        { "tiles": [
          { "name": "grass_a" }, { "name": "grass_b" }, { "name": "grass_c" }, { "name": "dirt" }, { "name": "stone" },
          { "name": "block_brick", "solid": true }, { "name": "block_stone", "solid": true }
        ] }
        """;

    private const string ANIMS = """
        { "clips": [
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
        var tiles = TileRegistry.Parse(TILES);
        var world = new WorldMap(new Flat(1));
        for (var y = -1; y <= 1; y++)
        {
            for (var x = -1; x <= 1; x++)
                world.GetOrCreate(new ChunkCoord(x, y), out _);
        }

        var anims = AnimationSet.Parse(ANIMS, EntitySimulation.TICK_RATE);
        return (world, new EntitySimulation(world, tiles, anims, new EntityStore(capacity), seed), tiles, anims);
    }

    [Fact]
    public void StaleIdsDoNotReachReusedSlots()
    {
        var store = new EntityStore(4);
        var a = store.Create(EntityKind.Wanderer, 1, 1, 0, 1);
        Assert.True(store.Destroy(a));
        Assert.False(store.IsAlive(a));
        Assert.False(store.Destroy(a));

        var b = store.Create(EntityKind.Wanderer, 2, 2, 0, 1);
        Assert.Equal(a.Index, b.Index);
        Assert.NotEqual(a.Generation, b.Generation);
        Assert.False(store.IsAlive(a));
        Assert.True(store.IsAlive(b));
        Assert.Equal(1, store.Count);
    }

    [Fact]
    public void FullStoreThrowsAndHighWaterTracksSlots()
    {
        var store = new EntityStore(2);
        store.Create(EntityKind.Player, 0, 0, 0, 1);
        store.Create(EntityKind.Player, 0, 0, 0, 1);
        Assert.Equal(2, store.HighWater);
        Assert.Throws<InvalidOperationException>(() => store.Create(EntityKind.Player, 0, 0, 0, 1));
    }

    [Fact]
    public void PlayerMovesAtItsSpeedAndInterpolatesFromPreviousTick()
    {
        var (_, sim, _, _) = Setup();
        var id = sim.SpawnNear(EntityKind.Player, 10, 10, 0);
        var x0 = sim.Store.X[id.Index];

        sim.SetIntent(id, 1, 0);
        for (var i = 0; i < EntitySimulation.TICK_RATE; i++)
            sim.Tick();

        Assert.Equal(x0 + EntitySimulation.PLAYER_SPEED, sim.Store.X[id.Index], 1e-3f);
        Assert.Equal(sim.Store.X[id.Index] - EntitySimulation.PLAYER_SPEED / EntitySimulation.TICK_RATE, sim.Store.PrevX[id.Index], 1e-3f);
    }

    [Fact]
    public void IntentIsClampedToUnitLength()
    {
        var (_, sim, _, _) = Setup();
        var id = sim.SpawnNear(EntityKind.Player, 10, 10, 0);
        sim.SetIntent(id, 3, 4);
        var length = MathF.Sqrt(sim.Store.MoveX[id.Index] * sim.Store.MoveX[id.Index] + sim.Store.MoveY[id.Index] * sim.Store.MoveY[id.Index]);
        Assert.Equal(1f, length, 1e-5f);
    }

    [Fact]
    public void SolidTilesStopMovementAndEntitiesSlideAlongThem()
    {
        var (world, sim, tiles, _) = Setup();
        var wall = tiles.IdOf("block_brick");
        for (var y = 0; y < 30; y++)
            world.SetTile(12, y, 0, wall);

        var id = sim.SpawnNear(EntityKind.Player, 10.5f, 10.5f, 0);

        sim.SetRunning(id, true);
        sim.SetIntent(id, 1, 1);
        for (var i = 0; i < 5 * EntitySimulation.TICK_RATE; i++)
            sim.Tick();

        Assert.True(sim.Store.X[id.Index] <= 12f - EntitySimulation.RADIUS + 1e-3f, "must not enter the wall tile");
        Assert.True(sim.Store.Y[id.Index] > 20f, "slides along the wall in y");
    }

    [Fact]
    public void UnloadedChunksBlock()
    {
        var (_, sim, _, _) = Setup();
        Assert.True(sim.IsBlocked(5000.5f, 5000.5f, 0));
        Assert.False(sim.IsBlocked(10.5f, 10.5f, 0));
    }

    [Fact]
    public void EntityInsideASolidTileCanWalkOut()
    {
        var (world, sim, tiles, _) = Setup();
        var id = sim.SpawnNear(EntityKind.Player, 10.5f, 10.5f, 0);
        sim.SetRunning(id, true);
        world.SetTile(10, 10, 0, tiles.IdOf("block_stone"));
        Assert.True(sim.IsBlocked(sim.Store.X[id.Index], sim.Store.Y[id.Index], 0));

        sim.SetIntent(id, 1, 0);
        for (var i = 0; i < 20; i++)
            sim.Tick();
        Assert.False(sim.IsBlocked(sim.Store.X[id.Index], sim.Store.Y[id.Index], 0));
    }

    [Fact]
    public void SpawnNearSkipsSolidTilesAndGivesUpWhenNothingIsFree()
    {
        var (world, sim, tiles, _) = Setup();
        world.SetTile(10, 10, 0, tiles.IdOf("block_brick"));
        var id = sim.SpawnNear(EntityKind.Wanderer, 10.5f, 10.5f, 0);
        Assert.False(id.IsNone);
        Assert.False(sim.IsBlocked(sim.Store.X[id.Index], sim.Store.Y[id.Index], 0));
        Assert.True(sim.SpawnNear(EntityKind.Wanderer, 90000f, 90000f, 0).IsNone);
    }

    [Fact]
    public void WanderersAreDeterministicForASeedAndDifferAcrossSeeds()
    {
        static float[] Run(uint seed)
        {
            var (_, sim, _, _) = Setup(seed: seed);
            for (var i = 0; i < 10; i++)
                sim.SpawnNear(EntityKind.Wanderer, 10 + i, 10, 0);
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
            sim.SpawnNear(EntityKind.Wanderer, Chunk.SIZE / 2f + i % 10, Chunk.SIZE / 2f + i / 10, 0);

        for (var t = 0; t < 1000; t++)
        {
            sim.Tick();
            for (var e = 0; e < sim.Store.HighWater; e++)
                Assert.False(sim.IsBlocked(sim.Store.X[e], sim.Store.Y[e], 0), $"entity {e} inside a solid tile at tick {t}");
        }
    }

    [Fact]
    public void AnimationSwitchesBetweenIdleAndWalkAndCycles()
    {
        var (_, sim, _, anims) = Setup();
        var id = sim.SpawnNear(EntityKind.Player, 10.5f, 10.5f, 0);
        var idle = anims.IndexOf("person_idle");
        var walk = anims.IndexOf("person_walk");
        sim.Tick();
        Assert.Equal(idle, sim.Store.Clip[id.Index]);

        sim.SetIntent(id, 1, 0);
        sim.Tick();
        Assert.Equal(walk, sim.Store.Clip[id.Index]);
        Assert.Equal(1, sim.Store.AnimTicks[id.Index]);

        // 5 fps: TICK_RATE / 5 ticks per frame, 4 frames per loop.
        const int perFrame = EntitySimulation.TICK_RATE / 5;
        Assert.Equal(0, anims.FrameAt(walk, perFrame - 1));
        Assert.Equal(1, anims.FrameAt(walk, perFrame));
        Assert.Equal(0, anims.FrameAt(walk, 4 * perFrame));
    }

    [Fact]
    public void FacingFollowsScreenDirection()
    {
        var (_, sim, _, _) = Setup();
        var id = sim.SpawnNear(EntityKind.Player, 10.5f, 10.5f, 0);
        sim.SetIntent(id, 0, 1); // world +y is down-left on screen
        sim.Tick();
        Assert.Equal(-1, sim.Store.FaceX[id.Index]);
        sim.SetIntent(id, 1, 0); // world +x is down-right
        sim.Tick();
        Assert.Equal(1, sim.Store.FaceX[id.Index]);
    }

    [Fact]
    public void AnimationFileRejectsBadClips()
    {
        Assert.Throws<FormatException>(() => AnimationSet.Parse("""{ "clips": [ { "name": "a", "fps": 0, "frames": ["x"] } ] }""", 20));
        Assert.Throws<FormatException>(() => AnimationSet.Parse("""{ "clips": [ { "name": "a", "fps": 40, "frames": ["x"] } ] }""", 20));
        Assert.Throws<FormatException>(() => AnimationSet.Parse("""{ "clips": [ { "name": "a", "fps": 5, "frames": [] } ] }""", 20));
        Assert.Throws<FormatException>(() => AnimationSet.Parse("""{ "clips": [ { "name": "a", "fps": 5, "frames": ["x"] }, { "name": "a", "fps": 5, "frames": ["x"] } ] }""", 20));
    }

    [Fact]
    public void ShippedAnimationFileHasTheClipsTheSimulationNeeds()
    {
        var anims = AnimationSet.Parse(File.ReadAllText(Path.Combine(RepoRoot.Path, "assets", "defs", "animations.json")), EntitySimulation.TICK_RATE);
        _ = anims.IndexOf("person_idle");
        _ = anims.IndexOf("person_walk");
    }

    [Fact]
    public void SpriteBuilderInterpolatesMirrorsAndCulls()
    {
        var (_, sim, _, anims) = Setup();
        var idle = new SpriteRegion(0, 0.0f, 0.0f, 0.5f, 0.5f, 16, 40);
        SpriteRegion[][] frames = [[idle], [idle, idle, idle, idle]];
        var builder = new EntitySpriteBuilder(sim.Store, anims, frames);
        var id = sim.SpawnNear(EntityKind.Player, 10.5f, 10.5f, 0);
        sim.SetIntent(id, 0, 1);
        sim.Tick();
        var output = new SpriteInstance[8];

        var count = builder.Build(output, 0.5f, -1e5f, -1e5f, 2e5f, 2e5f, 7, out var total);
        Assert.Equal(1, count);
        Assert.Equal(1, total);
        var midY = (sim.Store.PrevY[id.Index] + sim.Store.Y[id.Index]) / 2f;
        var midX = (sim.Store.PrevX[id.Index] + sim.Store.X[id.Index]) / 2f;
        Assert.Equal((midX - midY) * 32f - 8f, output[0].X, 1e-2f);
        Assert.Equal((midX + midY) * 16f - 40f, output[0].Y, 1e-2f);
        Assert.Equal(0.5f, output[0].U0); // facing left: U range swapped
        Assert.Equal(0f, output[0].U1);

        Assert.Equal(0, builder.Build(output, 0.5f, 90000f, 90000f, 100f, 100f, 7, out total));
        Assert.Equal(0, total);
    }

    [Fact]
    public void EntityIsDrawnBehindABlockInFrontAndInFrontOfOneBehind()
    {
        var (_, sim, _, anims) = Setup();
        var region = new SpriteRegion(0, 0, 0, 1, 1, 16, 40);
        var builder = new EntitySpriteBuilder(sim.Store, anims, [[region], [region, region, region, region]]);
        sim.SpawnNear(EntityKind.Player, 10.9f, 10.9f, 0);
        var output = new SpriteInstance[2];
        builder.Build(output, 1f, -1e5f, -1e5f, 2e5f, 2e5f, 7, out _);

        var blockInFront = Isopixel.Core.Iso.IsoProjection.DepthKey(11, 10, 0, 4);
        var blockBehind = Isopixel.Core.Iso.IsoProjection.DepthKey(10, 9, 0, 4);
        Assert.True(output[0].Depth < blockInFront);
        Assert.True(output[0].Depth > blockBehind);
    }

    [Fact]
    public void CreatingAndTickingTenThousandEntitiesDoesNotAllocatePerTick()
    {
        var (_, sim, _, _) = Setup(10_000);
        for (var i = 0; i < 10_000; i++)
            sim.SpawnNear(EntityKind.Wanderer, 10 + i % 90, 10 + i / 90, 0, 1);
        sim.Tick(); // warm up
        Assert.Equal(0, Allocations.Fewest(() =>
        {
            for (var t = 0; t < 20; t++)
                sim.Tick();
        }, 3));
    }

    [Fact]
    public void EntityIdNoneIsRecognised()
    {
        Assert.True(EntityId.None.IsNone);
        Assert.False(new EntityId(0, 0).IsNone);
    }
}
