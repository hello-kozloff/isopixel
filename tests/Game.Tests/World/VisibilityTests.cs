using Game.Render;
using Game.Sim;
using Game.World;

namespace Game.Tests.World;

public sealed class VisibilityTests
{
    private const string TILES = """
        { "tiles": [
          { "name": "grass_a" },
          { "name": "floor_wood" },
          { "name": "wall_brick", "kind": "wall", "sprite": "n", "spriteWest": "w", "offsetY": -96, "layer": 2, "solid": true },
          { "name": "wall_door", "kind": "wall", "sprite": "n", "spriteWest": "w", "offsetY": -96, "layer": 2 }
        ] }
        """;

    private const string ANIMS = """
        { "clips": [ { "name": "person_idle", "fps": 1, "frames": ["a"] }, { "name": "person_walk", "fps": 5, "frames": ["a"] } ] }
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

    /// <summary>Room of cells x 10..14, y 10..13 on level 0, roofed on level 1, door in the south wall at x = 12.</summary>
    private static (WorldMap World, TileRegistry Tiles) House()
    {
        var tiles = TileRegistry.Parse(TILES);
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
            world.SetWall(x, 14, 0, WallEdge.North, x == 12 ? tiles.IdOf("wall_door") : brick);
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

    [Fact]
    public void RoomIsTheRoofedCellsInsideTheWalls()
    {
        var (world, _) = House();
        var room = new Visibility();
        room.Update(world, 12, 11, 0);

        Assert.True(room.Inside);
        Assert.Equal(20, room.CellCount);
        Assert.Equal((10, 10, 14, 13), (room.MinX, room.MinY, room.MaxX, room.MaxY));
        Assert.True(room.Contains(10, 10) && room.Contains(14, 13));
        Assert.False(room.Contains(9, 10));
        Assert.False(room.Contains(12, 14));
        Assert.False(room.Contains(15, 11));
    }

    [Fact]
    public void OnlyWallsTowardTheCameraAreFront()
    {
        var (world, _) = House();
        var room = new Visibility();
        room.Update(world, 12, 11, 0);

        Assert.True(room.IsFrontWall(WallEdge.North, 11, 14, 0), "south wall");
        Assert.True(room.IsFrontWall(WallEdge.North, 12, 14, 0), "the door in the south wall");
        Assert.True(room.IsFrontWall(WallEdge.West, 15, 11, 0), "east wall");
        Assert.True(room.IsFrontWall(WallEdge.North, 15, 14, 0), "corner post past the east wall");
        Assert.False(room.IsFrontWall(WallEdge.North, 16, 14, 0), "beyond the corner");
        Assert.False(room.IsFrontWall(WallEdge.North, 11, 10, 0), "north wall is behind the player");
        Assert.False(room.IsFrontWall(WallEdge.West, 10, 11, 0), "west wall is behind the player");
        Assert.False(room.IsFrontWall(WallEdge.North, 11, 14, 1), "other level");
        Assert.False(room.IsFrontWall(WallEdge.North, 30, 14, 0), "not next to the room");
    }

    [Fact]
    public void InsideSeesOnlyItsRoomAndOutsideSeesNothingUnderRoofs()
    {
        var (world, _) = House();
        var room = new Visibility();
        room.Update(world, 12, 11, 0);
        Assert.True(room.CanSee(13, 12, 0));
        Assert.True(room.CanSee(20, 20, 0), "open air");

        room.Update(world, 20, 20, 0);
        Assert.False(room.Inside);
        Assert.True(room.CanSee(20, 21, 0));
        Assert.False(room.CanSee(13, 12, 0), "inside a house, seen from outside");

        room.Disable();
        Assert.True(room.CanSee(13, 12, 0), "free camera sees everything");
    }

    [Fact]
    public void ARoomWithOutsideCellsBeyondAnOpenWallStaysARoomWithoutThem()
    {
        var (world, _) = House();
        world.SetWall(13, 10, 0, WallEdge.North, TileRegistry.EMPTY);
        var room = new Visibility();
        room.Update(world, 12, 11, 0);
        Assert.True(room.Inside);
        Assert.Equal(20, room.CellCount);
        Assert.False(room.Contains(13, 9));
    }

    [Fact]
    public void ALargeRoofedHallIsOneRoomWithoutARadiusLimit()
    {
        var (world, tiles) = House();
        for (var x = 0; x < 31; x++)
        {
            for (var y = 0; y < 31; y++)
                world.SetTile(x, y, 1, tiles.IdOf("floor_wood"));
        }

        var room = new Visibility();
        room.Update(world, 5, 5, 0);
        Assert.True(room.Inside);
        Assert.True(room.Enabled);
        Assert.Equal(31 * 31 - 20, room.CellCount); // everything under the roof except the walled 5x4 room
        Assert.True(room.CanSee(28, 28, 0), "far corner of the same hall");
        Assert.False(room.CanSee(12, 11, 0), "the walled room inside the hall");
    }

    [Fact]
    public void FadeEasesInAndOutAndTheRoomOutlivesTheExit()
    {
        var (world, _) = House();
        var room = new Visibility();
        room.Update(world, 12, 11, 0);
        room.Step(0.1f);
        Assert.InRange(room.Fade, 0.4f, 0.6f);
        room.Step(0.5f);
        Assert.Equal(1f, room.Fade);

        room.Update(world, 20, 20, 0);
        room.Step(0.1f);
        Assert.True(room.HasRoom, "still fading out");
        Assert.InRange(room.Fade, 0.4f, 0.6f);
        room.Step(0.5f);
        Assert.Equal(0f, room.Fade);
        Assert.False(room.HasRoom);
    }

    [Fact]
    public void MeshCollectionFadesOnlyTheFrontWalls()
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
        var room = new Visibility();
        room.Update(world, 12, 11, 0);
        room.Step(1f);
        var output = new SpriteInstance[10 * Chunk.AREA];

        var plain = cache.Collect(world, output, -1e5f, -1e5f, 2e5f, 2e5f, 7, out _);
        Assert.All(output.AsSpan(0, plain).ToArray(), i => Assert.Equal(SpriteInstance.WHITE, i.Tint));

        var count = cache.Collect(world, output, -1e5f, -1e5f, 2e5f, 2e5f, 7, room, out _);
        Assert.Equal(plain, count);
        var faded = output.AsSpan(0, count).ToArray().Where(i => i.Tint != SpriteInstance.WHITE).ToArray();
        // South wall: 5 cells (one is the door), east wall: 4 cells.
        Assert.Equal(9, faded.Length);
        Assert.All(faded, i => Assert.Equal(ChunkMeshCache.CUT_ALPHA, (byte)(i.Tint >> 24)));

        // Same floor and roof sprites are untouched.
        var floors = output.AsSpan(0, count).ToArray().Count(i => i.Layer == tiles.IdOf("floor_wood") && i.Tint != SpriteInstance.WHITE);
        Assert.Equal(0, floors);
    }

    [Fact]
    public void EntityBuilderSkipsWhatThePlayerCannotSee()
    {
        var (world, tiles) = House();
        var sim = new EntitySimulation(world, tiles, AnimationSet.Parse(ANIMS, EntitySimulation.TICK_RATE), new EntityStore(8), 1);
        sim.SpawnNear(EntityKind.Player, 12.5f, 11.5f, 0);
        sim.SpawnNear(EntityKind.Player, 20.5f, 20.5f, 0);
        var region = new SpriteRegion(0, 0, 0, 1, 1, 16, 40);
        var builder = new EntitySpriteBuilder(sim.Store, AnimationSet.Parse(ANIMS, EntitySimulation.TICK_RATE), [[region], [region]]);
        var output = new SpriteInstance[4];
        Assert.Equal(2, builder.Build(output, 1f, -1e5f, -1e5f, 2e5f, 2e5f, 7, out _));

        var room = new Visibility();
        room.Update(world, 20, 20, 0);
        Assert.Equal(1, builder.Build(output, 1f, -1e5f, -1e5f, 2e5f, 2e5f, 7, room, out _));
        room.Update(world, 12, 11, 0);
        Assert.Equal(2, builder.Build(output, 1f, -1e5f, -1e5f, 2e5f, 2e5f, 7, room, out _));
    }
}
