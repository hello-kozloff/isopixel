using Isopixel.Sim;
using Isopixel.World;
using Isopixel.Modules.FogOfWar;
using Isopixel.Modules.BuildingInteriors;
using Isopixel.Modules.CharacterVisibility;

namespace Sample.Character.Tests.World;

public sealed class VisionFieldTests
{
    private const string TILES = """
        { "schema": 1, "tiles": [
          { "name": "grass_a" },
          { "name": "floor_wood" },
          { "name": "block_stone", "solid": true, "offsetY": -96, "layer": 4 },
          { "name": "wall_brick", "shape": "wall", "sprite": "n", "spriteWest": "w", "offsetY": -96, "layer": 2, "solid": true },
          { "name": "wall_door", "shape": "wall", "tags": ["door"], "sprite": "n", "spriteWest": "w", "offsetY": -96, "layer": 2 },
          { "name": "wall_window", "shape": "wall", "tags": ["window"], "sprite": "n", "spriteWest": "w", "offsetY": -96, "layer": 2, "solid": true, "transparent": true }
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

    /// <summary>Room x 10..14, y 10..13, roofed, door in the south wall at x = 12 (north edges of y = 14), a window at x = 14.</summary>
    private static (WorldMap World, TileRegistry Tiles) House()
    {
        var tiles = TileRegistry.Parse(TILES, "tiles.json");
        var world = new WorldMap(new Ground(tiles.IdOf("grass_a")));
        for (var y = -1; y <= 1; y++)
        {
            for (var x = -1; x <= 1; x++)
                world.GetOrCreate(new ChunkCoord(x, y), out _);
        }

        var brick = tiles.IdOf("wall_brick");
        for (var x = 10; x <= 14; x++)
        {
            world.SetWall(x, 10, 0, WallEdge.North, brick);
            var south = x == 12 ? tiles.IdOf("wall_door") : x == 14 ? tiles.IdOf("wall_window") : brick;
            world.SetWall(x, 14, 0, WallEdge.North, south);
            for (var y = 10; y <= 13; y++)
                world.SetTile(x, y, 1, tiles.IdOf("floor_wood"));
        }

        for (var y = 10; y <= 13; y++)
        {
            world.SetWall(10, y, 0, WallEdge.West, brick);
            world.SetWall(15, y, 0, WallEdge.West, brick);
        }

        return (world, tiles);
    }

    private static VisionField Look(WorldMap world, TileRegistry tiles, float x, float y, int facing, SeenMemory? seen = null)
    {
        var vision = new VisionField(tiles);
        vision.Update(world, x, y, 0, facing, Facing8.Dx(facing), Facing8.Dy(facing), seen);
        return vision;
    }

    [Fact]
    public void WallsBlockSightAndDoorsDoNot()
    {
        var (world, tiles) = House();
        var vision = Look(world, tiles, 12.5f, 12.5f, 2); // facing +y, toward the door
        Assert.True(vision.CanSee(12, 16), "straight out through the door");
        Assert.False(vision.CouldSee(8, 16), "behind the south wall");
        Assert.False(vision.CouldSee(20, 12), "behind the east wall");
        Assert.True(vision.CouldSee(11, 11), "inside the room");
    }

    [Fact]
    public void WindowsLetSightThroughButNotPeople()
    {
        var (world, tiles) = House();
        var vision = Look(world, tiles, 14.5f, 12.5f, 2);
        Assert.True(vision.CanSee(14, 16), "through the window");

        var sim = new EntitySimulation(world, tiles, TestDefs.Registry, AnimationSet.Parse(ANIMS, "animations.json", EntitySimulation.TICK_RATE), new EntityStore(4), 1);
        var walker = sim.SpawnNear(TestDefs.Person, 14.5f, 13.5f, 0);
        for (var i = 0; i < 40; i++)
        {
            sim.SetIntent(walker, 0f, 1f);
            sim.Tick();
        }

        Assert.True(sim.Store.Y[walker.Index] < 14f, "the window stops the walker");
    }

    [Fact]
    public void ACornerBlocksOnlyWhenBothWaysAroundAreClosed()
    {
        var (world, tiles) = House();
        var brick = tiles.IdOf("wall_brick");
        // Open field around (30, 30). The ray from (30.5, 30.5) to (32.5, 32.5) passes the corner point (31, 31) exactly.
        world.SetWall(31, 30, 0, WallEdge.West, brick);
        Assert.True(Look(world, tiles, 30.5f, 30.5f, 1).CouldSee(32, 32), "one way around is open");
        world.SetWall(30, 31, 0, WallEdge.North, brick);
        Assert.False(Look(world, tiles, 30.5f, 30.5f, 1).CouldSee(32, 32), "both ways closed");
    }

    [Fact]
    public void SolidBlocksAreSeenButHideWhatIsBehind()
    {
        var (world, tiles) = House();
        world.SetTile(33, 30, 0, tiles.IdOf("block_stone"));
        var vision = Look(world, tiles, 30.5f, 30.5f, 0);
        Assert.True(vision.CanSee(33, 30));
        Assert.False(vision.CouldSee(36, 30));
    }

    [Fact]
    public void TheConeCutsWhatIsBehindButNotThePerceptionCircle()
    {
        var (world, tiles) = House();
        var vision = Look(world, tiles, 30.5f, 30.5f, 0); // facing +x
        Assert.True(vision.CanSee(40, 30), "ahead");
        Assert.True(vision.CanSee(38, 35), "ahead, inside half the cone");
        Assert.False(vision.CouldSee(43, 30), "ahead, beyond the sight range");
        Assert.False(vision.CanSee(22, 30), "behind");
        Assert.True(vision.CouldSee(22, 30), "behind, but in line of sight");
        Assert.True(vision.CanSee(29, 30), "behind, within the perception circle");
        Assert.False(vision.CanSee(28, 30), "behind, past the perception circle");
        Assert.False(vision.CanSee(30, 40), "at the side, outside the cone");
        Assert.False(vision.CanSee(30, 50), "beyond the radius");
    }

    [Fact]
    public void SeenCellsAreRememberedAfterTurningAway()
    {
        var (world, tiles) = House();
        var seen = new SeenMemory();
        var vision = new VisionField(tiles);
        vision.Update(world, 30.5f, 30.5f, 0, 0, 1, 0, seen);
        Assert.True(seen.IsSeen(40, 30, 0));
        Assert.False(seen.IsSeen(22, 30, 0), "behind was never in the cone");
        vision.Update(world, 30.5f, 30.5f, 0, 4, -1, 0, seen);
        Assert.False(vision.CanSee(40, 30));
        Assert.True(seen.IsSeen(40, 30, 0), "still remembered");
        Assert.True(seen.IsSeen(22, 30, 0));
        Assert.False(seen.IsSeen(40, 30, 1), "other level");
    }

    [Fact]
    public void ItRecomputesOnlyOnEvents()
    {
        var (world, tiles) = House();
        var vision = new VisionField(tiles);
        Assert.True(vision.Update(world, 30.1f, 30.1f, 0, 0, 1, 0, null));
        Assert.False(vision.Update(world, 30.4f, 30.3f, 0, 0, 1, 0, null), "same half cell");
        Assert.True(vision.Update(world, 30.6f, 30.3f, 0, 0, 1, 0, null), "next half cell");
        Assert.True(vision.Update(world, 30.6f, 30.3f, 0, 1, 1, 1, null), "facing");
        Assert.False(vision.Update(world, 30.6f, 30.3f, 0, 1, 1, 1, null));
        world.SetWall(35, 35, 0, WallEdge.North, tiles.IdOf("wall_brick"));
        Assert.True(vision.Update(world, 30.6f, 30.3f, 0, 1, 1, 1, null), "a chunk of the window changed");
        Assert.Equal(4, vision.Recomputes);
    }

    [Fact]
    public void AChunkThatLoadsAfterTheBlockersWereFilledIsNoticed()
    {
        var tiles = TileRegistry.Parse(TILES, "tiles.json");
        var world = new WorldMap(new Ground(tiles.IdOf("grass_a")));
        // The 3x3 chunks around chunk (0, 0), except the east neighbour (1, 0): it streams in later.
        for (var y = -1; y <= 1; y++)
        {
            for (var x = -1; x <= 1; x++)
            {
                if ((x, y) != (1, 0))
                    world.GetOrCreate(new ChunkCoord(x, y), out _);
            }
        }

        var vision = new VisionField(tiles) { RangeCells = VisionField.RADIUS };
        Assert.True(vision.Update(world, 16.5f, 16.5f, 0, 0, 1, 0, null));
        Assert.True(vision.CouldSee(34, 16), "no chunk, nothing blocks");

        world.GetOrCreate(new ChunkCoord(1, 0), out _);
        for (var y = 0; y < Chunk.SIZE; y++)
            world.SetWall(33, y, 0, WallEdge.West, tiles.IdOf("wall_brick"));
        Assert.True(vision.Update(world, 16.5f, 16.5f, 0, 0, 1, 0, null), "the new chunk changes the blockers");
        Assert.True(vision.CouldSee(32, 16));
        Assert.False(vision.CouldSee(34, 16), "the wall of the new chunk blocks");
    }

    [Fact]
    public void ItDoesNotAllocate()
    {
        var (world, tiles) = House();
        var vision = new VisionField(tiles);
        var seen = new SeenMemory();
        for (var i = 0; i < 100; i++)
            vision.Update(world, 12.5f + (i % 8) * 0.5f, 12.25f, 0, i % 8, Facing8.Dx(i % 8), Facing8.Dy(i % 8), seen);
        Assert.Equal(0, Allocations.Fewest(() =>
        {
            for (var i = 0; i < 64; i++)
                vision.Update(world, 12.5f + (i % 8) * 0.5f, 12.25f, 0, i % 8, Facing8.Dx(i % 8), Facing8.Dy(i % 8), seen);
        }));
    }

    [Fact]
    public void ItIsDeterministic()
    {
        var (world, tiles) = House();
        var a = new VisionField(tiles);
        var b = new VisionField(tiles);
        var seen = new SeenMemory();
        for (var i = 0; i < 64; i++)
            a.Update(world, 12.5f + (i % 8) * 0.5f, 12.25f, 0, i % 8, Facing8.Dx(i % 8), Facing8.Dy(i % 8), seen);

        a.Update(world, 13.25f, 11.75f, 0, 3, -1, 1, seen);
        b.Update(world, 13.25f, 11.75f, 0, 3, -1, 1, null);
        for (var y = -10; y < 40; y++)
        {
            for (var x = -10; x < 40; x++)
                Assert.Equal(a.CanSee(x, y), b.CanSee(x, y));
        }
    }

    [Fact]
    public void AFadedEntityReachesZeroInThreeTenths()
    {
        var (world, tiles) = House();
        var sim = new EntitySimulation(world, tiles, TestDefs.Registry, AnimationSet.Parse(ANIMS, "animations.json", EntitySimulation.TICK_RATE), new EntityStore(4), 1);
        var player = sim.SpawnNear(TestDefs.Person, 12.5f, 12.5f, 0);
        var other = sim.SpawnNear(TestDefs.Person, 25.5f, 12.5f, 0);
        var vision = Look(world, tiles, 12.5f, 12.5f, 2);
        var fade = new EntityFade(4);
        fade.ShowAll();
        for (var i = 0; i < 3; i++)
            fade.Update(sim.Store, player, vision, null, 0.1f);
        Assert.Equal(0f, fade.Alpha(other.Index));
        Assert.Equal(1f, fade.Alpha(player.Index));
    }

    [Fact]
    public void PeekingThroughAWindowCutsTheRoomBehindIt()
    {
        var (world, tiles) = House();
        var structure = new StructureMap();
        structure.Update(world, 14, 14, 0);
        // Outside, right below the window at (14, 14), facing north (-y) into the room.
        var vision = Look(world, tiles, 14.5f, 14.5f, 6);
        var cut = new Cutaway(tiles);
        cut.Update(world, structure, 14, 14, 0, 0, -1, vision);
        Assert.Equal(1, cut.RoomCount);
        Assert.True(cut.IsCut(WallEdge.North, 11, 14), "the room's south wall");

        world.SetWall(14, 14, 0, WallEdge.North, tiles.IdOf("wall_brick"));
        structure.Invalidate();
        structure.Update(world, 14, 14, 0);
        vision = Look(world, tiles, 14.5f, 14.5f, 6);
        cut.Update(world, structure, 14, 14, 0, 0, -1, vision);
        Assert.Equal(0, cut.RoomCount);
    }

    [Fact]
    public void TownWindowsAvoidCornersAndDoors()
    {
        var (world, _, tiles) = Town.Build();
        var window = tiles.IdOf("wall_window");
        var windows = 0;
        for (var i = 0; i < DemoTown.HOUSE_COUNT; i++)
        {
            var h = DemoTown.House(i);
            for (var level = 0; level < h.Floors; level++)
            {
                for (var x = h.X; x < h.X + h.Width; x++)
                {
                    foreach (var y in new[] { h.Y, h.Y + h.Depth })
                    {
                        if (world.GetWall(x, y, level, WallEdge.North) != window)
                            continue;
                        windows++;
                        Assert.True(x > h.X && x < h.X + h.Width - 1, $"house {i}: window in a corner at {x},{y}");
                        Assert.False(level == 0 && y == h.Y + h.Depth && Math.Abs(x - h.DoorX) <= 1, $"house {i}: window next to the door");
                    }
                }

                for (var y = h.Y; y < h.Y + h.Depth; y++)
                {
                    foreach (var x in new[] { h.X, h.X + h.Width })
                    {
                        if (world.GetWall(x, y, level, WallEdge.West) == window)
                        {
                            windows++;
                            Assert.True(y > h.Y && y < h.Y + h.Depth - 1, $"house {i}: window in a corner at {x},{y}");
                        }
                    }
                }
            }
        }

        Assert.True(windows > 9 * 4, $"only {windows} windows");
    }
}
