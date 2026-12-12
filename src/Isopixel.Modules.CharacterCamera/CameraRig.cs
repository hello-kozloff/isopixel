using Isopixel.Core.Iso;

namespace Isopixel.Modules.CharacterCamera;

/// <summary>
/// Follow camera: a critically damped spring pulls <see cref="IsoCamera"/>'s centre toward a target, the player's chest plus a look-ahead
/// along the walking direction plus, while aiming, a pan toward the cursor. Critically damped means it never overshoots; at the default
/// <see cref="Frequency"/> it settles within 0.5 s. The look-ahead and the aim pan have springs of their own, slower than the follow
/// spring, so the camera leans into a walk over about half a second, ignores key taps and wall bumps, and glides back when the player
/// stops or lets go of aiming. Zoom stays on <see cref="IsoCamera.ZoomSteps"/> (pixel perfect). Every spring step is the exact solution
/// for a target held over the step, so any frame time is stable. Pure CPU, no allocation.
/// </summary>
public sealed class CameraRig
{
    /// <summary>Spring rate in 1/s: the error falls to 1 percent in about 6.6 / frequency seconds.</summary>
    public const float DEFAULT_FREQUENCY = 14f;

    /// <summary>Seconds of walking the look-ahead leads by.</summary>
    public const float LOOK_AHEAD_SECONDS = 0.35f;

    /// <summary>Longest look-ahead, art pixels.</summary>
    public const float LOOK_AHEAD_MAX = 64f;

    /// <summary>Look-ahead spring rate in 1/s: builds up and dies down over about 0.6 s.</summary>
    public const float LOOK_AHEAD_FREQUENCY = 5f;

    /// <summary>Time constant (s) of the walking-velocity average the look-ahead is taken from: a key tap barely moves it.</summary>
    public const float VELOCITY_SMOOTHING = 0.2f;

    /// <summary>Aim pan spring rate in 1/s: the pan toward the cursor eases in over about 0.4 s instead of whipping.</summary>
    public const float AIM_FREQUENCY = 8f;

    private float _velocityX;
    private float _velocityY;
    private float _walkX;
    private float _walkY;
    private float _leadX;
    private float _leadY;
    private float _leadVelocityX;
    private float _leadVelocityY;
    private float _panX;
    private float _panY;
    private float _panVelocityX;
    private float _panVelocityY;

    /// <summary>The look-ahead offset applied in the last <see cref="Follow"/>, art pixels.</summary>
    public (float X, float Y) Lead => (_leadX, _leadY);

    /// <summary>The aim pan offset applied in the last <see cref="Follow"/>, art pixels.</summary>
    public (float X, float Y) Pan => (_panX, _panY);

    public float Frequency { get; set; } = DEFAULT_FREQUENCY;

    /// <summary>
    /// Locked: the camera sits exactly on the followed point (plus the aim pan) with no spring and no look-ahead, so the player stays
    /// in the middle of the screen while walking. Unlocked: the spring follow with look-ahead.
    /// </summary>
    public bool Locked { get; set; } = true;

    public float LookAheadSeconds { get; set; } = LOOK_AHEAD_SECONDS;

    /// <summary>Moves the camera toward (targetX, targetY) art pixels by one spring step.</summary>
    public void Step(IsoCamera camera, float targetX, float targetY, float deltaSeconds)
    {
        (camera.CenterX, _velocityX) = Spring(camera.CenterX, _velocityX, targetX, Frequency, deltaSeconds);
        (camera.CenterY, _velocityY) = Spring(camera.CenterY, _velocityY, targetY, Frequency, deltaSeconds);
    }

    /// <summary>
    /// One frame of following: <paramref name="anchorX"/>, <paramref name="anchorY"/> is the point to keep centred (art pixels),
    /// <paramref name="walkX"/>, <paramref name="walkY"/> the walking velocity on screen (art pixels per second) and <paramref name="panX"/>,
    /// <paramref name="panY"/> the wanted aim pan (art pixels, 0 when not aiming). Non-finite input (a cursor outside the window) counts as 0;
    /// a non-finite state snaps back to the anchor.
    /// </summary>
    public void Follow(IsoCamera camera, float anchorX, float anchorY, float walkX, float walkY, float panX, float panY, float deltaSeconds)
    {
        if (!float.IsFinite(walkX) || !float.IsFinite(walkY))
            (walkX, walkY) = (0f, 0f);
        if (!float.IsFinite(panX) || !float.IsFinite(panY))
            (panX, panY) = (0f, 0f);

        var keep = MathF.Exp(-deltaSeconds / VELOCITY_SMOOTHING);
        _walkX = walkX + (_walkX - walkX) * keep;
        _walkY = walkY + (_walkY - walkY) * keep;
        var (leadX, leadY) = Locked ? (0f, 0f) : LookAhead(_walkX, _walkY);
        (_leadX, _leadVelocityX) = Spring(_leadX, _leadVelocityX, leadX, LOOK_AHEAD_FREQUENCY, deltaSeconds);
        (_leadY, _leadVelocityY) = Spring(_leadY, _leadVelocityY, leadY, LOOK_AHEAD_FREQUENCY, deltaSeconds);
        (_panX, _panVelocityX) = Spring(_panX, _panVelocityX, panX, AIM_FREQUENCY, deltaSeconds);
        (_panY, _panVelocityY) = Spring(_panY, _panVelocityY, panY, AIM_FREQUENCY, deltaSeconds);
        if (Locked)
        {
            (_leadX, _leadY, _leadVelocityX, _leadVelocityY) = (0f, 0f, 0f, 0f);
            (camera.CenterX, camera.CenterY) = (anchorX + _panX, anchorY + _panY);
            (_velocityX, _velocityY) = (0f, 0f);
        }
        else
        {
            Step(camera, anchorX + _leadX + _panX, anchorY + _leadY + _panY, deltaSeconds);
        }
        if (!float.IsFinite(camera.CenterX) || !float.IsFinite(camera.CenterY) || !float.IsFinite(_leadX + _leadY + _panX + _panY))
            Snap(camera, anchorX, anchorY);
    }

    /// <summary>Puts the camera on the target at rest, with no look-ahead or pan (scenario start, teleports, follow switched back on).</summary>
    public void Snap(IsoCamera camera, float targetX, float targetY)
    {
        (camera.CenterX, camera.CenterY) = (targetX, targetY);
        (_velocityX, _velocityY) = (0f, 0f);
        (_walkX, _walkY, _leadX, _leadY, _leadVelocityX, _leadVelocityY) = (0f, 0f, 0f, 0f, 0f, 0f);
        (_panX, _panY, _panVelocityX, _panVelocityY) = (0f, 0f, 0f, 0f);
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
