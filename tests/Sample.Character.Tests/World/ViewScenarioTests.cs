using Isopixel.World;

namespace Sample.Character.Tests.World;

public sealed class ViewScenarioTests
{
    [Fact]
    public void EveryScenarioStandsOnAStandableCell()
    {
        var (_, sim, _) = Town.Build();
        Assert.Equal(7, ViewScenarios.All.Length);
        foreach (var s in ViewScenarios.All)
        {
            Assert.True(sim.Standable(s.X, s.Y, s.Level), s.Name + " is not standable");
            Assert.False(sim.IsBlocked(s.X + 0.5f, s.Y + 0.5f, s.Level), s.Name + " is blocked");
            Assert.InRange(s.Facing, 0, 7);
            Assert.Same(s, ViewScenarios.Get(s.Name));
        }
    }

    [Fact]
    public void ScenariosAreInsideTheHousesTheyNameOrOutsideThem()
    {
        var (world, _, tiles) = Town.Build();
        Assert.True(world.HasCeiling(19, 30, 0), "inside: under the roof of house 7");
        Assert.True(world.HasCeiling(19, 30, 1), "upper: under the roof of house 7");
        Assert.False(world.HasCeiling(30, 12, 0), "behind4: on the street");
        Assert.False(world.HasCeiling(20, 24, 0), "street");
        Assert.False(world.HasCeiling(19, 33, 0), "doorway: just outside the door");
        Assert.Equal(tiles.IdOf("wall_door"), world.GetWall(19, 33, 0, WallEdge.North));
        Assert.Equal((19, 33), (DemoTown.House(7).DoorX, DemoTown.House(7).Y + DemoTown.House(7).Depth));
        Assert.False(world.HasCeiling(16, 33, 0), "peek: outside house 7");
        Assert.Equal(tiles.IdOf("wall_window"), world.GetWall(16, 33, 0, WallEdge.North));
        Assert.Throws<ArgumentException>(() => ViewScenarios.Get("nowhere"));
    }

}
