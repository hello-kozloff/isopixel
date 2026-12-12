using Isopixel.Core.Iso;

namespace Isopixel.Tests.Core;

public sealed class IsoProjectionTests
{
    [Theory]
    [InlineData(0f, 0f, 0f)]
    [InlineData(3f, 7f, 0f)]
    [InlineData(-12.5f, 40.25f, 2f)]
    public void ToWorldInvertsToScreen(float x, float y, float z)
    {
        var (sx, sy) = IsoProjection.ToScreen(x, y, z);
        var (wx, wy) = IsoProjection.ToWorld(sx, sy, z);
        Assert.Equal(x, wx, 1e-3f);
        Assert.Equal(y, wy, 1e-3f);
    }

    [Fact]
    public void TileAxesAreTwoToOneDiamond()
    {
        var (rx, ry) = IsoProjection.ToScreen(1, 0, 0);
        var (dx, dy) = IsoProjection.ToScreen(0, 1, 0);
        Assert.Equal((32f, 16f), (rx, ry));
        Assert.Equal((-32f, 16f), (dx, dy));
    }

    [Fact]
    public void HigherLevelMovesUpByLevelHeight()
    {
        var (_, y0) = IsoProjection.ToScreen(2, 2, 0);
        var (_, y1) = IsoProjection.ToScreen(2, 2, 1);
        Assert.Equal(y0 - IsoProjection.LEVEL_HEIGHT, y1);
    }

    [Theory]
    [InlineData(0f, 0f)]
    [InlineData(-5000f, -3000f)]
    [InlineData(4000f, 9000f)]
    public void DepthBiasKeepsNearbyKeysInsideDepthRangeAtAnyWorldPosition(float x, float y)
    {
        var bias = IsoProjection.DepthBiasAround(x, y);
        // The camera tile on the lowest and highest level, with the biggest layer, and a tile 150 diagonals away.
        foreach (var (dx, dy, level, layer) in new[] { (0, 0, 0, 0), (0, 0, 7, 15), (-75, -75, 0, 0), (75, 75, 0, 15) })
        {
            var key = IsoProjection.DepthKey(x + dx, y + dy, level, layer) - bias;
            Assert.InRange(key, 0f, IsoProjection.DEPTH_RANGE);
        }
    }

    [Fact]
    public void DepthKeyOrdersLevelsThenDiagonalsThenLayers()
    {
        Assert.True(IsoProjection.DepthKey(0, 0, 1, 0) > IsoProjection.DepthKey(999, 999, 0, 15));
        Assert.True(IsoProjection.DepthKey(5, 5, 0, 0) > IsoProjection.DepthKey(4, 5, 0, 15));
        Assert.True(IsoProjection.DepthKey(5, 5, 0, 3) > IsoProjection.DepthKey(5, 5, 0, 2));
    }

    [Fact]
    public void CameraSnapsOriginToDevicePixels()
    {
        var camera = new IsoCamera { CenterX = 10.37f, CenterY = -4.91f };
        camera.SetZoom(3);
        var (x, y) = camera.SnappedOrigin(1601, 901);
        Assert.Equal(MathF.Round(x * 3), x * 3, 1e-3f);
        Assert.Equal(MathF.Round(y * 3), y * 3, 1e-3f);
    }

    [Fact]
    public void ZoomKeepsCursorWorldPointFixed()
    {
        var camera = new IsoCamera { CenterX = 100, CenterY = 50 };
        camera.SetZoom(2);
        var before = camera.DeviceToWorld(400, 300, 1600, 900);
        camera.ZoomBy(1, 400, 300, 1600, 900);
        var after = camera.DeviceToWorld(400, 300, 1600, 900);
        Assert.Equal(before.X, after.X, 1f / camera.Zoom);
        Assert.Equal(before.Y, after.Y, 1f / camera.Zoom);
    }

    [Fact]
    public void ZoomClampsAtEnds()
    {
        var camera = new IsoCamera();
        camera.ZoomBy(-10, 0, 0, 100, 100);
        Assert.Equal(1, camera.Zoom);
        camera.ZoomBy(100, 0, 0, 100, 100);
        Assert.Equal(8, camera.Zoom);
    }
}
