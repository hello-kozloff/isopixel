using Isopixel.Core;
using Isopixel.Sim;
using Sample.Character.Tests.World;

namespace Sample.Character.Tests.Sim;

/// <summary>How the player moves through the demo town: stairs, doors, facing and animation timing.</summary>
public sealed class LocomotionTests
{
    private static EntityId Spawn(EntitySimulation sim, float x, float y, int level = 0)
    {
        var id = sim.SpawnNear(EntityKind.Player, x, y, level, 0);
        Assert.False(id.IsNone);
        sim.SetRunning(id, true); // the distances below are for the running speed
        return id;
    }

    private static void Walk(EntitySimulation sim, EntityId id, float x, float y, int ticks)
    {
        sim.SetIntent(id, x, y);
        for (var i = 0; i < ticks; i++)
            sim.Tick();
    }

    [Fact]
    public void TheTourWalksThroughHouseSevenUpAndDownTheStairsWithoutGettingStuck()
    {
        var (_, sim, _) = Town.Build();
        var s = sim.Store;
        var id = Spawn(sim, DemoTown.TOUR_START_X + 0.5f, DemoTown.TOUR_START_Y + 0.5f);
        var walker = new WaypointWalker(DemoTown.Tour);
        var top = 0;
        var maxClimb = 0f;
        for (var tick = 0; tick < 60 * EntitySimulation.TICK_RATE && !walker.Done; tick++)
        {
            var (x, y) = walker.Steer(s.X[id.Index], s.Y[id.Index], EntitySimulation.TICK_SECONDS);
            sim.SetIntent(id, x, y);
            sim.Tick();
            top = Math.Max(top, s.Level[id.Index]);
            maxClimb = MathF.Max(maxClimb, MathF.Abs(s.Level[id.Index] + s.Lift[id.Index] - s.PrevHeight[id.Index]));
        }

        Assert.True(walker.Done, $"stopped at waypoint {walker.Next}");
        Assert.Empty(walker.Skipped);
        Assert.Equal(1, top);
        Assert.Equal(0, s.Level[id.Index]);
        // The height never jumps: at most one tick of walking up a one-cell flight (one level per tile).
        Assert.True(maxClimb <= EntitySimulation.RUN_SPEED * EntitySimulation.TICK_SECONDS + 1e-4f, $"height step {maxClimb}");
    }

    [Fact]
    public void AFlightIsEnteredAndLeftOnlyThroughItsEnds()
    {
        var (_, sim, _) = Town.Build();
        var s = sim.Store;
        // House 7: the flight over (15..17, 27) climbs +x; (15, 28) beside it is floor on level 0.
        var id = Spawn(sim, 15.5f, 28.5f);
        Walk(sim, id, 0f, -1f, EntitySimulation.TICK_RATE);
        Assert.True(s.Y[id.Index] >= 28f, "cannot step onto the flight from its side");
        Assert.Equal(0f, s.Lift[id.Index]);

        var on = Spawn(sim, 16.5f, 27.5f); // the middle cell: half way up
        Walk(sim, on, 0f, 1f, EntitySimulation.TICK_RATE);
        Assert.True(s.Y[on.Index] < 28f, "cannot step off the flight's side");
        Assert.Equal(0, s.Level[on.Index]);
        Assert.InRange(s.Lift[on.Index], 0.4f, 0.6f);
    }

    [Fact]
    public void FlightsLandOnAFloorCellSoEveryStoreyCanBeLeft()
    {
        var (_, sim, _) = Town.Build();
        var s = sim.Store;
        var id = Spawn(sim, 14.5f, 27.5f);
        Walk(sim, id, 1f, 0f, EntitySimulation.TICK_RATE * 6 / 5); // up the flight over (15..17, 27)
        Assert.Equal(1, s.Level[id.Index]);
        Walk(sim, id, 0f, 0f, 1);
        Assert.Equal(18, (int)MathF.Floor(s.X[id.Index]));
        Walk(sim, id, 0f, 1f, EntitySimulation.TICK_RATE);
        Assert.True(s.Y[id.Index] > 29f, "walks off the landing onto the first floor");
        Assert.Equal(1, s.Level[id.Index]);
        Assert.Equal(0f, s.Lift[id.Index]);
    }

    [Fact]
    public void TwoFlightsWithoutALandingCanBeWalkedUpAndDown()
    {
        var (world, sim, tiles) = Town.Build();
        var s = sim.Store;
        // On the street south of the town: a flight at (20, 37) to level 1 and right after it one at (21, 37) to level 2.
        world.SetTile(20, 37, 0, tiles.IdOf("stairs_px"));
        world.SetTile(21, 37, 1, tiles.IdOf("stairs_px"));
        world.SetTile(22, 37, 2, tiles.IdOf("floor_wood"));
        var id = Spawn(sim, 19.5f, 37.5f);
        Walk(sim, id, 1f, 0f, EntitySimulation.TICK_RATE);
        Assert.Equal(2, s.Level[id.Index]);
        Walk(sim, id, -1f, 0f, EntitySimulation.TICK_RATE);
        Assert.Equal(0, s.Level[id.Index]);
        Assert.True(s.X[id.Index] < 20f, "back at the foot");
    }

