using Isopixel.Core.Content;
using Isopixel.Core;
using Isopixel.Render;
using Isopixel.Sim;
using Isopixel.World;

namespace Sample.Character.Tests.World;

public sealed class BuildingTests
{
    private const string TILES = """
        { "schema": 1, "tiles": [
          { "name": "grass_a" }, { "name": "grass_b" }, { "name": "grass_c" }, { "name": "dirt" }, { "name": "stone" },
          { "name": "block_brick", "offsetY": -96, "layer": 4, "solid": true },
          { "name": "block_stone", "offsetY": -96, "layer": 4, "solid": true },
          { "name": "floor_wood" },
          { "name": "wall_brick", "shape": "wall", "sprite": "n", "spriteWest": "w", "offsetY": -96, "layer": 2, "solid": true },
          { "name": "wall_door", "shape": "wall", "tags": ["door"], "sprite": "n", "spriteWest": "w", "offsetY": -96, "layer": 2 },
          { "name": "stairs_px", "shape": "stairs", "climb": "+x", "offsetY": -96, "layer": 3 },
          { "name": "stairs_ny", "shape": "stairs", "climb": "-y", "offsetY": -96, "layer": 3 },
          { "name": "wall_brick_head", "shape": "wall", "sprite": "n", "spriteWest": "w", "offsetY": -96, "layer": 2, "solid": true },
          { "name": "wall_post", "shape": "wall", "sprite": "n", "spriteWest": "w", "offsetY": -96, "layer": 2 },
          { "name": "wall_window", "shape": "wall", "tags": ["window"], "sprite": "n", "spriteWest": "w", "offsetY": -96, "layer": 2, "solid": true, "transparent": true },
          { "name": "sand" },
          { "name": "water", "walk": false, "tags": ["water"] },
          { "name": "stairs_px_0", "shape": "stairs", "climb": "+x", "step": 0, "steps": 3, "offsetY": -96, "layer": 3 },
          { "name": "stairs_px_1", "shape": "stairs", "climb": "+x", "step": 1, "steps": 3, "offsetY": -96, "layer": 3 },
          { "name": "stairs_px_2", "shape": "stairs", "climb": "+x", "step": 2, "steps": 3, "offsetY": -96, "layer": 3 },
          { "name": "stairs_nx_0", "shape": "stairs", "climb": "-x", "step": 0, "steps": 3, "offsetY": -96, "layer": 3 },
          { "name": "stairs_nx_1", "shape": "stairs", "climb": "-x", "step": 1, "steps": 3, "offsetY": -96, "layer": 3 },
          { "name": "stairs_nx_2", "shape": "stairs", "climb": "-x", "step": 2, "steps": 3, "offsetY": -96, "layer": 3 }
        ] }
        """;

    private const string ANIMS = """
        { "schema": 1, "clips": [ { "name": "person_idle", "fps": 1, "frames": ["a"] }, { "name": "person_walk", "fps": 5, "frames": ["a"] } ] }
        """;

    private sealed class Ground(ushort tile) : ITerrainGenerator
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

    private static (WorldMap World, EntitySimulation Sim, TileRegistry Tiles) Setup()
    {
        var tiles = TileRegistry.Parse(TILES, "tiles.json");
        var world = new WorldMap(new Ground(tiles.IdOf("grass_a")));
        for (var y = -1; y <= 1; y++)
        {
            for (var x = -1; x <= 1; x++)
                world.GetOrCreate(new ChunkCoord(x, y), out _);
        }

        var sim = new EntitySimulation(world, tiles, TestDefs.Registry, AnimationSet.Parse(ANIMS, "animations.json", EntitySimulation.TICK_RATE), new EntityStore(32), 1);
        return (world, sim, tiles);
    }

    private static void Walk(EntitySimulation sim, EntityId id, float x, float y, int ticks)
    {
        sim.SetIntent(id, x, y);
        for (var i = 0; i < ticks; i++)
            sim.Tick();
    }

