using Isopixel.Core.Iso;
using Isopixel.Modules.CharacterCamera;

namespace Isopixel.Tests.Modules.CharacterCamera;

public sealed class CameraRigTests
{
    [Fact]
    public void ItSettlesWithinHalfASecondWithoutOvershoot()
    {
        var rig = new CameraRig();
        var camera = new IsoCamera();
        var max = 0f;
        for (var frame = 0; frame < 60; frame++)
        {
            rig.Step(camera, 200f, -120f, 1f / 120f);
            max = MathF.Max(max, camera.CenterX);
            Assert.True(camera.CenterY >= -120f, "no overshoot on y");
        }

        Assert.True(max <= 200f, $"overshoot {max}");
        Assert.InRange(camera.CenterX, 198f, 200f); // within 1 percent after 0.5 s
        Assert.InRange(camera.CenterY, -120f, -118.8f);
    }

    [Fact]
    public void ItIsStableForLongFrames()
    {
        var rig = new CameraRig();
        var camera = new IsoCamera();
        rig.Step(camera, 100f, 0f, 0.5f);
        Assert.InRange(camera.CenterX, 0f, 100f);
        rig.Step(camera, 100f, 0f, 2f);
        Assert.InRange(camera.CenterX, 99.9f, 100f);
    }

    [Fact]
    public void LookAheadIsBounded()
    {
        var rig = new CameraRig();
        var (x, y) = rig.LookAhead(10_000f, -10_000f);
        Assert.InRange(MathF.Sqrt(x * x + y * y), CameraRig.LOOK_AHEAD_MAX - 0.01f, CameraRig.LOOK_AHEAD_MAX + 0.01f);
        Assert.True(x > 0 && y < 0, "same direction");
        var (sx, sy) = rig.LookAhead(20f, 10f);
        Assert.Equal(20f * CameraRig.LOOK_AHEAD_SECONDS, sx, 4);
        Assert.Equal(10f * CameraRig.LOOK_AHEAD_SECONDS, sy, 4);
    }

    [Fact]
    public void AimPanIgnoresTheDeadZoneAndStopsAtTheLimit()
    {
        Assert.Equal((0f, 0f), CameraRig.AimPan(200f, 200f, 1600f, 900f)); // 283 < 900 / 3
        var (x, y) = CameraRig.AimPan(5000f, 0f, 1600f, 900f);
        Assert.Equal(450f, x, 3);
        Assert.Equal(0f, y, 3);
        var (mx, _) = CameraRig.AimPan(375f, 0f, 1600f, 900f); // halfway through the band
        Assert.InRange(mx, 1f, 449f);
    }

    [Fact]
    public void ZoomStaysOnItsSteps()
    {
        var camera = new IsoCamera();
        var steps = new[] { 1, -3, 2, 5, -1, -10, 4, 1 };
        foreach (var s in steps)
        {
            camera.ZoomBy(s, 400f, 300f, 800, 600);
            Assert.Contains(camera.Zoom, IsoCamera.ZoomSteps.ToArray());
        }
    }
}
