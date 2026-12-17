using Isopixel.Core.Imaging;
using Isopixel.Render;
using Isopixel.World;
using Isopixel.Modules.BuildingInteriors;

namespace Isopixel.Tests.Modules.BuildingInteriors;

public sealed class CutawayTests
{
    private const string TILES = """
        { "schema": 1, "tiles": [
          { "name": "grass_a" },
          { "name": "floor_wood" },
          { "name": "wall_brick", "shape": "wall", "sprite": "n", "spriteWest": "w", "offsetY": -96, "layer": 2, "solid": true },
          { "name": "wall_door", "shape": "wall", "tags": ["door"], "sprite": "n", "spriteWest": "w", "offsetY": -96, "layer": 2 },
          { "name": "wall_post", "shape": "wall", "sprite": "p", "spriteWest": "p", "offsetY": -96, "layer": 2, "post": true }
        ] }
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

    /// <summary>
    /// House of cells x 10..17, y 10..13 on level 0, roofed on level 1. A partition on the west edge of x = 14 with a door at y = 12
    /// splits it into room A (10..13) and room B (14..17). South wall on the north edges of y = 14 with a door at x = 12, east wall on
    /// the west edges of x = 18, corner post on the north edge of (18, 14).
    /// </summary>
    private static (WorldMap World, TileRegistry Tiles) House() => House(TileRegistry.Parse(TILES, "tiles.json"));

    private static (WorldMap World, TileRegistry Tiles) House(TileRegistry tiles)
    {
        var world = new WorldMap(new Ground(tiles.IdOf("grass_a")));
        for (var y = -1; y <= 1; y++)
        {
            for (var x = -1; x <= 1; x++)
                world.GetOrCreate(new ChunkCoord(x, y), out _);
        }

        var brick = tiles.IdOf("wall_brick");
        var door = tiles.IdOf("wall_door");
        for (var x = 10; x <= 17; x++)
        {
            world.SetWall(x, 10, 0, WallEdge.North, brick);
            world.SetWall(x, 14, 0, WallEdge.North, x == 12 ? door : brick);
            for (var y = 10; y <= 13; y++)
                world.SetTile(x, y, 1, tiles.IdOf("floor_wood"));
        }

        for (var y = 10; y <= 13; y++)
        {
            world.SetWall(10, y, 0, WallEdge.West, brick);
            world.SetWall(18, y, 0, WallEdge.West, brick);
            world.SetWall(14, y, 0, WallEdge.West, y == 12 ? door : brick);
        }

        world.SetWall(18, 14, 0, WallEdge.North, tiles.IdOf("wall_post"));
        return (world, tiles);
    }

    private static (StructureMap Structure, Cutaway Cut) At(WorldMap world, TileRegistry tiles, int x, int y, int fx = 1, int fy = 1)
    {
        var structure = new StructureMap();
        structure.Update(world, x, y, 0);
        var cut = new Cutaway(tiles);
        cut.Update(world, structure, x, y, 0, fx, fy);
        return (structure, cut);
    }

    [Fact]
    public void FrontWallsOfTheRoomAreCutAndBackWallsStand()
    {
        var (world, tiles) = House();
        var (_, cut) = At(world, tiles, 11, 11, -1, -1); // room A, facing away from the partition door
        Assert.True(cut.IsCut(WallEdge.North, 11, 14), "south wall");
        Assert.True(cut.IsCut(WallEdge.North, 12, 14), "the door in the south wall");
        Assert.True(cut.IsCut(WallEdge.West, 14, 11), "partition, the room's east wall");
        Assert.True(cut.IsCut(WallEdge.West, 14, 12), "the door in the partition");
        Assert.False(cut.IsCut(WallEdge.North, 11, 10), "north wall is behind");
        Assert.False(cut.IsCut(WallEdge.West, 10, 11), "west wall is behind");
        Assert.False(cut.IsCut(WallEdge.West, 18, 11), "east wall of room B: B is not cut");
    }

    [Fact]
    public void AWallAcrossACorridorWithinTwoDiagonalsIsCut()
    {
        var (world, tiles) = House();
        var brick = tiles.IdOf("wall_brick");
        // A free-standing wall two diagonals south-east of room A's corner cell (13, 13), outside the house.
        world.SetWall(15, 16, 0, WallEdge.North, brick);
        world.SetWall(16, 17, 0, WallEdge.North, brick);
        var (_, cut) = At(world, tiles, 11, 11, -1, -1);
        Assert.True(cut.IsCut(WallEdge.North, 15, 16), "k = 2 behind it is (13, 13)");
        Assert.False(cut.IsCut(WallEdge.North, 16, 17), "three diagonals is too far");
    }

    [Fact]
    public void ThePostIsCutWithTheCornerWalls()
    {
        var (world, tiles) = House();
        var (_, cut) = At(world, tiles, 16, 11, -1, -1); // room B
        Assert.True(cut.IsCut(WallEdge.North, 18, 14), "corner post");
        Assert.True(cut.IsCut(WallEdge.West, 18, 13), "east wall");
        Assert.True(cut.IsCut(WallEdge.North, 17, 14), "south wall");
        Assert.False(cut.IsCut(WallEdge.North, 13, 14), "room A's south wall");
    }

    [Fact]
    public void LookingThroughAnOpenDoorAddsTheRoomAhead()
    {
        var (world, tiles) = House();
        // In room A at the partition door, facing east: room B is one step ahead through the door.
        var (_, cut) = At(world, tiles, 13, 12, 1, 0);
        Assert.Equal(2, cut.RoomCount);
        Assert.True(cut.IsCut(WallEdge.West, 18, 11), "room B's east wall");
        // Facing west the other room is behind the player.
        (_, cut) = At(world, tiles, 13, 12, -1, 0);
        Assert.Equal(1, cut.RoomCount);
        // Facing east through a solid wall does not add it.
        (_, cut) = At(world, tiles, 13, 10, 1, 0);
        Assert.Equal(1, cut.RoomCount);
    }

    [Fact]
    public void OutsideNothingIsCut()
    {
        var (world, tiles) = House();
        var (_, cut) = At(world, tiles, 25, 25);
        Assert.Equal(0, cut.TargetCount);
    }

    [Fact]
    public void TheStubDropsAtOnceAndRisesAtOnceAfterTheExit()
    {
        var (world, tiles) = House();
        var (structure, cut) = At(world, tiles, 11, 11, -1, -1);
        cut.Step();
        Assert.Equal(Cutaway.STUB, cut.HeightAt(WallEdge.North, 11, 14));

        structure.Update(world, 25, 25, 0);
        cut.Update(world, structure, 25, 25, 0, 1, 1);
        cut.Step();
        Assert.Equal(Cutaway.FULL, cut.HeightAt(WallEdge.North, 11, 14));
        Assert.Equal(0, cut.ActiveCount);
    }

    [Fact]
    public void ALevelChangeDoesNotCarryCutHeightsToTheNewLevel()
    {
        var (world, tiles) = House();
        // A wall upstairs on the same edge as room A's cut south wall.
        world.SetWall(11, 14, 1, WallEdge.North, tiles.IdOf("wall_brick"));
        var (structure, cut) = At(world, tiles, 11, 11, -1, -1);
        cut.Step();
        Assert.Equal(Cutaway.STUB, cut.HeightAt(WallEdge.North, 11, 14));

        structure.Update(world, 11, 11, 1);
        cut.Update(world, structure, 11, 11, 1, -1, -1);
        Assert.Equal(1, cut.Level);
        Assert.False(cut.IsCut(WallEdge.North, 11, 14), "nothing is cut upstairs (no room)");
        cut.Step();
        Assert.Equal(Cutaway.FULL, cut.HeightAt(WallEdge.North, 11, 14));
    }

    [Fact]
    public void MovingToTheNextRoomSwapsTheCutWallsAtOnce()
    {
        var (world, tiles) = House();
        var (structure, cut) = At(world, tiles, 11, 11, -1, -1);
        cut.Step();
        cut.Update(world, structure, 16, 11, 0, -1, -1);
        cut.Step();
        // Room A's south wall is whole again in the same frame room B's goes down. (17, 14): (16, 14) is off the corner of A's cell (13, 11).
        Assert.Equal(Cutaway.FULL, cut.HeightAt(WallEdge.North, 11, 14));
        Assert.Equal(Cutaway.STUB, cut.HeightAt(WallEdge.North, 17, 14));
    }

    [Fact]
    public void CollectCutsTheCopyAndLeavesTheCachedMeshWhole()
    {
        var (world, tiles) = House();
        var regions = new SpriteRegion[tiles.Count + 1];
        var west = new SpriteRegion[tiles.Count + 1];
        for (var i = 1; i <= tiles.Count; i++)
        {
            regions[i] = new SpriteRegion(i, 0, 0, 1, 1, 64, 128);
            west[i] = new SpriteRegion(100 + i, 0, 0, 1, 1, 64, 128);
        }

        var cache = new ChunkMeshCache(tiles, regions, west);
        var (_, cut) = At(world, tiles, 16, 11, -1, -1);
        cut.Step();
        var output = new SpriteInstance[10 * Chunk.AREA];

        var count = cache.Collect(world, output, -1e5f, -1e5f, 2e5f, 2e5f, 7, new CutawayWalls(cut), out _);
        var cutSprites = output.AsSpan(0, count).ToArray().Where(i => i.Cut != SpriteInstance.UNCUT).ToArray();
        // Room B: south wall 14..17 (4), east wall 10..13 (4), the post, and the partition is behind B (not cut).
        Assert.Equal(9, cutSprites.Length);
        Assert.All(cutSprites, i => Assert.Equal((uint)Cutaway.STUB, i.Cut & 0xFF));
        Assert.Single(cutSprites, i => SpriteInstance.CutSlot(i.Cut) == WallSlot.Post);
        Assert.Equal(4, cutSprites.Count(i => SpriteInstance.CutSlot(i.Cut) == WallSlot.West));

        var plain = cache.Collect(world, output, -1e5f, -1e5f, 2e5f, 2e5f, 7, out _);
        Assert.Equal(count, plain);
        Assert.All(output.AsSpan(0, plain).ToArray(), i => Assert.Equal(SpriteInstance.UNCUT, i.Cut));
    }

    [Theory]
    [InlineData("wall_brick_n.png", WallSlot.North, 29, 59)]
    [InlineData("wall_brick_w.png", WallSlot.West, 5, 35)]
    [InlineData("wall_post.png", WallSlot.Post, 29, 35)]
    public void TheCutBaseMatchesTheWallSprite(string file, WallSlot slot, int fromX, int toX)
    {
        var image = PngReader.Decode(File.ReadAllBytes(Path.Combine(RepoRoot.SampleAssets, "test", file)));
        for (var x = fromX; x < toX; x++)
        {
            var bottom = -1;
            for (var y = image.Height - 1; y >= 0 && bottom < 0; y--)
            {
                if (image.Pixels[(y * image.Width + x) * 4 + 3] >= 128)
                    bottom = y + 1; // lower edge of the lowest opaque pixel
            }

            Assert.True(bottom > 0, $"{file}: column {x} is empty");
            var expected = SpriteInstance.CutBase(slot, 32f, 96f, x + 0.5f);
            Assert.True(MathF.Abs(expected - bottom) <= 1f, $"{file}: column {x} base {bottom}, rule {expected:F2}");
        }
    }

    [Fact]
    public void ARoomsCutWindowSpansItsLeftAndRightCorners()
    {
        var (world, tiles) = House();
        var (_, cut) = At(world, tiles, 11, 11, -1, -1); // room A: x 10..13, y 10..13
        cut.Step();
        Assert.Equal(1, cut.WindowCount);
        Assert.Equal((-4 * Cutaway.HALF_TILE, 4 * Cutaway.HALF_TILE), cut.Window(0));
        // The south facade is cut on into room B's south wall up to the depth rule's last edge (16, 14); the cut rounds off against
        // the standing (17, 14) inside the window, and at the window's left end (the room's west corner).
        var south = cut.CutAt(WallSlot.North, 11, 14);
        Assert.Equal(Cutaway.STUB, south.Height);
        Assert.Equal(-4 * Cutaway.HALF_TILE, south.Left);
        Assert.Equal(3 * Cutaway.HALF_TILE, south.Right);
        // The partition (the room's east wall) ends in open lines both ways: the window alone bounds it.
        var partition = cut.CutAt(WallSlot.West, 14, 11);
        Assert.Equal(-4 * Cutaway.HALF_TILE, partition.Left);
        Assert.Equal(4 * Cutaway.HALF_TILE, partition.Right);
        Assert.Equal(WallCutState.Uncut, cut.CutAt(WallSlot.North, 11, 10));
    }

    [Fact]
    public void TwoCutRoomsSideBySideShareOneWindow()
    {
        var (world, tiles) = House();
        // At the partition door facing east: rooms A and B are both cut.
        var (_, cut) = At(world, tiles, 13, 12, 1, 0);
        cut.Step();
        Assert.Equal(1, cut.WindowCount);
        Assert.Equal((-4 * Cutaway.HALF_TILE, 8 * Cutaway.HALF_TILE), cut.Window(0));
        // The whole south facade is one run: no rounded notch where room A's south wall meets room B's.
        var a = cut.CutAt(WallSlot.North, 13, 14);
        var b = cut.CutAt(WallSlot.North, 14, 14);
        Assert.Equal(a.Left, b.Left);
        Assert.Equal(a.Right, b.Right);
        Assert.True(a.Right > 4 * Cutaway.HALF_TILE);
    }

    [Fact]
    public void ACutDoorWithAnOpeningStaysCutToTheFloorForItsOutline()
    {
        var json = TILES.Replace(
            "\"name\": \"wall_door\", \"shape\": \"wall\", \"tags\": [\"door\"], \"sprite\": \"n\", \"spriteWest\": \"w\", \"offsetY\": -96, \"layer\": 2 }",
            "\"name\": \"wall_door\", \"shape\": \"wall\", \"tags\": [\"door\"], \"sprite\": \"n\", \"spriteWest\": \"w\", \"offsetY\": -96, \"layer\": 2, \"opening\": { \"left\": 0.08, \"right\": 0.92, \"bottom\": 0, \"top\": 82 } }",
            StringComparison.Ordinal);
        var tiles = TileRegistry.Parse(json, "tiles.json");
        Assert.Equal(new WallOpening(0.08f, 0.92f, 0f, 82f), tiles[tiles.IdOf("wall_door")].Opening);
        var (world, _) = House(tiles);
        var regions = new SpriteRegion[tiles.Count + 1];
        for (var i = 1; i <= tiles.Count; i++)
            regions[i] = new SpriteRegion(i, 0, 0, 1, 1, 64, 128);
        var cache = new ChunkMeshCache(tiles, regions, regions);
        var (_, cut) = At(world, tiles, 11, 11, -1, -1);
        cut.Step();
        var output = new SpriteInstance[10 * Chunk.AREA];
        var count = cache.Collect(world, output, -1e5f, -1e5f, 2e5f, 2e5f, 7, new CutawayWalls(cut), out _);
        // Room A's door at (12, 14) lies inside A's window: cut to the floor, no cap (rim), its opening packed for the outline.
        var door = Assert.Single(output.AsSpan(0, count).ToArray(), s => s.Layer == tiles.IdOf("wall_door") && s.X + s.Width / 2f == (12 - 14) * Cutaway.HALF_TILE);
        Assert.Equal(0u, door.Cut & 0xFF);
        Assert.Equal(0u, door.Cut & (1u << 10));
        Assert.Equal(SpriteInstance.PackOpening(new WallOpening(0.08f, 0.92f, 0f, 82f)), door.Opening);
    }

    [Fact]
    public void ACutLineEndingAtAFreeCornerEndsTheCutThereInsideAMergedWindow()
    {
        var (world, tiles) = House();
        var (_, cut) = At(world, tiles, 13, 12, 1, 0); // rooms A and B: one window -4 .. 8 half tiles
        cut.Step();
        // The partition between A and B (west edges at x = 14) meets the uncut north facade at the point (14, 10), half tile 4: no cut
        // wall goes on from there, so the cut ends at that corner (it rounds off there) instead of running on to the
        // window's right end. At its south end it meets the cut south facade, so the cut turns that corner and the window bounds it.
        var partition = cut.CutAt(WallSlot.West, 14, 11);
        Assert.True(partition.Height < Cutaway.FULL);
        Assert.Equal(4 * Cutaway.HALF_TILE, partition.Right);
        Assert.Equal(-4 * Cutaway.HALF_TILE, partition.Left);
    }

    [Fact]
    public void ACollapsedBuildingIsCutInsideItsOwnWindow()
    {
        var (world, tiles) = House();
        var structure = new StructureMap();
        structure.Update(world, 25, 25, 0);
        var cut = new Cutaway(tiles);
        cut.Update(world, structure, 25, 25, 0, 1, 1);
        cut.AddBuilding(world, structure, structure.BuildingAt(11, 11));
        cut.Step();
        Assert.Equal(1, cut.WindowCount);
        // Padded by the corner radius: no rounded rise at the building's own corners, where every wall is down.
        var pad = Cutaway.CORNER_RADIUS + 1f;
        Assert.Equal((-4 * Cutaway.HALF_TILE - pad, 8 * Cutaway.HALF_TILE + pad), cut.Window(0));
        Assert.Equal(Cutaway.STUB, cut.CutAt(WallSlot.North, 11, 14).Height);
    }

    [Fact]
    public void CollectPacksTheWindowAndTheCornerRadius()
    {
        var (world, tiles) = House();
        var regions = new SpriteRegion[tiles.Count + 1];
        for (var i = 1; i <= tiles.Count; i++)
            regions[i] = new SpriteRegion(i, 0, 0, 1, 1, 64, 128);
        var cache = new ChunkMeshCache(tiles, regions, regions);
        var (_, cut) = At(world, tiles, 16, 11, -1, -1); // room B: window 0 .. 256
        cut.CornerRadius = 20f;
        cut.Step();
        var output = new SpriteInstance[10 * Chunk.AREA];
        var count = cache.Collect(world, output, -1e5f, -1e5f, 2e5f, 2e5f, 7, new CutawayWalls(cut), out _);
        var cutSprites = output.AsSpan(0, count).ToArray().Where(i => i.Cut != SpriteInstance.UNCUT).ToArray();
        Assert.NotEmpty(cutSprites);
        Assert.All(cutSprites, i =>
        {
            Assert.Equal(20u, SpriteInstance.CutRadius(i.Cut));
            var (left, right) = SpriteInstance.UnpackCutSpan(i.CutSpan, i.X + i.Width / 2f);
            Assert.Equal(0f, left);
            Assert.Equal(8 * Cutaway.HALF_TILE, right);
        });
    }

    [Fact]
    public void ABuildingPeekedIntoKeepsItsWallsButOneThatCoversDropsThem()
    {
        var (world, tiles) = House();
        var structure = new StructureMap();
        structure.Update(world, 25, 25, 0);
        var house = structure.BuildingAt(11, 11);
        var view = new ViewCut();
        // From outside, looking into room A through a window or a door: the house collapses (no upper storey above the opened room)
        // but keeps its walls; the cutaway opens room A alone.
        view.Update(structure, 25, 25, 0, null, [structure.RoomAt(11, 11)]);
        Assert.True(view.IsCollapsed(house));
        Assert.False(view.CutsWalls(house));
        // Standing just north-west of it, it covers the player: every wall goes down.
        view.Update(structure, 9, 9, 0);
        Assert.True(view.IsCollapsed(house));
        Assert.True(view.CutsWalls(house));
    }

    [Fact]
    public void ADoorAtTheWindowsEndIsCutToTheFloorAndOneInsideItGoes()
    {
        var (world, tiles) = House();
        // A door in room B's south wall right at the room's west corner (the window's left end, screen x 0).
        world.SetWall(14, 14, 0, WallEdge.North, tiles.IdOf("wall_door"));
        var regions = new SpriteRegion[tiles.Count + 1];
        for (var i = 1; i <= tiles.Count; i++)
            regions[i] = new SpriteRegion(i, 0, 0, 1, 1, 64, 128);
        var cache = new ChunkMeshCache(tiles, regions, regions);
        var (_, cut) = At(world, tiles, 16, 11, -1, -1);
        cut.Step();
        var output = new SpriteInstance[10 * Chunk.AREA];
        var count = cache.Collect(world, output, -1e5f, -1e5f, 2e5f, 2e5f, 7, new CutawayWalls(cut), out _);
        var sprites = output.AsSpan(0, count).ToArray();
        // Its jamb beside room A's standing south wall carries the rounded rise: drawn, with no stub.
        var door = Assert.Single(sprites, s => s.Layer == tiles.IdOf("wall_door") && s.X + s.Width / 2f == 0f);
        Assert.Equal(0u, door.Cut & 0xFF);
        Assert.Equal((uint)Cutaway.CORNER_RADIUS, SpriteInstance.CutRadius(door.Cut));

        // Room A's door at (12, 14) lies inside A's window: cut, it goes whole.
        (_, cut) = At(world, tiles, 11, 11, -1, -1);
        cut.Step();
        count = cache.Collect(world, output, -1e5f, -1e5f, 2e5f, 2e5f, 7, new CutawayWalls(cut), out _);
        Assert.DoesNotContain(output.AsSpan(0, count).ToArray(), s => s.Layer == tiles.IdOf("wall_door") && s.X + s.Width / 2f == (12 - 14) * Cutaway.HALF_TILE);
    }
}