    [Fact]
    public void WalkingStraightAtADoorFrameSlidesIntoTheDoorway()
    {
        var (_, sim, _) = Town.Build();
        var s = sim.Store;
        // House 7's front door is the north edge of (19, 33); start 0.3 tiles off its middle and walk straight north (world -y).
        var id = Spawn(sim, 19.5f, 35.5f);
        s.X[id.Index] = s.PrevX[id.Index] = 19.8f;
        Walk(sim, id, 0f, -1f, 2 * EntitySimulation.TICK_RATE);
        Assert.True(s.Y[id.Index] < 32.5f, $"stuck at y {s.Y[id.Index]}");
    }

    [Fact]
    public void ALongWallStillStopsTheWalker()
    {
        var (_, sim, _) = Town.Build();
        var s = sim.Store;
        // The middle of house 7's west wall (x = 14) from outside: nothing to slide around within reach.
        var id = Spawn(sim, 12.5f, 29.5f);
        Walk(sim, id, 1f, 0f, EntitySimulation.TICK_RATE);
        Assert.True(s.X[id.Index] < 14f, "did not pass the wall");
        Assert.InRange(s.Y[id.Index], 29.4f, 29.6f);
    }

    [Fact]
    public void A45DegreeTurnCountsOnlyWhenHeldSoReleasingADiagonalKeepsItsFacing()
    {
        var (_, sim, _) = Town.Build();
        var s = sim.Store;
        var id = Spawn(sim, 20.5f, 37.5f);
        Walk(sim, id, 1f, 1f, 3);
        Assert.Equal(1, s.Facing[id.Index]); // +x +y
        Walk(sim, id, 1f, 0f, 2); // one key let go a little before the other
        Walk(sim, id, 0f, 0f, 3);
        Assert.Equal(1, s.Facing[id.Index]);

        Walk(sim, id, 1f, 0f, EntitySimulation.FACING_COMMIT_TICKS);
        Assert.Equal(0, s.Facing[id.Index]);
        Walk(sim, id, -1f, 0f, 1); // a reversal is immediate
        Assert.Equal(4, s.Facing[id.Index]);
    }

    [Fact]
    public void TheAnimationClockFollowsTheDistanceActuallyWalked()
    {
        var (_, sim, _) = Town.Build();
        var s = sim.Store;
        var id = Spawn(sim, 20.5f, 37.5f);
        sim.SetRunning(id, false);
        Walk(sim, id, 1f, 0f, EntitySimulation.TICK_RATE);
        var jog = sim.Store.Clip[id.Index];
        Assert.Equal(EntitySimulation.PLAYER_SPEED >= EntitySimulation.JOG_SPEED ? "person_jog" : "person_walk", Animations()[jog].Name);
        // Walking free: the clip runs at the walking speed over the clip's reference speed.
        Assert.Equal(EntitySimulation.PLAYER_SPEED / Animations()[jog].RefSpeed, s.AnimTime[id.Index], 1);

        // Diagonal into the long west wall of house 7: only the y part moves, so the same gait plays slower, at the slide's speed.
        var slider = Spawn(sim, 13.5f, 28.5f);
        Walk(sim, slider, 1f, 1f, EntitySimulation.TICK_RATE / 2);
        var before = s.AnimTime[slider.Index];
        var gait = s.Clip[slider.Index];
        Walk(sim, slider, 1f, 1f, EntitySimulation.TICK_RATE / 2);
        Assert.Equal(gait, s.Clip[slider.Index]);
        var clip = Animations()[s.Clip[slider.Index]];
        var slide = EntitySimulation.RUN_SPEED * 0.70710678f;
        Assert.Equal(0.5f * slide / clip.RefSpeed, s.AnimTime[slider.Index] - before, 2);
    }

    [Fact]
    public void AimingFacesTheCursorWhetherWalkingOrStanding()
    {
        var (_, sim, _) = Town.Build();
        var s = sim.Store;
        var id = Spawn(sim, 20.5f, 37.5f);
        sim.SetAim(id, true, -1f, 0f); // cursor toward world -x
        Walk(sim, id, 0f, 0f, 2);
        Assert.Equal(4, s.Facing[id.Index]);
        Walk(sim, id, 1f, 0f, 10); // walks backwards, still facing the cursor
        Assert.Equal(4, s.Facing[id.Index]);
        Assert.True(s.X[id.Index] > 20.5f);
        sim.SetAim(id, false);
        Walk(sim, id, 1f, 0f, 1);
        Assert.Equal(0, s.Facing[id.Index]);
    }

    [Fact]
    public void HeightIsInterpolatedBetweenTicks()
    {
        var (_, sim, _) = Town.Build();
        var s = sim.Store;
        var id = Spawn(sim, 14.5f, 27.5f);
        Walk(sim, id, 1f, 0f, 12);
        var previous = s.PrevHeight[id.Index];
        var current = s.Level[id.Index] + s.Lift[id.Index];
        Assert.True(current > previous, "climbing");
        Assert.Equal((previous + current) * 0.5f, s.RenderHeight(id.Index, 0.5f), 5);
        Assert.Equal(current, s.RenderHeight(id.Index, 1f), 5);
    }

    private static AnimationSet Animations() =>
        AnimationSet.Parse(File.ReadAllText(Path.Combine(RepoRoot.SampleAssets, "defs", "animations.json")), "animations.json", EntitySimulation.TICK_RATE);
}