    [Fact]
    public void RegistryParsesWallsAndStairsAndRejectsIncompleteOnes()
    {
        var tiles = TileRegistry.Parse(TILES, "tiles.json");
        Assert.Equal(TileShape.Wall, tiles[tiles.IdOf("wall_brick")].Shape);
        Assert.Equal("w", tiles[tiles.IdOf("wall_brick")].SpriteWest);
        var stairs = tiles[tiles.IdOf("stairs_ny")];
        Assert.Equal((0, -1), (stairs.ClimbX, stairs.ClimbY));
        Assert.Throws<ContentException>(() => TileRegistry.Parse("""{ "schema": 1, "tiles": [ { "name": "w", "shape": "wall" } ] }""", "tiles.json"));
        Assert.Throws<ContentException>(() => TileRegistry.Parse("""{ "schema": 1, "tiles": [ { "name": "s", "shape": "stairs" } ] }""", "tiles.json"));
        Assert.Throws<ContentException>(() => TileRegistry.Parse("""{ "schema": 1, "tiles": [ { "name": "s", "shape": "roof" } ] }""", "tiles.json"));
    }

    [Fact]
    public void WallsAreStoredPerEdgeAndLevelAndBumpTheVersion()
    {
        var (world, _, tiles) = Setup();
        var wall = tiles.IdOf("wall_brick");
        var chunk = world.GetOrCreate(new ChunkCoord(0, 0), out _);
        var version = chunk.Version;

        Assert.True(world.SetWall(5, 6, 1, WallEdge.North, wall));
        Assert.False(world.SetWall(5, 6, 1, WallEdge.North, wall));
        Assert.Equal(wall, world.GetWall(5, 6, 1, WallEdge.North));
        Assert.Equal(TileRegistry.EMPTY, world.GetWall(5, 6, 1, WallEdge.West));
        Assert.Equal(TileRegistry.EMPTY, world.GetWall(5, 6, 0, WallEdge.North));
        Assert.NotEqual(version, chunk.Version);
        Assert.True(chunk.Modified);
        Assert.Equal(1, chunk.HighestLevel);

        Assert.True(world.SetWall(-1, -1, 0, WallEdge.West, wall));
        Assert.Equal(wall, world.GetWall(-1, -1, 0, WallEdge.West));
        Assert.True(world.SetWall(5, 6, 1, WallEdge.North, TileRegistry.EMPTY));
        Assert.False(world.SetWall(7, 7, 0, WallEdge.West, TileRegistry.EMPTY));
        Assert.False(world.SetWall(0, 0, Chunk.LEVELS, WallEdge.North, wall));
    }

    [Fact]
    public void SolidWallBlocksMovementButADoorwayDoesNot()
    {
        var (world, sim, tiles) = Setup();
        // North edge of row y = 12 for x in 9..11: a wall with a doorway at x = 10.
        world.SetWall(9, 12, 0, WallEdge.North, tiles.IdOf("wall_brick"));
        world.SetWall(10, 12, 0, WallEdge.North, tiles.IdOf("wall_door"));
        world.SetWall(11, 12, 0, WallEdge.North, tiles.IdOf("wall_brick"));

        var blocked = sim.SpawnNear(TestDefs.Person, 9.5f, 14.5f, 0);

        sim.SetRunning(blocked, true);
        Walk(sim, blocked, 0, -1, 80);
        Assert.True(sim.Store.Y[blocked.Index] >= 12f + EntitySimulation.RADIUS, "stopped by the wall");

        var through = sim.SpawnNear(TestDefs.Person, 10.5f, 14.5f, 0);

        sim.SetRunning(through, true);
        Walk(sim, through, 0, -1, 80);
        Assert.True(sim.Store.Y[through.Index] < 11f, "walked through the doorway");
    }

    [Fact]
    public void WestWallBlocksAndEntityCanSlideAlongIt()
    {
        var (world, sim, tiles) = Setup();
        for (var y = 8; y < 20; y++)
            world.SetWall(12, y, 0, WallEdge.West, tiles.IdOf("wall_brick"));

        var id = sim.SpawnNear(TestDefs.Person, 10.5f, 10.5f, 0);

        sim.SetRunning(id, true);
        Walk(sim, id, 1, 1, 2 * EntitySimulation.TICK_RATE);
        Assert.True(sim.Store.X[id.Index] <= 12f - EntitySimulation.RADIUS + 1e-3f);
        Assert.True(sim.Store.Y[id.Index] > 14f, "slides along the wall");
    }

