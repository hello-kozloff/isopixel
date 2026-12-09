namespace Game.Core.Iso;

/// <summary>
/// Pixel-perfect iso camera. Center is a world-pixel position (screen space of <see cref="IsoProjection"/>),
/// zoom is an integer count of device pixels per art pixel, so sprites never shimmer. The visible origin is
/// snapped to whole device pixels.
/// </summary>
public sealed class IsoCamera
{
    /// <summary>Allowed zoom steps in device pixels per art pixel.</summary>
    public static ReadOnlySpan<int> ZoomSteps => [1, 2, 3, 4, 6, 8];

    private int _zoomIndex = 1;

    public float CenterX { get; set; }

    public float CenterY { get; set; }

    public int Zoom => ZoomSteps[_zoomIndex];

    /// <summary>Moves the camera by a device-pixel delta (mouse drag): the world follows the cursor.</summary>
    public void PanByDevicePixels(float dx, float dy)
    {
        CenterX -= dx / Zoom;
        CenterY -= dy / Zoom;
    }

    /// <summary>Changes zoom by whole steps, keeping the world point under the given device-pixel cursor fixed.</summary>
    public void ZoomBy(int steps, float cursorX, float cursorY, int viewportWidth, int viewportHeight)
    {
        var next = Math.Clamp(_zoomIndex + steps, 0, ZoomSteps.Length - 1);
        if (next == _zoomIndex)
            return;

        var (wx, wy) = DeviceToWorld(cursorX, cursorY, viewportWidth, viewportHeight);
        _zoomIndex = next;
        var (nx, ny) = DeviceToWorld(cursorX, cursorY, viewportWidth, viewportHeight);
        CenterX += wx - nx;
        CenterY += wy - ny;
    }

    public void SetZoom(int zoom)
    {
        var index = ZoomSteps.IndexOf(zoom);
        if (index < 0)
            throw new ArgumentOutOfRangeException(nameof(zoom), zoom, "Not one of the zoom steps");
        _zoomIndex = index;
    }

    /// <summary>
    /// Device-pixel position, in screen-pixel space (art pixels), of the top-left corner of the viewport,
    /// snapped so that art pixel boundaries land on device pixel boundaries.
    /// </summary>
    public (float X, float Y) SnappedOrigin(int viewportWidth, int viewportHeight)
    {
        var zoom = Zoom;
        var x = MathF.Round(CenterX * zoom - viewportWidth * 0.5f) / zoom;
        var y = MathF.Round(CenterY * zoom - viewportHeight * 0.5f) / zoom;
        return (x, y);
    }

    /// <summary>Art-pixel (iso screen space) position under a device-pixel cursor.</summary>
    public (float X, float Y) DeviceToWorld(float deviceX, float deviceY, int viewportWidth, int viewportHeight)
    {
        var (ox, oy) = SnappedOrigin(viewportWidth, viewportHeight);
        return (ox + deviceX / Zoom, oy + deviceY / Zoom);
    }
}
