using Isopixel.World;
using Isopixel.Modules.FogOfWar;
using Isopixel.Modules.BuildingInteriors;
using Isopixel.Modules.CharacterVisibility;

namespace Isopixel.Tests.Modules.FogOfWar;

public sealed class SightWindowTests
{
    private const string TILES = """
        { "schema": 1, "tiles": [ { "name": "grass_a" }, { "name": "wall_brick", "shape": "wall", "sprite": "n", "spriteWest": "w", "solid": true } ] }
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
        var tiles = TileRegistry.Parse(TILES, "tiles.json");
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
            vision.Update(world, 3.25f + step * 0.5f, 2.25f + (step % 5), 0, facing, Isopixel.Sim.Facing8.Dx(facing), Isopixel.Sim.Facing8.Dy(facing), seen);
            window.Update(vision, seen);
            fresh.Build(vision, seen);
            Assert.Equal(fresh.OriginX, window.OriginX);
            Assert.True(fresh.Packed.SequenceEqual(window.Packed), $"step {step}");
        }

        Assert.Equal(SightWindow.VISIBLE, window.StateAt(vision.CenterX, vision.CenterY));
    }

    [Fact]
    public void TheWindowReachesTheScreenCornersAtZoomOne()
    {
        // Zoom 1 on 3200x1800: the corners are 53 cells from the player, roofs up to 3 levels higher 9 cells more.
        var tiles = TileRegistry.Parse(TILES, "tiles.json");
        var world = new WorldMap(new Ground(tiles.IdOf("grass_a")));
        var vision = new VisionField(tiles);
        var window = new SightWindow();
        for (var x = 0; x < 16; x++)
        {
            vision.Update(world, 300.5f + x, 300.5f + x, 0, 0, 1, 0, null);
            window.Build(vision, new SeenMemory());
            var west = vision.CenterX - window.OriginX;
            var east = window.OriginX + SightWindow.SIDE - 1 - vision.CenterX;
            Assert.InRange(Math.Min(west, east), 62, SightWindow.SIDE);
            Assert.InRange(Math.Min(vision.CenterY - window.OriginY, window.OriginY + SightWindow.SIDE - 1 - vision.CenterY), 62, SightWindow.SIDE);
        }
    }

    [Fact]
    public void ShadesSettleOnTheirStatesEverywhereAfterMovingAndShifting()
    {
        var tiles = TileRegistry.Parse(TILES, "tiles.json");
        var world = new WorldMap(new Ground(tiles.IdOf("grass_a")));
        for (var y = -2; y <= 2; y++)
        {
            for (var x = -2; x <= 2; x++)
                world.GetOrCreate(new ChunkCoord(x, y), out _);
        }

        var vision = new VisionField(tiles);
        var seen = new SeenMemory();
        var window = new SightWindow();
        // Walk 40 cells (the window's origin shifts twice), animating a frame per step, then let the shades settle.
        for (var step = 0; step < 80; step++)
        {
            var facing = step / 10 % 8;
            vision.Update(world, 3.25f + step * 0.5f, 2.25f + (step % 7), 0, facing, Isopixel.Sim.Facing8.Dx(facing), Isopixel.Sim.Facing8.Dy(facing), seen);
            window.Update(vision, seen);
            window.Animate(1f / 60f);
        }

        for (var i = 0; i < 60; i++)
            window.Animate(1f / 60f);
        for (var gy = 0; gy < SightWindow.SIDE; gy++)
        {
            for (var gx = 0; gx < SightWindow.SIDE; gx++)
            {
                var (x, y) = (window.OriginX + gx, window.OriginY + gy);
                var expected = window.StateAt(x, y) switch { SightWindow.VISIBLE => 255, SightWindow.SEEN => 128, _ => 0 };
                Assert.True(expected == window.ShadeAt(x, y), $"({x},{y}) state {window.StateAt(x, y)} shade {window.ShadeAt(x, y)}");
            }
        }
    }

    [Fact]
    public void AnLShapedBuildingShadesTheFacadeInItsNotchAsOne()
    {
        var tiles = TileRegistry.Parse(File.ReadAllText(Path.Combine(RepoRoot.SampleAssets, "defs", "tiles.json")), "tiles.json");
        var world = new WorldMap(new Flat(tiles.IdOf("grass_a")));
        for (var cy = -1; cy <= 1; cy++)
        {
            for (var cx = -1; cx <= 1; cx++)
                world.GetOrCreate(new ChunkCoord(cx, cy), out _);
        }

        // An L: x 20..27, y 20..23, plus x 20..23 for y 24..27. The notch's south facade stands on (24..27, 24).
        var roof = tiles.IdOf("floor_wood");
        for (var y = 20; y <= 27; y++)
        {
            for (var x = 20; x <= (y <= 23 ? 27 : 23); x++)
                world.SetTile(x, y, 1, roof);
        }

        // The player far off (out of the vision radius of the building) on the ground: only remembered cells are lit.
        var structure = new StructureMap(tiles);
        structure.Update(world, 55, 55, 0);
        var vision = new VisionField(tiles);
        vision.Update(world, 55.5f, 55.5f, 0, 0, 1, 0, null);
        var seen = new SeenMemory();
        seen.Mark(25, 24, 0); // one facade cell of the notch seen
        var sight = new SightWindow();
        sight.Update(vision, seen, structure);
        // Half 1 (other buildings): every cell of the notch's south facade takes the facade's brightest shade.
        var upper = sight.ShadePacked;
        Assert.Equal(128, sight.ShadeAt(25, 24));
        Assert.Equal(0, sight.ShadeAt(26, 24));
        for (var x = 24; x <= 27; x++)
            Assert.Equal(128, UpperShade(sight, upper, x, 24));
    }

    private static byte UpperShade(SightWindow sight, ReadOnlySpan<uint> packed, int x, int y)
    {
        var index = SightWindow.SIDE * SightWindow.SIDE + (y - sight.OriginY) * SightWindow.SIDE + (x - sight.OriginX);
        return (byte)(packed[index >> 2] >> ((index & 3) * 8));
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
    public void ARoofTakesTheBrightestShadeAroundItsBuilding()
    {
        var tiles = TileRegistry.Parse(TILES, "tiles.json");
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
        var east = Enumerable.Range(0, 8).First(f => Isopixel.Sim.Facing8.Dx(f) == 1 && Isopixel.Sim.Facing8.Dy(f) == 0);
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