    [Fact]
    public void NoFloorMeansNoStandingAndHolesAreEdgesNotTraps()
    {
        var (world, sim, _) = Setup();
        for (var x = 12; x < 16; x++)
        {
            for (var y = 8; y < 14; y++)
                world.SetTile(x, y, 0, TileRegistry.EMPTY);
        }

        var id = sim.SpawnNear(TestDefs.Person, 10.5f, 10.5f, 0);
        Walk(sim, id, 1, 0, 100);
        Assert.True(sim.Store.X[id.Index] < 12f + EntitySimulation.RADIUS, "stops at the edge of the hole");
        Assert.False(sim.Standable(13, 10, 0));
        Assert.True(sim.IsBlocked(13.5f, 10.5f, 0));
        Assert.False(sim.IsBlocked(10.5f, 10.5f, 0));
    }

    /// <summary>Stairs at (20, 10) rising toward +x, landing floor on level 1 from x = 21 on, stairwell above the stairs.</summary>
    private static (WorldMap World, EntitySimulation Sim) StairHouse()
    {
        var (world, sim, tiles) = Setup();
        world.SetTile(20, 10, 0, tiles.IdOf("stairs_px"));
        for (var x = 21; x <= 26; x++)
        {
            for (var y = 6; y <= 14; y++)
                world.SetTile(x, y, 1, tiles.IdOf("floor_wood"));
        }

        return (world, sim);
    }

    [Fact]
    public void WalkingUpStairsRaisesLiftThenSwitchesToTheNextLevel()
    {
        var (_, sim) = StairHouse();
        var id = sim.SpawnNear(TestDefs.Person, 19.5f, 10.5f, 0, 0);
        Assert.Equal(19.5f, sim.Store.X[id.Index]);

        var seenLift = false;
        sim.SetIntent(id, 1, 0);
        for (var i = 0; i < 80; i++)
        {
            sim.Tick();
            if (sim.Store.Level[id.Index] == 0 && sim.Store.X[id.Index] >= 20.2f && sim.Store.X[id.Index] < 20.8f)
            {
                seenLift = true;
                Assert.Equal(sim.Store.X[id.Index] - 20f, sim.Store.Lift[id.Index], 1e-4f);
            }
        }

        Assert.True(seenLift);
        Assert.Equal(1, sim.Store.Level[id.Index]);
        Assert.Equal(0f, sim.Store.Lift[id.Index]);
        Assert.True(sim.Store.X[id.Index] > 21f);
    }

    [Fact]
    public void WalkingBackDownTheStairwellReturnsToLevelZero()
    {
        var (_, sim) = StairHouse();
        var id = sim.SpawnNear(TestDefs.Person, 22.5f, 10.5f, 1, 0);
        sim.SetRunning(id, true);
        Assert.Equal(1, sim.Store.Level[id.Index]);

        var maxLift = 0f;
        sim.SetIntent(id, -1, 0);
        for (var i = 0; i < 80; i++)
        {
            sim.Tick();
            maxLift = Math.Max(maxLift, sim.Store.Lift[id.Index]);
        }

        Assert.Equal(0, sim.Store.Level[id.Index]);
        Assert.True(maxLift > 0.9f, "started the descent at the top of the stairs");
        Assert.True(sim.Store.X[id.Index] < 20f, "left the stairs at the bottom");
    }

    [Fact]
    public void SideEntryIntoTheStairwellIsBlockedOnTheUpperLevel()
    {
        var (_, sim) = StairHouse();
        var id = sim.SpawnNear(TestDefs.Person, 21.5f, 8.5f, 1, 0);
        Assert.False(id.IsNone);
        Walk(sim, id, 0, 1, 40); // walks along x = 21.5, no hole there
        Assert.Equal(1, sim.Store.Level[id.Index]);

        var other = sim.SpawnNear(TestDefs.Person, 21.5f, 12.5f, 1, 0);
        // Tiles at x = 20 on level 1 do not exist (the stairwell and outside): walking -x over them is blocked except through the stair rule.
        Walk(sim, other, -1, 1, 60);
        Assert.Equal(1, sim.Store.Level[other.Index]);
        Assert.True(sim.Store.X[other.Index] >= 21f - 0.01f);
    }

    [Fact]
    public void CeilingChecksLevelsAboveOnly()
    {
        var (world, _, tiles) = Setup();
        Assert.False(world.HasCeiling(5, 5, 0));
        world.SetTile(5, 5, 2, tiles.IdOf("floor_wood"));
        Assert.True(world.HasCeiling(5, 5, 0));
        Assert.True(world.HasCeiling(5, 5, 1));
        Assert.False(world.HasCeiling(5, 5, 2));
    }

