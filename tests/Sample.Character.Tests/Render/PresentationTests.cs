using Isopixel.Render;
using Isopixel.Sim;
using Sample.Character.Tests.World;
using Isopixel.Modules.FogOfWar;
using Isopixel.Modules.BuildingInteriors;
using Isopixel.Modules.CharacterVisibility;

namespace Sample.Character.Tests.Render;

/// <summary>Smoothing that only the renderer sees: turning, clip cross-fades and line-of-sight shades.</summary>
public sealed class PresentationTests
{
    private const float FRAME = 1f / 120f;

    [Fact]
    public void AReversalTurnsTheModelOverAQuarterSecond()
    {
        var store = new EntityStore(4);
        var id = TestDefs.Create(store, TestDefs.Person, 5.5f, 5.5f, 0, 1f);
        store.Facing[id.Index] = 0;
        var pose = new EntityPose(TestDefs.Registry, store.Capacity);
        pose.Step(store, FRAME);
        Assert.Equal(0f, pose.Yaw(id.Index));

        store.Facing[id.Index] = 4; // 180 degrees
        var frames = 0;
        while (MathF.Abs(MathF.Abs(pose.Yaw(id.Index)) - MathF.PI) > 1e-4f && frames < 1000)
        {
            pose.Step(store, FRAME);
            frames++;
            if (frames == 15)
                Assert.InRange(MathF.Abs(pose.Yaw(id.Index)), 1.4f, 1.75f); // about 90 degrees after 0.125 s
        }

        Assert.InRange(frames * FRAME, 0.24f, 0.27f);
    }

    [Fact]
    public void AClipChangeCrossFadesFromTheLastDrawnPose()
    {
        var store = new EntityStore(4);
        var id = TestDefs.Create(store, TestDefs.Person, 5.5f, 5.5f, 0, 1f);
        var pose = new EntityPose(TestDefs.Registry, store.Capacity);
        pose.Step(store, FRAME);
        pose.Drew(id.Index, 42);
        Assert.False(pose.Fading(id.Index, out _, out _));

        store.Clip[id.Index] = 1;
        pose.Step(store, FRAME);
        Assert.True(pose.Fading(id.Index, out var from, out var weight));
        Assert.Equal(42, from);
        Assert.Equal(0f, weight);
        for (var t = 0f; t < EntityPose.CROSSFADE_SECONDS + FRAME; t += FRAME)
            pose.Step(store, FRAME);
        Assert.False(pose.Fading(id.Index, out _, out _));

        // A reused slot starts settled.
        store.Destroy(id);
        var other = TestDefs.Create(store, TestDefs.Person, 1.5f, 1.5f, 0, 1f);
        store.Facing[other.Index] = 6;
        pose.Step(store, FRAME);
        Assert.Equal(ModelInstanceBuilder.YawOf(6), pose.Yaw(other.Index));
    }

    [Fact]
    public void SightShadesFadeInsteadOfSwitching()
    {
        var (world, _, tiles) = Town.Build();
        var vision = new VisionField(tiles);
        var seen = new SeenMemory();
        var window = new SightWindow();
        vision.Update(world, 20.5f, 37.5f, 0, 2, 0, 1, seen); // facing +y
        window.Update(vision, seen);
        Assert.Equal(255, window.ShadeAt(20, 44)); // the first build starts settled
        Assert.Equal(SightWindow.VISIBLE, window.StateAt(20, 44));

        vision.Update(world, 20.5f, 37.5f, 0, 6, 0, -1, seen); // turned around: (20, 44) is behind now, outside the perception circle
        window.Update(vision, seen);
        Assert.Equal(SightWindow.SEEN, window.StateAt(20, 44));
        Assert.Equal(255, window.ShadeAt(20, 44));
        window.Animate(0.05f);
        Assert.InRange((int)window.ShadeAt(20, 44), 129, 254);
        window.Animate(window.FadeSeconds);
        Assert.Equal(128, window.ShadeAt(20, 44));
    }

    [Fact]
    public void UpstairsOnlyTheOwnBuildingIsShaded()
    {
        var (world, _, tiles) = Town.Build();
        var structure = new StructureMap();
        structure.Update(world, 19, 30, 1);
        var vision = new VisionField(tiles);
        var seen = new SeenMemory();
        vision.Update(world, 19.5f, 30.5f, 1, 2, 0, 1, seen);
        var window = new SightWindow();
        window.Update(vision, seen, structure);
        // House 8 (26..33 x 26..33) beside house 7, on level 1: not seen from inside house 7, yet not shaded.
        Assert.False(vision.CanSee(30, 30));
        Assert.Equal(SightWindow.VISIBLE, window.StateAt(30, 30));
        // House 7's own first floor behind the player keeps line of sight shading, and so does the open air outside its walls.
        Assert.False(vision.CanSee(15, 31));
        Assert.NotEqual(SightWindow.VISIBLE, window.StateAt(15, 31));
        Assert.False(vision.CanSee(12, 30));
        Assert.NotEqual(SightWindow.VISIBLE, window.StateAt(12, 30));

        structure.Update(world, 20, 37, 0);
        vision.Update(world, 20.5f, 37.5f, 0, 2, 0, 1, seen);
        window.Update(vision, seen, structure);
        Assert.NotEqual(SightWindow.VISIBLE, window.StateAt(30, 30)); // on the ground every cell is shaded
    }
}
