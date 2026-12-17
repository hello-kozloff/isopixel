using Isopixel.Sim;
using Sample.Character.Tests.World;
using Isopixel.World;
using Isopixel.Modules.BuildingInteriors;
using Isopixel.Modules.CharacterVisibility;

namespace Sample.Character.Tests.Render;

/// <summary>Stepping out of a house must not drop its walls, not even for the hold of a collapse (the back walls stay up).</summary>
public sealed class HouseExitTests
{
    [Fact]
    public void SteppingOutOfAnyDoorKeepsTheBackWallsUp()
    {
        var (town, _, tiles) = Town.Build();
        var lines = new List<string>();
        foreach (var (name, world) in new[] { ("town", town) })
            for (var y = -20; y < 90; y++)
                for (var x = -20; x < 90; x++)
                    foreach (var edge in new[] { WallEdge.North, WallEdge.West })
                    {
                        var t = world.GetWall(x, y, 0, edge);
                        if (t == TileRegistry.EMPTY || tiles[t].Solid || tiles[t].Post || tiles[t].Transparent) continue;
                        var (ax, ay, bx, by) = edge == WallEdge.North ? (x, y - 1, x, y) : (x - 1, y, x, y);
                        var s0 = new StructureMap(); s0.Update(world, ax, ay, 0);
                        var ina = s0.BuildingAt(ax, ay) != 0;
                        var inb = s0.BuildingAt(bx, by) != 0;
                        if (ina == inb) continue;
                        var (ix, iy, ox, oy) = ina ? (ax, ay, bx, by) : (bx, by, ax, ay);
                        var bad = new List<int>();
                        for (var facing = 0; facing < 8; facing++)
                        {
                            var store = new EntityStore(8);
                            var sys = new VisibilitySystem(tiles, store.Capacity);
                            var p = TestDefs.Create(store, TestDefs.Person, ix + 0.5f, iy + 0.5f, 0, 1f);
                            store.Facing[p.Index] = (byte)facing;
                            var tuning = new VisibilityTuning();
                            for (var f = 0; f < 30; f++) sys.Update(world, store, p, tuning, 1f / 60f);
                            var house = sys.Structure.BuildingAt(ix, iy);
                            var backCut = 0;
                            store.X[p.Index] = ox + 0.5f; store.Y[p.Index] = oy + 0.5f;
                            var frames = 0;
                            for (var f = 0; f < 120; f++)
                            {
                                sys.Update(world, store, p, tuning, 1f / 60f);
                                house = sys.Structure.BuildingAt(ix, iy);
                                var b = sys.Structure[house];
                                var any = false;
                                for (var xx = b.MinX; xx <= b.MaxX; xx++) if (sys.Cutaway.HeightAt(WallEdge.North, xx, b.MinY) < Cutaway.FULL) any = true;
                                if (any) { frames++; backCut = f; }
                            }
                            if (frames > 0) bad.Add(facing * 1000 + frames);
                        }
                        if (bad.Count > 0) lines.Add($"{name} door {edge} ({x},{y}) in ({ix},{iy}) out ({ox},{oy}): facing*1000+framesWithBackWallDown {string.Join(' ', bad)}");
                    }
        Assert.True(lines.Count == 0, string.Join("\n", lines));
    }
}
