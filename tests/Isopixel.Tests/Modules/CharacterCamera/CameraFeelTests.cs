using Isopixel.Core.Iso;
using Isopixel.Core.Timing;
using Isopixel.Modules.CharacterCamera;

namespace Isopixel.Tests.Modules.CharacterCamera;

/// <summary>The follow camera's look-ahead and aim springs, pixel anchoring and frame pacing.</summary>
public sealed class CameraFeelTests
{
    private const float FRAME = 1f / 120f;
    private const float WALK = 158f; // art px/s on screen walking right at 3.5 tiles/s

    private static void Run(CameraRig rig, IsoCamera camera, float seconds, float walkX, float panX = 0f)
    {
        for (var t = 0f; t < seconds; t += FRAME)
            rig.Follow(camera, 0f, 0f, walkX, 0f, panX, 0f, FRAME);
    }

    [Fact]
    public void AKeyTapBarelyMovesTheLookAhead()
    {
        var rig = new CameraRig { Locked = false };
        var camera = new IsoCamera();
        Run(rig, camera, 1f / 60f, WALK); // one tick of walking
        var max = 0f;
        for (var t = 0f; t < 2f; t += FRAME)
        {
            rig.Follow(camera, 0f, 0f, 0f, 0f, 0f, 0f, FRAME);
            max = MathF.Max(max, MathF.Abs(rig.Lead.X));
        }

        Assert.True(max < 2f, $"lead {max}");
    }

    [Fact]
    public void WalkingLeansAheadAndStoppingGlidesBack()
    {
        var rig = new CameraRig { Locked = false };
        var camera = new IsoCamera();
        Run(rig, camera, 0.1f, WALK);
        Assert.True(rig.Lead.X < 0.25f * WALK * CameraRig.LOOK_AHEAD_SECONDS, "no jump at the first step");
        Run(rig, camera, 3f, WALK);
        Assert.Equal(WALK * CameraRig.LOOK_AHEAD_SECONDS, rig.Lead.X, 0);

        // A wall bump: the walker stops dead. The lead eases back instead of snapping.
        var full = rig.Lead.X;
        Run(rig, camera, 0.1f, 0f);
        Assert.True(rig.Lead.X > 0.6f * full, $"lead after 0.1 s {rig.Lead.X}");
        Run(rig, camera, 3f, 0f);
        Assert.True(MathF.Abs(rig.Lead.X) < 0.5f);
    }

    [Fact]
    public void ALockedCameraSitsOnThePlayer()
    {
        var rig = new CameraRig();
        var camera = new IsoCamera();
        for (var frame = 0; frame < 120; frame++)
        {
            var x = frame * 1.3127f;
            rig.Follow(camera, x, -20f, WALK, 0f, 0f, 0f, FRAME);
            Assert.Equal(x, camera.CenterX, 4);
            Assert.Equal(-20f, camera.CenterY, 4);
        }
    }

    [Fact]
    public void TheAimPanEasesInAndBadInputIsIgnored()
    {
        var rig = new CameraRig();
        var camera = new IsoCamera();
        Run(rig, camera, FRAME, 0f, 225f);
        Assert.True(rig.Pan.X < 10f, $"pan after one frame {rig.Pan.X}");
        Run(rig, camera, 1.5f, 0f, 225f);
        Assert.Equal(225f, rig.Pan.X, 0);

        rig.Follow(camera, 10f, 20f, float.NaN, 0f, float.NegativeInfinity, float.NaN, FRAME);
        Assert.True(float.IsFinite(camera.CenterX) && float.IsFinite(camera.CenterY));
        Assert.True(float.IsFinite(rig.Pan.X) && float.IsFinite(rig.Lead.X));
    }

    [Fact]
    public void AnAnchoredWalkerKeepsItsScreenPixelWhileTheWorldScrolls()
    {
        var camera = new IsoCamera();
        camera.SetZoom(2);
        int? first = null;
        for (var frame = 0; frame < 240; frame++)
        {
            var walker = 1000f + frame * 1.3127f; // 157.5 art px/s at 120 Hz
            camera.Anchor = (walker, 50f);
            (camera.CenterX, camera.CenterY) = (walker + 33.3f, 30f); // the camera leads by a steady offset
            var (originX, _) = camera.SnappedOrigin(1600, 900);
            var onScreen = (camera.SnapToPixel(walker) - originX) * camera.Zoom;
            Assert.Equal(MathF.Round(onScreen), onScreen, 3);
            first ??= (int)onScreen;
            Assert.Equal(first.Value, (int)onScreen);
            Assert.Equal(MathF.Round(originX * camera.Zoom), originX * camera.Zoom, 3); // the world still lands on whole pixels
        }
    }

    [Fact]
    public void FramePacerSnapsJitterToTheRefreshIntervalWithoutDrift()
    {
        var pacer = new FramePacer();
        var random = new Random(7);
        const double interval = 1.0 / 120.0;
        double measured = 0, paced = 0, previous = 0;
        for (var frame = 0; frame < 2000; frame++)
        {
            var period = interval + (random.NextDouble() - 0.5) * 0.0016; // +-0.8 ms
            if (frame % 250 == 249)
                period += interval; // a missed vsync now and then
            var step = pacer.Step(period);
            measured += period;
            paced += step;
            if (frame > 200)
            {
                var multiple = Math.Round(period / interval);
                // Near the refresh multiple, and steady from frame to frame, against +-0.8 ms of measured jitter.
                Assert.True(Math.Abs(step - multiple * interval) < 0.00025, $"frame {frame}: {step * 1000:F3} ms");
                if (multiple == 1 && Math.Abs(previous - interval) < 0.001)
                    Assert.True(Math.Abs(step - previous) < 0.00002, $"frame {frame}: {step * 1000:F4} after {previous * 1000:F4} ms");
            }

            previous = step;
        }

        Assert.Equal(interval, pacer.Interval, 4);
        Assert.True(Math.Abs(measured - paced) < 0.01, $"drift {(measured - paced) * 1000:F2} ms");
    }

    [Fact]
    public void FramePacerFollowsANewRefreshRate()
    {
        var pacer = new FramePacer();
        for (var frame = 0; frame < 100; frame++)
            pacer.Step(1.0 / 120.0);
        for (var frame = 0; frame < 100; frame++)
            pacer.Step(0.011);
        Assert.Equal(0.011, pacer.Interval, 4);
        Assert.Equal(0.0, pacer.Step(0));
        Assert.Equal(0.0, pacer.Step(double.NaN));
    }
}