    [Fact]
    public void GeneratedHousesAreDeterministicAndWellFormed()
    {
        var tiles = TileRegistry.Parse(TILES, "tiles.json");
        var a = new WorldMap(new TerrainGenerator(3, tiles));
        var b = new WorldMap(new TerrainGenerator(3, tiles));
        var walls = 0;
        var doors = 0;
        var stairs = 0;
        for (var cy = -3; cy <= 3; cy++)
        {
            for (var cx = -3; cx <= 3; cx++)
            {
                var ca = a.GetOrCreate(new ChunkCoord(cx, cy), out _);
                var cb = b.GetOrCreate(new ChunkCoord(-cx, -cy), out _);
                _ = cb;
                var cb2 = b.GetOrCreate(new ChunkCoord(cx, cy), out _);
                Assert.Equal(ca.Tiles, cb2.Tiles);
                Assert.Equal(ca.WallNorth, cb2.WallNorth);
                Assert.Equal(ca.WallWest, cb2.WallWest);
                foreach (var w in ca.WallNorth ?? [])
                {
                    walls += w == tiles.IdOf("wall_brick") ? 1 : 0;
                    doors += w == tiles.IdOf("wall_door") ? 1 : 0;
                }

                foreach (var t in ca.Tiles)
                    stairs += t == tiles.IdOf("stairs_px") ? 1 : 0;
            }
        }

        Assert.True(walls > 40, "some houses exist in a 7x7 chunk area");
        Assert.True(doors > 0);
        Assert.True(stairs > 0 || doors > 0);
    }

    [Fact]
    public void EveryGeneratedHouseHasACornerPostOnEveryStoreyThatBlocksNothing()
    {
        var tiles = TileRegistry.Parse(TILES, "tiles.json");
        var world = new WorldMap(new TerrainGenerator(11, tiles));
        for (var cy = -3; cy <= 3; cy++)
        {
            for (var cx = -3; cx <= 3; cx++)
                world.GetOrCreate(new ChunkCoord(cx, cy), out _);
        }

        var post = tiles.IdOf("wall_post");
        Assert.False(tiles[post].Solid);
        var posts = 0;
        for (var y = -90; y < 96; y++)
        {
            for (var x = -90; x < 96; x++)
            {
                for (var level = 0; level < 2; level++)
                {
                    if (world.GetWall(x, y, level, WallEdge.North) != post)
                        continue;
                    posts++;
                    // The corner of the south wall (ends at x - 1) and the east wall (ends at y - 1).
                    Assert.Equal(tiles.IdOf("wall_brick"), world.GetWall(x - 1, y, level, WallEdge.North));
                    Assert.Equal(tiles.IdOf("wall_brick"), world.GetWall(x, y - 1, level, WallEdge.West));
                }
            }
        }

        Assert.True(posts > 0, "houses exist in the area");
    }

    [Fact]
    public void EveryGeneratedDoorCanBeWalkedThroughAndEveryStaircaseClimbed()
    {
        var tiles = TileRegistry.Parse(TILES, "tiles.json");
        var world = new WorldMap(new TerrainGenerator(11, tiles));
        for (var cy = -3; cy <= 3; cy++)
        {
            for (var cx = -3; cx <= 3; cx++)
                world.GetOrCreate(new ChunkCoord(cx, cy), out _);
        }

        var sim = new EntitySimulation(world, tiles, TestDefs.Registry, AnimationSet.Parse(ANIMS, "animations.json", EntitySimulation.TICK_RATE), new EntityStore(512), 1);
        var door = tiles.IdOf("wall_door");
        var stairsId = tiles.IdOf("stairs_px_0");
        var doors = 0;
        var climbed = 0;
        for (var y = -90; y < 96; y++)
        {
            for (var x = -90; x < 96; x++)
            {
                if (world.GetWall(x, y, 0, WallEdge.North) == door)
                {
                    doors++;
                    // The cell outside (south of the door) leads north into the house.
                    var id = TestDefs.Create(sim.Store, TestDefs.Person, x + 0.5f, y + 0.5f, 0, TestDefs.RunSpeed);
                    sim.SetIntent(id, 0, -1);
                    for (var t = 0; t < 12; t++)
                        sim.Tick();
                    Assert.True(sim.Store.Y[id.Index] < y - 0.2f, $"door at {x},{y} passable");
                    sim.Store.Destroy(id);
                }

                if (world.GetTile(x, y, 0) == stairsId)
                {
                    var id = TestDefs.Create(sim.Store, TestDefs.Person, x - 0.5f, y + 0.5f, 0, TestDefs.RunSpeed);
                    sim.SetIntent(id, 1, 0);
                    for (var t = 0; t < 90; t++)
                        sim.Tick();
                    Assert.Equal(1, sim.Store.Level[id.Index]);
                    climbed++;
                    sim.Store.Destroy(id);
                }
            }
        }

        Assert.True(doors > 0 && climbed > 0, $"doors {doors}, staircases {climbed}");
    }

