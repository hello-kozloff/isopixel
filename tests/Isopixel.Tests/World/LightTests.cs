using Isopixel.Render;
using Isopixel.World;

namespace Isopixel.Tests.World;

public sealed class LightTests
{
    private const string TILES = """
        { "schema": 1, "tiles": [
          { "name": "grass_a" },
          { "name": "floor_wood" },
          { "name": "wall_brick", "shape": "wall", "sprite": "n", "spriteWest": "w", "offsetY": -96, "layer": 2, "solid": true },
          { "name": "wall_door", "shape": "wall", "tags": ["door"], "sprite": "n", "spriteWest": "w", "offsetY": -96, "layer": 2 }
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

    /// <summary>Closed room x 10..14, y 10..13 on level 0 with a roof on level 1; the south wall at x = 12 is the given wall.</summary>
    private static (WorldMap World, TileRegistry Tiles) Room(string southWall)
    {
        var tiles = TileRegistry.Parse(TILES, "tiles.json");
        var world = new WorldMap(new Ground(tiles.IdOf("grass_a")));
        world.GetOrCreate(new ChunkCoord(0, 0), out _);
        var brick = tiles.IdOf("wall_brick");
        for (var x = 10; x <= 14; x++)
        {
            world.SetWall(x, 10, 0, WallEdge.North, brick);
            world.SetWall(x, 14, 0, WallEdge.North, x == 12 ? tiles.IdOf(southWall) : brick);
            for (var y = 10; y <= 13; y++)
                world.SetTile(x, y, 1, tiles.IdOf("floor_wood"));
        }

        for (var y = 10; y <= 13; y++)
        {
            world.SetWall(10, y, 0, WallEdge.West, brick);
            world.SetWall(15, y, 0, WallEdge.West, brick);
        }

        world.GetOrCreate(new ChunkCoord(0, 0), out _).AddLight(new LightSource(12, 11, 0, 255, 200, 100, 8));
        return (world, tiles);
    }

    private static uint At(uint[] lamp, int x, int y, int level) => lamp[Chunk.Index(x, y, level)];

    [Fact]
    public void SunIsWhiteAtNoonDarkBlueAtMidnightAndWraps()
    {
        Assert.Equal((1f, 1f, 1f), DayCycle.Sun(12f));
        var (r, g, b) = DayCycle.Sun(0f);
        Assert.True(r < 0.2f && g < 0.2f && b > r);
        Assert.Equal(DayCycle.Sun(3f), DayCycle.Sun(27f));
        Assert.Equal(DayCycle.Sun(0f), DayCycle.Sun(24f));
        var noon = DayCycle.Sun(12f);
        var dusk = DayCycle.Sun(19f);
        Assert.True(dusk.R > dusk.B, "warm at dusk");
        Assert.True(dusk.G < noon.G);
    }

    [Fact]
    public void LampLightsItsRoomAndAClosedWallStopsIt()
    {
        var (world, tiles) = Room("wall_brick");
        var field = new LightField(tiles);
        var lamp = new uint[Chunk.VOLUME];
        Assert.True(field.Compute(world, world.GetOrCreate(new ChunkCoord(0, 0), out _), lamp));

        Assert.NotEqual(0u, At(lamp, 12, 11, 0));
        Assert.NotEqual(0u, At(lamp, 14, 13, 0));
        Assert.Equal(0u, At(lamp, 16, 11, 0));
        Assert.Equal(0u, At(lamp, 12, 15, 0));
        Assert.Equal(0u, At(lamp, 12, 11, 1));
        Assert.True(At(lamp, 12, 11, 0) > At(lamp, 14, 13, 0), "brighter at the source");
    }

    [Fact]
    public void DoorwayLetsLightOutOfTheRoom()
    {
        var (world, tiles) = Room("wall_door");
        var field = new LightField(tiles);
        var lamp = new uint[Chunk.VOLUME];
        field.Compute(world, world.GetOrCreate(new ChunkCoord(0, 0), out _), lamp);
        Assert.NotEqual(0u, At(lamp, 12, 15, 0));
    }

    [Fact]
    public void StampChangesWhenALightIsAddedOrRemoved()
    {
        var (world, _) = Room("wall_brick");
        var coord = new ChunkCoord(0, 0);
        var before = LightField.Stamp(world, coord, out var any);
        Assert.True(any);
        Assert.True(world.ToggleLight(20, 20, 0, 255, 255, 255, 5));
        Assert.NotEqual(before, LightField.Stamp(world, coord, out _));
        Assert.False(world.ToggleLight(20, 20, 0, 255, 255, 255, 5), "second toggle removes it");

        var far = LightField.Stamp(world, new ChunkCoord(5, 5), out var farAny);
        Assert.False(farAny);
        Assert.NotEqual(before, far);
    }

    [Fact]
    public void MeshInstancesCarrySkyAndLampLight()
    {
        var (world, tiles) = Room("wall_brick");
        var regions = new SpriteRegion[tiles.Count + 1];
        var west = new SpriteRegion[tiles.Count + 1];
        for (var i = 1; i <= tiles.Count; i++)
        {
            regions[i] = new SpriteRegion(i, 0, 0, 1, 1, 64, 128);
            west[i] = new SpriteRegion(100 + i, 0, 0, 1, 1, 64, 128);
        }

        var cache = new ChunkMeshCache(tiles, regions, west);
        var output = new SpriteInstance[Chunk.AREA * 3];
        var count = cache.Collect(world, output, -1e5f, -1e5f, 2e5f, 2e5f, 7, out _);
        var all = output.AsSpan(0, count).ToArray();

        var inside = all.First(i => Math.Abs(i.X - (Isopixel.Core.Iso.IsoProjection.ToScreen(12, 11, 0).X - 32f)) < 1e-3f && Math.Abs(i.Y - Isopixel.Core.Iso.IsoProjection.ToScreen(12, 11, 0).Y) < 1e-3f);
        Assert.Equal(SpriteInstance.LIT, inside.Flags & 0xFFu);
        Assert.NotEqual(0u, inside.Flags >> 8);

        var outside = all.First(i => Math.Abs(i.X - (Isopixel.Core.Iso.IsoProjection.ToScreen(25, 25, 0).X - 32f)) < 1e-3f && Math.Abs(i.Y - Isopixel.Core.Iso.IsoProjection.ToScreen(25, 25, 0).Y) < 1e-3f);
        Assert.Equal(SpriteInstance.LIT | 127u, outside.Flags & 0xFFu);
        Assert.Equal(0u, outside.Flags >> 8);

        // A new lamp rebuilds the mesh.
        var rebuilds = cache.TotalRebuilds;
        world.ToggleLight(25, 25, 0, 255, 0, 0, 4);
        cache.Collect(world, output, -1e5f, -1e5f, 2e5f, 2e5f, 7, out _);
        Assert.True(cache.TotalRebuilds > rebuilds);
    }

    [Fact]
    public void EntityLightDarkensAtNightAndLampsBrightenIt()
    {
        var (world, _) = Room("wall_brick");
        var light = new EntityLight(world) { Sun = SceneLight.AtHour(0f) };
        var dark = light.ModelTint(25.5f, 25.5f, 0);
        var lit = light.ModelTint(12.5f, 11.5f, 0);
        Assert.True((lit & 0xFF) > (dark & 0xFF), "lamp adds red");
        Assert.True((dark & 0xFF) < 128, "night is dark");

        light.Sun = SceneLight.AtHour(12f);
        Assert.Equal(0xFFFFFFFFu, light.ModelTint(25.5f, 25.5f, 0));
    }
}
