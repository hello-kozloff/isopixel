using Game.Render;
using Game.World;

namespace Game.Tests.Render;

public sealed class SightWindowTests
{
    private const string TILES = """
        { "tiles": [ { "name": "grass_a" }, { "name": "wall_brick", "kind": "wall", "sprite": "n", "spriteWest": "w", "solid": true } ] }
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

    [Fact]
    public void IncrementalUpdatesMatchAFullRebuild()
    {
        var tiles = TileRegistry.Parse(TILES);
        var world = new WorldMap(new Ground(tiles.IdOf("grass_a")));
        for (var y = -2; y <= 2; y++)
        {
            for (var x = -2; x <= 2; x++)
                world.GetOrCreate(new ChunkCoord(x, y), out _);
        }

        for (var x = 0; x < 10; x++)
            world.SetWall(x, 5, 0, WallEdge.North, tiles.IdOf("wall_brick"));

        var vision = new VisionField(tiles);
        var seen = new SeenMemory();
        var window = new SightWindow();
        var fresh = new SightWindow();
        for (var step = 0; step < 40; step++)
        {
            var facing = step % 8;
            vision.Update(world, 3.25f + step * 0.5f, 2.25f + (step % 5), 0, facing, Game.Sim.Facing8.Dx(facing), Game.Sim.Facing8.Dy(facing), seen);
            window.Update(vision, seen);
            fresh.Build(vision, seen);
            Assert.Equal(fresh.OriginX, window.OriginX);
            Assert.True(fresh.Packed.SequenceEqual(window.Packed), $"step {step}");
        }

        Assert.Equal(SightWindow.VISIBLE, window.StateAt(vision.CenterX, vision.CenterY));
    }

    [Fact]
    public void ARoofTakesTheBrightestShadeAroundItsBuilding()
    {
        var tiles = TileRegistry.Parse(TILES);
        var world = new WorldMap(new Ground(tiles.IdOf("grass_a")));
        for (var y = -2; y <= 2; y++)
        {
            for (var x = -2; x <= 2; x++)
                world.GetOrCreate(new ChunkCoord(x, y), out _);
        }

        // A closed 4x4 house at x 20..23, y 4..7 with a roof on level 1: its inside is never in sight from the street.
        var wall = tiles.IdOf("wall_brick");
        for (var i = 0; i < 4; i++)
        {
            world.SetWall(20 + i, 4, 0, WallEdge.North, wall);
            world.SetWall(20 + i, 8, 0, WallEdge.North, wall);
            world.SetWall(20, 4 + i, 0, WallEdge.West, wall);
            world.SetWall(24, 4 + i, 0, WallEdge.West, wall);
            for (var j = 0; j < 4; j++)
                world.SetTile(20 + i, 4 + j, 1, tiles.IdOf("grass_a"));
        }

        var structure = new StructureMap();
        structure.Update(world, 15, 5, 0);
        var east = Enumerable.Range(0, 8).First(f => Game.Sim.Facing8.Dx(f) == 1 && Game.Sim.Facing8.Dy(f) == 0);
        var vision = new VisionField(tiles);
        var seen = new SeenMemory();
        vision.Update(world, 15.5f, 5.5f, 0, east, 1, 0, seen);
        var window = new SightWindow();
        window.Update(vision, seen, structure);

        Assert.Equal(SightWindow.VISIBLE, window.StateAt(19, 5));
        Assert.Equal(SightWindow.UNSEEN, window.StateAt(21, 5));
        Assert.Equal(0, Shade(window, 21, 5, 0));
        Assert.Equal(255, Shade(window, 21, 5, 1));
        Assert.Equal(Shade(window, 10, 20, 0), Shade(window, 10, 20, 1)); // not by a building: both halves agree
        // The south side: its cells share the brightest shade along it (the facade is shaded as one).
        var south = Enumerable.Range(20, 4).Max(x => Shade(window, x, 8, 0));
        Assert.All(Enumerable.Range(20, 4), x => Assert.Equal(south, Shade(window, x, 8, 1)));
    }

    private static int Shade(SightWindow window, int x, int y, int half)
    {
        var index = half * SightWindow.SIDE * SightWindow.SIDE + (y - window.OriginY) * SightWindow.SIDE + (x - window.OriginX);
        return (int)(window.ShadePacked[index >> 2] >> ((index & 3) * 8)) & 255;
    }
}
