using Isopixel.Render;
using Isopixel.Sim;
using Isopixel.World;
using Isopixel.Modules.BuildingInteriors;
using Isopixel.Modules.CharacterVisibility;

namespace Sample.Character.Tests.World;

public sealed class ViewCutTests
{
    private static (WorldMap World, TileRegistry Tiles, StructureMap Map, ViewCut View) At(int x, int y, int level)
    {
        var (world, _, tiles) = Town.Build();
        var map = new StructureMap();
        map.Update(world, x, y, level);
        var view = new ViewCut();
        view.Update(map, x, y, level);
        view.Step(1f, 0.2f);
        return (world, tiles, map, view);
    }

    private static int Id(StructureMap map, int house)
    {
        var h = DemoTown.House(house);
        return map.BuildingAt(h.X + 1, h.Y + 1);
    }

    private static int CollapsedHouses(StructureMap map, ViewCut view)
    {
        var count = 0;
        for (var i = 0; i < DemoTown.HOUSE_COUNT; i++)
        {
            var id = Id(map, i);
            if (id != view.Own && view.IsCollapsed(id))
                count++;
        }

        return count;
    }

    [Fact]
    public void InsideOnlyTheOwnUpperLevelsAndCoveringNeighboursAreHidden()
    {
        var (_, _, map, view) = At(19, 30, 0); // house 7, 3 storeys
        Assert.Equal(Id(map, 7), view.Own);
        Assert.False(view.IsDrawn(19, 30, 1), "own first floor");
        Assert.True(view.IsDrawn(19, 30, 0));
        for (var i = 0; i < DemoTown.HOUSE_COUNT; i++)
        {
            var id = Id(map, i);
            if (id == view.Own || view.IsCollapsed(id))
                continue;
            var h = DemoTown.House(i);
            Assert.True(view.IsDrawn(h.X + 1, h.Y + 1, h.Floors), $"house {i} keeps its roof");
        }

        // House 1 to the north (4 storeys) stays whole: it is behind the player.
        Assert.False(view.IsCollapsed(Id(map, 1)));
    }

    [Fact]
    public void ANeighbourWhoseUpperFloorCoversTheRoomCollapsesFromInside()
    {
        var (_, _, map, view) = At(19, 30, 0);
        // House 8 (2 storeys, 26..33 x 26..33): its roof is drawn over the south-east cells of the room.
        Assert.True(view.IsCollapsed(Id(map, 8)));
    }

    [Fact]
    public void BehindATallHouseOnlyThatHouseCollapses()
    {
        var (_, _, map, view) = At(30, 12, 0); // north of house 5 (4 storeys)
        Assert.True(view.IsCollapsed(Id(map, 5)));
        Assert.Equal(1, CollapsedHouses(map, view));
        Assert.Equal(0, view.Own);
    }

    [Fact]
    public void InTheOpenNothingCollapses()
    {
        var (_, _, map, view) = At(20, 39, 0); // south of the town
        Assert.Equal(0, CollapsedHouses(map, view));
        Assert.Equal(0, view.CollapsedCount);
    }

    [Fact]
    public void WalkingInAndOutOfCoverWithinTheHoldDoesNotFlicker()
    {
        var (world, _, _) = Town.Build();
        var map = new StructureMap();
        var view = new ViewCut();
        map.Update(world, 30, 12, 0);
        view.Update(map, 30, 12, 0);
        var house = map.BuildingAt(27, 15);
        Assert.True(view.IsCollapsed(house));
        for (var i = 0; i < 6; i++)
        {
            // Step to a cell from which house 5 covers nothing (south of the town), back again, every 0.1 s.
            view.Update(map, i % 2 == 0 ? 20 : 30, i % 2 == 0 ? 39 : 12, 0);
            view.Step(0.1f, 0.2f);
            Assert.True(view.IsCollapsed(house), $"step {i}");
        }

        view.Update(map, 20, 39, 0);
        view.Step(0.2f, 0.2f);
        view.Step(0.2f, 0.2f);
        Assert.False(view.IsCollapsed(house), "after the hold");
    }

    [Fact]
    public void OnTheStairsTheNextFloorWaitsForTheArrival()
    {
        var (_, _, _, view) = At(15, 27, 0); // bottom of house 7's stairs
        Assert.False(view.IsDrawn(16, 27, 1), "level 1 stays hidden until Level becomes 1");
        var (_, _, _, upstairs) = At(17, 27, 1);
        Assert.True(upstairs.IsDrawn(17, 27, 1));
        Assert.False(upstairs.IsDrawn(17, 27, 2));
    }

