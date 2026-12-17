using Isopixel.Core;
using Isopixel.Sim;
using Sample.Character.Tests.World;
using Isopixel.World;
using Isopixel.Modules.BuildingInteriors;
using Isopixel.Modules.CharacterVisibility;

namespace Sample.Character.Tests.Render;

public sealed class VisibilitySystemTests
{
    private static (WorldMap World, VisibilitySystem System, EntityStore Store, EntityId Player) Setup(int x, int y, int level, int facing)
    {
        var (world, _, tiles) = Town.Build();
        var store = new EntityStore(8);
        var player = TestDefs.Create(store, TestDefs.Person, x + 0.5f, y + 0.5f, level, 1f);
        store.Facing[player.Index] = (byte)facing;
        return (world, new VisibilitySystem(tiles, store.Capacity), store, player);
    }

    [Fact]
    public void PeekingThroughAWindowCollapsesTheHouseAndCutsItsWalls()
    {
        var s = ViewScenarios.Get("peek");
        var (world, system, store, player) = Setup(s.X, s.Y, s.Level, s.Facing);
        var view = system.Update(world, store, player, new VisibilityTuning(), 1f / 60f);
        var house = system.Structure.BuildingAt(16, 30);
        Assert.Equal(0, system.Room);
        Assert.True(view.IsCollapsed(house));
        Assert.True(system.Cutaway.IsCut(WallEdge.North, 15, 33), "the window's wall, its neighbours");
        Assert.True(system.Cutaway.IsCut(WallEdge.North, 21, 33), "the whole front of the collapsed house");
    }

    [Fact]
    public void ACollapsedHousesWallsRiseInTheSameFrameAsItsUpperStoreysReturn()
    {
        var s = ViewScenarios.Get("peek");
        var (world, system, store, player) = Setup(s.X, s.Y, s.Level, s.Facing);
        var tuning = new VisibilityTuning();
        var view = system.Update(world, store, player, tuning, 1f / 120f);
        var house = system.Structure.BuildingAt(16, 30);
        Assert.True(view.IsCollapsed(house));
        Assert.Equal(0f, view.UpperAlpha(house));
        Assert.True(system.Cutaway.HeightAt(WallEdge.North, 21, 33) < Cutaway.FULL);

        // Walk away from the window, facing away: the collapse ends after its hold.
        store.Y[player.Index] = s.Y + 8.5f;
        store.Facing[player.Index] = 2; // +y, away from the house
        for (var frame = 0; frame < 240; frame++)
        {
            view = system.Update(world, store, player, tuning, 1f / 120f);
            house = system.Structure.BuildingAt(16, 30);
            var storeys = view.UpperAlpha(house);
            var wall = system.Cutaway.HeightAt(WallEdge.North, 21, 33);
            Assert.True(storeys == 0f == (wall < Cutaway.FULL), $"frame {frame}: storeys {storeys}, wall {wall}");
        }

        Assert.Equal(1f, view.UpperAlpha(house));
    }

    [Fact]
    public void WithoutAPlayerEverythingIsOff()
    {
        var (world, system, store, player) = Setup(19, 30, 0, 1);
        var tuning = new VisibilityTuning();
        system.Update(world, store, player, tuning, 1f / 60f);
        Assert.True(system.Enabled && system.View.Enabled && system.Vision.Enabled && system.Room != 0);
        Assert.True(system.Cutaway.TargetCount > 0);
        store.Destroy(player);
        var view = system.Update(world, store, player, tuning, 1f);
        Assert.False(system.Enabled || view.Enabled || system.Vision.Enabled || system.Sight.Enabled);
        Assert.Equal(0, system.Cutaway.TargetCount);
        Assert.Equal(0, system.Cutaway.ActiveCount);
    }

    [Fact]
    public void WalkingThroughTheTownDoesNotAllocate()
    {
        var (world, system, store, player) = Setup(19, 34, 0, 6);
        var tuning = new VisibilityTuning();
        var i = player.Index;
        void Walk()
        {
            // Through house 7's door, up its west room, and back out, turning on the way.
            for (var step = 0; step < 120; step++)
            {
                var t = step < 60 ? step : 120 - step;
                store.X[i] = 19.5f - t * 0.05f;
                store.Y[i] = 34.5f - t * 0.08f;
                store.Facing[i] = (byte)(step / 15 % 8);
                system.Update(world, store, player, tuning, 1f / 60f);
            }
        }

        Walk();
        Assert.Equal(0, Allocations.Fewest(Walk));
    }
}
