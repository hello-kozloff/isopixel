namespace Game.Core.Iso;

/// <summary>
/// Follow camera (M7.5): a critically damped spring pulls <see cref="IsoCamera"/>'s centre toward a target (the player's chest plus a
/// look-ahead along the walking direction plus, while aiming, a pan toward the cursor). Critically damped means it never overshoots;
/// at the default <see cref="Frequency"/> it settles within 0.5 s. Zoom stays on <see cref="IsoCamera.ZoomSteps"/> (pixel perfect).
/// The spring step is the exact solution for a target held over the step, so any frame time is stable. Pure CPU, no allocation.
/// </summary>
public sealed class CameraRig
{
    /// <summary>Spring rate in 1/s: the error falls to 1 percent in about 6.6 / frequency seconds.</summary>
    public const float DEFAULT_FREQUENCY = 14f;

    /// <summary>Seconds of walking the look-ahead leads by.</summary>
    public const float LOOK_AHEAD_SECONDS = 0.35f;

    /// <summary>Longest look-ahead, art pixels.</summary>
    public const float LOOK_AHEAD_MAX = 64f;

    private float _velocityX;
    private float _velocityY;

    public float Frequency { get; set; } = DEFAULT_FREQUENCY;

    public float LookAheadSeconds { get; set; } = LOOK_AHEAD_SECONDS;

    /// <summary>Moves the camera toward (targetX, targetY) art pixels by one spring step.</summary>
    public void Step(IsoCamera camera, float targetX, float targetY, float deltaSeconds)
    {
        (camera.CenterX, _velocityX) = Spring(camera.CenterX, _velocityX, targetX, Frequency, deltaSeconds);
        (camera.CenterY, _velocityY) = Spring(camera.CenterY, _velocityY, targetY, Frequency, deltaSeconds);
    }

    /// <summary>Puts the camera on the target at rest (scenario start, teleports).</summary>
    public void Snap(IsoCamera camera, float targetX, float targetY)
    {
        (camera.CenterX, camera.CenterY) = (targetX, targetY);
        (_velocityX, _velocityY) = (0f, 0f);
    }

    /// <summary>One exact step of a critically damped spring of rate <paramref name="omega"/> toward a fixed target.</summary>
    public static (float Position, float Velocity) Spring(float position, float velocity, float target, float omega, float deltaSeconds)
    {
        var offset = position - target;
        var decay = MathF.Exp(-omega * deltaSeconds);
        var temp = (velocity + omega * offset) * deltaSeconds;
        var nextVelocity = (velocity - omega * temp) * decay;
        var nextOffset = (offset + temp) * decay;
        return (target + nextOffset, nextVelocity);
    }

    /// <summary>Look-ahead for a screen velocity in art pixels per second: <see cref="LookAheadSeconds"/> ahead, at most <see cref="LOOK_AHEAD_MAX"/> long.</summary>
    public (float X, float Y) LookAhead(float velocityX, float velocityY)
    {
        var x = velocityX * LookAheadSeconds;
        var y = velocityY * LookAheadSeconds;
        var length = MathF.Sqrt(x * x + y * y);
        if (length <= LOOK_AHEAD_MAX)
            return (x, y);
        var scale = LOOK_AHEAD_MAX / length;
        return (x * scale, y * scale);
    }

    /// <summary>
    /// Pan toward the cursor while aiming (Project Zomboid PanCameraWhileAiming), in device pixels: nothing while the cursor is within
    /// min(w, h) / 3 of the screen centre, then growing smoothly up to min(w, h) / 2 when the cursor is min(w, h) / 2 away or more.
    /// </summary>
    public static (float X, float Y) AimPan(float cursorX, float cursorY, float viewportWidth, float viewportHeight)
    {
        var side = MathF.Min(viewportWidth, viewportHeight);
        var deadZone = side / 3f;
        var limit = side / 2f;
        var distance = MathF.Sqrt(cursorX * cursorX + cursorY * cursorY);
        if (distance <= deadZone)
            return (0f, 0f);
        var t = MathF.Min(1f, (distance - deadZone) / (limit - deadZone));
        var amount = t * t * (3f - 2f * t) * limit;
        return (cursorX / distance * amount, cursorY / distance * amount);
    }
}
