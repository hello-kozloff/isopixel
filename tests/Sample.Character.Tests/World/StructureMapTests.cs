using Isopixel.World;
using Isopixel.Modules.BuildingInteriors;

namespace Sample.Character.Tests.World;

public sealed class StructureMapTests
{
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

    [Fact]
    public void DemoTownHasItsNineBuildingsWithBoundsAndTop()
    {
        var (world, _, _) = Town.Build();
        var map = new StructureMap();
        Assert.True(map.Update(world, 19, 30, 0));
        Assert.True(map.BuildingCount >= DemoTown.HOUSE_COUNT);
        var seen = new HashSet<int>();
        for (var i = 0; i < DemoTown.HOUSE_COUNT; i++)
        {
            var h = DemoTown.House(i);
            var id = map.BuildingAt(h.X + 1, h.Y + 1);
            Assert.NotEqual(0, id);
            Assert.True(seen.Add(id), $"house {i} shares a building id");
            var b = map[id];
            Assert.Equal((h.X, h.Y, h.X + h.Width - 1, h.Y + h.Depth - 1), (b.MinX, b.MinY, b.MaxX, b.MaxY));
            Assert.Equal(h.Floors, b.Top);
            Assert.Equal(h.Width * h.Depth, b.Cells);
        }

        Assert.Equal(0, map.BuildingAt(20, 24)); // street
    }

    [Fact]
    public void SouthAndEastWallsAndTheCornerPostBelongToTheHouse()
    {
        var (world, _, _) = Town.Build();
        var map = new StructureMap();
        map.Update(world, 19, 30, 0);
        var h = DemoTown.House(7);
        var id = map.BuildingAt(h.X, h.Y);
        for (var x = h.X; x < h.X + h.Width; x++)
        {
            Assert.Equal(id, map.EdgeOwner(WallEdge.North, x, h.Y + h.Depth)); // south wall, on cells outside
            Assert.Equal(id, map.EdgeOwner(WallEdge.North, x, h.Y)); // north wall
        }

        for (var y = h.Y; y < h.Y + h.Depth; y++)
        {
            Assert.Equal(id, map.EdgeOwner(WallEdge.West, h.X + h.Width, y)); // east wall, on cells outside
            Assert.Equal(id, map.EdgeOwner(WallEdge.West, h.X, y)); // west wall
        }

        Assert.Equal(id, map.EdgeOwner(WallEdge.North, h.X + h.Width, h.Y + h.Depth)); // corner post
        Assert.Equal(0, map.EdgeOwner(WallEdge.North, h.X + h.Width + 2, h.Y + h.Depth + 2));
    }

    [Fact]
    public void PartitionSplitsAWideHouseIntoTwoRoomsJoinedByADoor()
    {
        var (world, sim, tiles) = Town.Build();
        var map = new StructureMap();
        map.Update(world, 19, 30, 0);
        var h = DemoTown.House(7); // 9 wide: partition on the west edge of x = 19, door at row Y + Depth / 2
        var left = map.RoomAt(18, 30);
        var right = map.RoomAt(19, 30);
        Assert.NotEqual(0, left);
        Assert.NotEqual(0, right);
        Assert.NotEqual(left, right);
        Assert.Equal(h.Width * h.Depth, map.RoomSize(left) + map.RoomSize(right));
        Assert.Equal(tiles.IdOf("wall_door"), world.GetWall(19, h.Y + h.Depth / 2, 0, WallEdge.West));
        Assert.Equal(tiles.IdOf("wall_door"), world.GetWall(19, h.Y + h.Depth / 2, 1, WallEdge.West));
        Assert.False(sim.IsBlocked(19.0f, h.Y + h.Depth / 2 + 0.5f, 0), "the partition door is passable");

        var narrow = DemoTown.House(2); // 8 wide, 1 storey: also split
        Assert.NotEqual(map.RoomAt(narrow.X, narrow.Y), map.RoomAt(narrow.X + narrow.Width - 1, narrow.Y));
    }

    [Fact]
    public void AnInteriorPostDoesNotSplitARoomWhenTheTilesAreKnown()
    {
        var (world, _, tiles) = Town.Build();
        var h = DemoTown.House(4); // one storey: one room under the roof (no partition)
        var x = h.X + 3;
        var y = h.Y + 3;
        var plain = new StructureMap(tiles);
        plain.Update(world, x, y, 0);
        var rooms = plain.RoomCount;
        world.SetWall(x, y, 0, WallEdge.North, tiles.IdOf("wall_post"));
        var withTiles = new StructureMap(tiles);
        withTiles.Update(world, x, y, 0);
        Assert.Equal(rooms, withTiles.RoomCount);
        Assert.Equal(withTiles.RoomAt(x, y), withTiles.RoomAt(x, y - 1));
    }

