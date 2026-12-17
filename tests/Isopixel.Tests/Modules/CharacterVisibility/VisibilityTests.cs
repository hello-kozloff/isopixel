using Isopixel.Render;
using Isopixel.Sim;
using Isopixel.World;
using Isopixel.Modules.BuildingInteriors;
using Isopixel.Modules.CharacterVisibility;

namespace Isopixel.Tests.Modules.CharacterVisibility;

public sealed class VisibilityTests
{
    private const string TILES = """
        { "schema": 1, "tiles": [
          { "name": "grass_a" },
          { "name": "floor_wood" },
          { "name": "wall_brick", "shape": "wall", "sprite": "n", "spriteWest": "w", "offsetY": -96, "layer": 2, "solid": true },
          { "name": "wall_door", "shape": "wall", "tags": ["door"], "sprite": "n", "spriteWest": "w", "offsetY": -96, "layer": 2 }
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

    /// <summary>Room of cells x 10..14, y 10..13 on level 0, roofed on level 1, door in the south wall at x = 12.</summary>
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
        var map = new StructureMap();
        map.Update(world, 12, 11, 0);
        var room = map.RoomAt(12, 11);

        Assert.NotEqual(0, room);
        Assert.Equal(20, map.RoomSize(room));
        Assert.Equal((10, 10, 14, 13), map.RoomBounds(room));
        Assert.True(map.RoomAt(10, 10) == room && map.RoomAt(14, 13) == room);
        Assert.NotEqual(room, map.RoomAt(9, 10));
        Assert.NotEqual(room, map.RoomAt(12, 14));
        Assert.NotEqual(room, map.RoomAt(15, 11));
    }

    [Fact]
    public void ARoomWithOutsideCellsBeyondAnOpenWallStaysARoomWithoutThem()
    {
        var (world, _) = House();
        world.SetWall(13, 10, 0, WallEdge.North, TileRegistry.EMPTY);
        var map = new StructureMap();
        map.Update(world, 12, 11, 0);
        var room = map.RoomAt(12, 11);
        Assert.NotEqual(0, room);
        Assert.Equal(20, map.RoomSize(room));
        Assert.NotEqual(room, map.RoomAt(13, 9));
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

        var map = new StructureMap();
        map.Update(world, 5, 5, 0);
        var room = map.RoomAt(5, 5);
        Assert.NotEqual(0, room);
        Assert.Equal(31 * 31 - 20, map.RoomSize(room)); // everything under the roof except the walled 5x4 room
        Assert.True(map.RoomAt(28, 28) == room, "far corner of the same hall");
        Assert.False(map.RoomAt(12, 11) == room, "the walled room inside the hall");
    }

    [Fact]
    public void EntityBuilderSkipsWhatThePlayerCannotSeeAfterTheFade()
    {
        var (world, tiles) = House();
        var sim = new EntitySimulation(world, tiles, TestDefs.Registry, AnimationSet.Parse(ANIMS, "animations.json", EntitySimulation.TICK_RATE), new EntityStore(8), 1);
        var player = sim.SpawnNear(TestDefs.Person, 12.5f, 11.5f, 0);
        sim.SpawnNear(TestDefs.Person, 20.5f, 20.5f, 0);
        var region = new SpriteRegion(0, 0, 0, 1, 1, 16, 40);
        var builder = new EntitySpriteBuilder(sim.Store, TestDefs.Registry, AnimationSet.Parse(ANIMS, "animations.json", EntitySimulation.TICK_RATE), [[region], [region]]);
        var output = new SpriteInstance[4];
        Assert.Equal(2, builder.Build(output, 1f, -1e5f, -1e5f, 2e5f, 2e5f, 7, out _));

        // Inside the walled room the other one (outside, behind walls) is out of sight: it fades to nothing in 0.3 s.
        var vision = new VisionField(tiles);
        vision.Update(world, 12.5f, 11.5f, 0, 1, 1, 1, null);
        var fade = new EntityFade(8);
        fade.ShowAll();
        fade.Update(sim.Store, player, vision, null, 0.15f);
        Assert.Equal(2, builder.Build(output, 1f, -1e5f, -1e5f, 2e5f, 2e5f, 7, fade.Values, null, out _));
        Assert.InRange(output[1].Tint >> 24, 1u, 254u);
        fade.Update(sim.Store, player, vision, null, 0.15f);
        Assert.Equal(1, builder.Build(output, 1f, -1e5f, -1e5f, 2e5f, 2e5f, 7, fade.Values, null, out _));
    }
}