    [Fact]
    public void HiddenFloorsLoseTheirSouthAndEastWallsAndPost()
    {
        var (world, tiles, map, view) = At(19, 30, 0);
        var regions = new SpriteRegion[tiles.Count + 1];
        var west = new SpriteRegion[tiles.Count + 1];
        for (var i = 1; i <= tiles.Count; i++)
        {
            regions[i] = new SpriteRegion(0, 0, 0, 1, 1, 64, 128);
            west[i] = new SpriteRegion(0, 0, 0, 1, 1, 64, 128);
        }

        var cache = new ChunkMeshCache(tiles, regions, west);
        var output = new SpriteInstance[200_000];
        var count = cache.Collect(world, output, -1e5f, -1e5f, 2e5f, 2e5f, new ViewCutLevels(view), default(NoWallCut), out _);
        var h = DemoTown.House(7);
        var own = view.Own;
        var upperOwn = 0;
        var upperOther = 0;
        foreach (var s in output.AsSpan(0, count))
        {
            var level = (int)(s.Cell >> 24 & 15);
            var x = (int)(s.Cell & 4095);
            var y = (int)(s.Cell >> 12 & 4095);
            if (level == 0)
                continue;
            // Walls on the cells just outside the south and east sides, and the post, sit on cells outside the house.
            if (x >= h.X && x <= h.X + h.Width && y >= h.Y && y <= h.Y + h.Depth)
                upperOwn++;
            else if (map.BuildingAt(x, y) != 0 && map.BuildingAt(x, y) != own)
                upperOther++;
        }

        Assert.Equal(0, upperOwn);
        Assert.True(upperOther > 0, "other buildings keep their upper floors");
        Assert.True(cache.LastHidden > 0);
    }

    [Fact]
    public void EntitiesOnHiddenFloorsAreNotSeen()
    {
        var (_, _, _, view) = At(19, 30, 0);
        Assert.False(EntityFade.Sees(null, view, 19.5f, 30.5f, 1), "own first floor");
        var h = DemoTown.House(1);
        Assert.True(EntityFade.Sees(null, view, h.X + 1.5f, h.Y + 1.5f, h.Floors), "on the roof of a house behind");
    }

    [Fact]
    public void EntitiesBelowThePlayersLevelNeedTheirColumnInSight()
    {
        var (world, _, tiles) = Town.Build();
        var structure = new StructureMap();
        structure.Update(world, 19, 30, 1);
        var vision = new VisionField(tiles);
        vision.Update(world, 19.5f, 30.5f, 1, 2, 0, 1, null); // upstairs in house 7, facing +y (south)
        var view = new ViewCut();
        view.Update(structure, 19, 30, 1, vision);
        view.Step(1f, 0.2f);
        // North of house 7, on the street behind the player's back and behind the house's north wall.
        Assert.False(vision.CanSee(19, 23));
        Assert.False(EntityFade.Sees(vision, view, 19.5f, 23.5f, 0), "ground floor, column out of sight");
        // In the room below the player, under cells the player sees.
        Assert.True(vision.CanSee(20, 31));
        Assert.True(EntityFade.Sees(vision, view, 20.5f, 31.5f, 0), "ground floor, column in sight");
        Assert.False(EntityFade.Sees(vision, view, 20.5f, 31.5f, 2), "own storey above, hidden");
    }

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

    [Fact]
    public void TwoBuildingsSharingABoundsCornerKeepTheirOwnStateAcrossARelabel()
    {
        var tiles = TileRegistry.Parse(File.ReadAllText(Path.Combine(RepoRoot.SampleAssets, "defs", "tiles.json")), "tiles.json");
        var world = new WorldMap(new Flat(tiles.IdOf("grass_a")));
        for (var cy = -1; cy <= 1; cy++)
        {
            for (var cx = -1; cx <= 1; cx++)
                world.GetOrCreate(new ChunkCoord(cx, cy), out _);
        }

        // A: the 2x2 block 10..11 x 10..11. B: an L around it, x = 13 for y 10..13 and y = 13 for x 10..12. Both bounds start at (10, 10).
        var roof = tiles.IdOf("floor_wood");
        for (var y = 10; y <= 11; y++)
        {
            for (var x = 10; x <= 11; x++)
                world.SetTile(x, y, 1, roof);
        }

        for (var y = 10; y <= 13; y++)
            world.SetTile(13, y, 1, roof);
        for (var x = 10; x <= 12; x++)
            world.SetTile(x, 13, 1, roof);

        var structure = new StructureMap(tiles);
        structure.Update(world, 11, 7, 0);
        var a = structure.BuildingAt(10, 10);
        var b = structure.BuildingAt(13, 13);
        Assert.Equal((structure[a].MinX, structure[a].MinY), (structure[b].MinX, structure[b].MinY));
        var view = new ViewCut();
        view.Update(structure, 11, 7, 0); // B's column at (13, 11) covers the player, A does not
        view.Step(1f, 0.2f);
        Assert.True(view.IsCollapsed(b));
        Assert.False(view.IsCollapsed(a));
        Assert.Equal(0f, view.UpperAlpha(b));

        structure.Invalidate();
        structure.Update(world, 11, 7, 0);
        view.Update(structure, 11, 7, 0);
        Assert.Equal(0f, view.UpperAlpha(structure.BuildingAt(13, 13)));
        Assert.Equal(1f, view.UpperAlpha(structure.BuildingAt(10, 10)));
    }