    [Fact]
    public void RoomsExistOnlyWhereSomethingIsAbove()
    {
        var (world, _, _) = Town.Build();
        var map = new StructureMap();
        map.Update(world, 19, 30, 2); // top storey of house 7, under its roof
        Assert.NotEqual(0, map.RoomAt(20, 30));
        Assert.Equal(0, map.RoomAt(DemoTown.House(4).X + 1, DemoTown.House(4).Y + 1)); // house 4 has one storey: level 2 is air
        map.Update(world, 19, 30, 3); // the roof of house 7
        Assert.Equal(0, map.RoomAt(20, 30));
    }

    [Fact]
    public void ARoofedHallOfSixtyCellsIsOneRoom()
    {
        var tiles = TileRegistry.Parse("""
            { "schema": 1, "tiles": [ { "name": "grass_a" }, { "name": "floor_wood" },
              { "name": "wall_brick", "shape": "wall", "sprite": "n", "spriteWest": "w", "offsetY": -96, "layer": 2, "solid": true } ] }
            """, "tiles.json");
        var world = new WorldMap(new Ground(tiles.IdOf("grass_a")));
        world.GetOrCreate(new ChunkCoord(0, 0), out _);
        var brick = tiles.IdOf("wall_brick");
        for (var x = 4; x < 14; x++)
        {
            for (var y = 4; y < 10; y++)
                world.SetTile(x, y, 1, tiles.IdOf("floor_wood"));
            world.SetWall(x, 4, 0, WallEdge.North, brick);
            world.SetWall(x, 10, 0, WallEdge.North, brick);
        }

        for (var y = 4; y < 10; y++)
        {
            world.SetWall(4, y, 0, WallEdge.West, brick);
            world.SetWall(14, y, 0, WallEdge.West, brick);
        }

        var map = new StructureMap();
        map.Update(world, 8, 7, 0);
        Assert.Equal(1, map.BuildingCount);
        Assert.Equal(1, map.RoomCount);
        Assert.Equal(60, map.RoomSize(map.RoomAt(8, 7)));
        Assert.Equal((4, 4, 13, 9), map.RoomBounds(map.RoomAt(8, 7)));
    }

    [Fact]
    public void RelabelsOnMovesBetweenChunksAndOnEditsInsideTheWindowOnly()
    {
        var (world, _, tiles) = Town.Build();
        var map = new StructureMap();
        Assert.True(map.Update(world, 19, 30, 0));
        Assert.False(map.Update(world, 20, 30, 0), "same chunk, same level");
        Assert.True(map.Update(world, 19, 30, 1), "level changed");
        for (var i = 0; i < StructureMap.EDIT_INTERVAL; i++)
            map.Update(world, 19, 30, 1);

        world.SetTile(400, 400, 1, tiles.IdOf("floor_wood")); // far outside the window
        for (var i = 0; i < 2 * StructureMap.EDIT_INTERVAL; i++)
            Assert.False(map.Update(world, 19, 30, 1));

        world.SetTile(40, 40, 1, tiles.IdOf("floor_wood")); // inside the window
        var relabelled = false;
        for (var i = 0; i < StructureMap.EDIT_INTERVAL && !relabelled; i++)
            relabelled = map.Update(world, 19, 30, 1);
        Assert.True(relabelled);
        Assert.NotEqual(0, map.BuildingAt(40, 40));
    }

    [Fact]
    public void RelabellingDoesNotAllocateAfterWarmup()
    {
        var (world, _, _) = Town.Build();
        var map = new StructureMap();
        // Warm up past tiered compilation (a tier-up during the measured loop shows up as runtime allocations on this thread).
        for (var i = 0; i < 200; i++)
        {
            map.Invalidate();
            map.Update(world, 19, 30, i & 1);
        }

        Assert.Equal(0, Allocations.Fewest(() =>
        {
            for (var i = 0; i < 20; i++)
            {
                map.Invalidate();
                map.Update(world, 19, 30, i & 1);
            }
        }));
    }