    [Fact]
    public void MeshCacheDrawsWallsAndCutsLevels()
    {
        var tiles = TileRegistry.Parse(TILES, "tiles.json");
        var world = new WorldMap(new Ground(tiles.IdOf("grass_a")));
        var regions = new SpriteRegion[tiles.Count + 1];
        var west = new SpriteRegion[tiles.Count + 1];
        for (var i = 1; i <= tiles.Count; i++)
        {
            regions[i] = new SpriteRegion(i, 0, 0, 1, 1, 64, 128);
            west[i] = new SpriteRegion(100 + i, 0, 0, 1, 1, 64, 128);
        }

        var cache = new ChunkMeshCache(tiles, regions, west);
        var wall = tiles.IdOf("wall_brick");
        world.GetOrCreate(new ChunkCoord(0, 0), out _);
        world.SetWall(4, 4, 0, WallEdge.North, wall);
        world.SetWall(4, 4, 0, WallEdge.West, wall);
        world.SetTile(4, 4, 2, tiles.IdOf("floor_wood"));
        var output = new SpriteInstance[Chunk.AREA + 16];

        var all = cache.Collect(world, output, -1e5f, -1e5f, 2e5f, 2e5f, 7, out var total);
        Assert.Equal(Chunk.AREA + 3, all);
        Assert.Equal(all, total);
        Assert.Contains(output.AsSpan(0, all).ToArray(), i => i.Layer == 100 + wall);
        Assert.Contains(output.AsSpan(0, all).ToArray(), i => i.Layer == wall);

        Assert.Equal(Chunk.AREA + 2, cache.Collect(world, output, -1e5f, -1e5f, 2e5f, 2e5f, 1, out _));
        Assert.Equal(Chunk.AREA + 2, cache.Collect(world, output, -1e5f, -1e5f, 2e5f, 2e5f, 0, out _));

        // Wall sprites stand 96 px above the edge's cell corner and sort in front of the floor of their own cell.
        var north = output.AsSpan(0, all).ToArray().Single(i => i.Layer == wall);
        var (sx, sy) = Isopixel.Core.Iso.IsoProjection.ToScreen(4, 4, 0);
        Assert.Equal(sx - 32f, north.X, 1e-3f);
        Assert.Equal(sy - 96f, north.Y, 1e-3f);
        Assert.Equal(Isopixel.Core.Iso.IsoProjection.DepthKey(4, 4, 0, 2), north.Depth);
    }

    [Fact]
    public void EntityBuildersPlaceAnEntityOnStairsAtItsLiftedHeightAndHonourTheLevelCut()
    {
        var (_, sim) = StairHouse();
        var id = sim.SpawnNear(TestDefs.Person, 19.5f, 10.5f, 0, 0);
        sim.SetRunning(id, true);
        sim.SetIntent(id, 1, 0);
        for (var i = 0; i < EntitySimulation.TICK_RATE * 3 / 10; i++)
            sim.Tick();
        Assert.InRange(sim.Store.Lift[id.Index], 0.05f, 0.95f);

        var anims = AnimationSet.Parse(ANIMS, "animations.json", EntitySimulation.TICK_RATE);
        var region = new SpriteRegion(0, 0, 0, 1, 1, 16, 40);
        var builder = new EntitySpriteBuilder(sim.Store, TestDefs.Registry, anims, [[region], [region]]);
        var output = new SpriteInstance[2];
        Assert.Equal(1, builder.Build(output, 1f, -1e5f, -1e5f, 2e5f, 2e5f, 7, out _));
        var (_, groundY) = Isopixel.Core.Iso.IsoProjection.ToScreen(sim.Store.X[id.Index], sim.Store.Y[id.Index], 0);
        Assert.Equal(groundY - sim.Store.Lift[id.Index] * 96f - 40f, output[0].Y, 1e-2f);

        sim.Store.Level[id.Index] = 3;
        Assert.Equal(0, builder.Build(output, 1f, -1e5f, -1e5f, 2e5f, 2e5f, 2, out _));
    }
}