    [Fact]
    public void PeekingIntoARoomFromOutsideCollapsesItsBuilding()
    {
        var (world, _, tiles) = Town.Build();
        var s = ViewScenarios.Get("peek");
        var structure = new StructureMap();
        structure.Update(world, s.X, s.Y, s.Level);
        var vision = new VisionField(tiles);
        vision.Update(world, s.X + 0.5f, s.Y + 0.5f, s.Level, s.Facing, Facing8.Dx(s.Facing), Facing8.Dy(s.Facing), null);
        var cut = new Cutaway(tiles);
        cut.PickRooms(world, structure, s.X, s.Y, s.Level, Facing8.Dx(s.Facing), Facing8.Dy(s.Facing), vision);
        var house = structure.BuildingAt(16, 30);
        Assert.Contains(cut.Rooms.ToArray(), r => structure.RoomBuilding(r) == house);

        var view = new ViewCut();
        view.Update(structure, s.X, s.Y, s.Level, vision);
        Assert.False(view.IsCollapsed(house), "without the cut rooms the house stands");
        view.Update(structure, s.X, s.Y, s.Level, vision, cut.Rooms);
        view.Step(1f, 0.2f);
        Assert.Equal(0, view.Own);
        Assert.True(view.IsCollapsed(house), "the room behind the window is cut: the house collapses");
        Assert.False(view.IsDrawn(16, 30, 1));
    }

    [Fact]
    public void ACollapseHidesTheUpperStoreysInTheSameFrameAsTheWalls()
    {
        var (world, _, _) = Town.Build();
        var structure = new StructureMap();
        var view = new ViewCut();
        structure.Update(world, 19, 30, 0);
        Assert.True(view.Update(structure, 19, 30, 0), "walking in collapses the house");
        var house = view.Own;
        Assert.Equal(0f, view.UpperAlpha(house)); // before any step: the cutaway cuts the walls this frame too
        Assert.False(view.IsDrawn(19, 30, 1));
        view.Step(1f / 120f, 0.2f);
        Assert.Equal(0f, view.UpperAlpha(house));

        structure.Update(world, 19, 36, 0);
        view.Update(structure, 19, 36, 0); // out in the street: the hold keeps it collapsed
        view.Step(1f, 0.2f);
        Assert.Equal(1f, view.UpperAlpha(structure.BuildingAt(19, 30))); // the hold ran out: back whole at once
    }

    [Fact]
    public void LeavingTheBuildingDuringTheStoreyFadeKeepsTheFade()
    {
        var (world, _, _) = Town.Build();
        var structure = new StructureMap();
        var view = new ViewCut();
        structure.Update(world, 19, 30, 1);
        view.Update(structure, 19, 30, 1);
        view.Step(1f, 0.2f);
        structure.Update(world, 19, 30, 0);
        view.Update(structure, 19, 30, 0); // down: the storey left fades out
        var house = view.Own;
        view.Step(0.1f, 0.2f);
        Assert.InRange(view.LevelAlpha(house, 1), 0.4f, 0.6f);

        structure.Update(world, 19, 33, 0);
        view.Update(structure, 19, 33, 0); // out of the door within the fade (another chunk: the map relabels)
        Assert.Equal(0, view.Own);
        house = structure.BuildingAt(19, 30);
        Assert.InRange(view.LevelAlpha(house, 1), 0.4f, 0.6f);
        view.Step(0.05f, 0.2f);
        Assert.InRange(view.LevelAlpha(house, 1), 0.15f, 0.35f);
    }

    [Fact]
    public void ChangingLevelFadesTheOwnBuildingsStoreyInsteadOfSwappingIt()
    {
        var (world, _, _) = Town.Build();
        var structure = new StructureMap();
        var view = new ViewCut();
        structure.Update(world, 19, 30, 0);
        view.Update(structure, 19, 30, 0);
        view.Step(1f, 0.2f);
        var own = view.Own;
        Assert.NotEqual(0, own);
        Assert.Equal(0f, view.LevelAlpha(own, 1)); // upstairs is hidden while downstairs

        structure.Update(world, 19, 30, 1);
        view.Update(structure, 19, 30, 1);
        own = view.Own;
        Assert.Equal(1, view.RevealLevel);
        Assert.Equal(0f, view.LevelAlpha(own, 1)); // the new storey fades in
        view.Step(0.1f, 0.2f);
        Assert.InRange(view.LevelAlpha(own, 1), 0.4f, 0.6f);
        view.Step(0.2f, 0.2f);
        Assert.Equal(-1, view.RevealLevel);
        Assert.Equal(1f, view.LevelAlpha(own, 1));

        structure.Update(world, 19, 30, 0);
        view.Update(structure, 19, 30, 0);
        own = view.Own;
        Assert.Equal(1f, view.LevelAlpha(own, 1)); // the storey left fades out
        view.Step(0.1f, 0.2f);
        Assert.InRange(view.LevelAlpha(own, 1), 0.4f, 0.6f);
        view.Step(1f, 0.2f);
        Assert.Equal(0f, view.LevelAlpha(own, 1));
    }
}