    /// <summary>Walls around the cells x0..x1, y0..y1 of a level.</summary>
    private static void Enclose(WorldMap world, int x0, int y0, int x1, int y1, int level, ushort wall)
    {
        for (var x = x0; x <= x1; x++)
        {
            world.SetWall(x, y0, level, WallEdge.North, wall);
            world.SetWall(x, y1 + 1, level, WallEdge.North, wall);
        }

        for (var y = y0; y <= y1; y++)
        {
            world.SetWall(x0, y, level, WallEdge.West, wall);
            world.SetWall(x1 + 1, y, level, WallEdge.West, wall);
        }
    }

    private static WorldMap Field()
    {
        var world = new WorldMap(new Ground(1));
        for (var cy = -2; cy <= 2; cy++)
        {
            for (var cx = -2; cx <= 2; cx++)
                world.GetOrCreate(new ChunkCoord(cx, cy), out _);
        }

        return world;
    }

    private static void Roof(WorldMap world, int x0, int y0, int x1, int y1, int level)
    {
        for (var y = y0; y <= y1; y++)
        {
            for (var x = x0; x <= x1; x++)
                world.SetTile(x, y, level, 1);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void AHouseWithoutARoofIsLabelledAndCutLikeOneWithIt(int level)
    {
        var (_, _, tiles) = Town.Build();
        var wall = tiles.IdOf("wall_brick");
        var maps = new StructureMap[2];
        var cuts = new Cutaway[2];
        for (var i = 0; i < 2; i++)
        {
            var world = Field();
            if (level > 0)
                Roof(world, 4, 4, 9, 7, level);
            Enclose(world, 4, 4, 9, 7, level, wall);
            for (var y = 4; y <= 7; y++)
                world.SetWall(7, y, level, WallEdge.West, y == 5 ? tiles.IdOf("wall_door") : wall);
            if (i == 1)
                Roof(world, 4, 4, 9, 7, level + 1);
            maps[i] = new StructureMap(tiles);
            maps[i].Update(world, 5, 5, level);
            cuts[i] = new Cutaway(tiles);
            cuts[i].Update(world, maps[i], 5, 5, level, 0, 1);
            cuts[i].Step();
        }

        Assert.Equal(1, maps[0].BuildingCount);
        Assert.Equal(maps[1][1], maps[0][1]);
        Assert.Equal(2, maps[0].RoomCount);
        Assert.Equal(0, maps[0].RoomAt(10, 5));
        Assert.True(cuts[0].IsCut(WallEdge.North, 5, 8), "the front wall");
        Assert.False(cuts[0].IsCut(WallEdge.North, 5, 4), "the back wall");
        for (var y = 3; y <= 9; y++)
        {
            for (var x = 3; x <= 11; x++)
            {
                Assert.Equal(maps[1].RoomAt(x, y), maps[0].RoomAt(x, y));
                Assert.Equal(cuts[1].HeightAt(WallEdge.North, x, y), cuts[0].HeightAt(WallEdge.North, x, y));
                Assert.Equal(cuts[1].HeightAt(WallEdge.West, x, y), cuts[0].HeightAt(WallEdge.West, x, y));
            }
        }
    }

    [Fact]
    public void WallsWithAGapEncloseNothing()
    {
        var world = Field();
        Enclose(world, 4, 4, 9, 7, 0, 9);
        world.SetWall(6, 8, 0, WallEdge.North, TileRegistry.EMPTY);
        var map = new StructureMap();
        map.Update(world, 5, 5, 0);
        Assert.Equal(0, map.BuildingCount);
        Assert.Equal(0, map.RoomAt(5, 5));
    }

    [Fact]
    public void AHalfRoofedRoomIsOneRoom()
    {
        var world = Field();
        Enclose(world, 4, 4, 9, 7, 0, 9);
        Roof(world, 6, 5, 7, 6, 1);
        var map = new StructureMap();
        map.Update(world, 5, 5, 0);
        Assert.Equal((1, 1), (map.BuildingCount, map.RoomCount));
        Assert.Equal(24, map.RoomSize(map.RoomAt(5, 5)));
    }

    [Fact]
    public void AWalledYardAroundAHouseStaysOutdoors()
    {
        var world = Field();
        Enclose(world, 0, 0, 14, 14, 0, 9);
        Enclose(world, 4, 4, 9, 7, 0, 9);
        Roof(world, 4, 4, 9, 7, 1);
        var map = new StructureMap();
        map.Update(world, 5, 5, 0);
        Assert.Equal(1, map.BuildingCount);
        Assert.Equal(24, map[1].Cells);
        Assert.Equal(0, map.RoomAt(1, 1));
        Assert.NotEqual(0, map.RoomAt(5, 5));
    }
}
