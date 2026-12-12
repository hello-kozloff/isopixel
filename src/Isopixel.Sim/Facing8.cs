namespace Isopixel.Sim;

/// <summary>
/// The eight facing directions of a character, snapped like Project Zomboid: index k points along world
/// (<see cref="Dx"/>[k], <see cref="Dy"/>[k]) and its yaw is k * 45 degrees (0 faces world +x). Derived from the sign of
/// the movement intent with no trigonometry, so it is exact and deterministic.
/// </summary>
public static class Facing8
{
    /// <summary>Component size of a unit vector above which it counts as pointing along that axis (sin 22.5 degrees).</summary>
    public const float AXIS_THRESHOLD = 0.3827f;

    public const int DEFAULT = 1; // (+1, +1): down the screen

    private static readonly sbyte[] _dx = [1, 1, 0, -1, -1, -1, 0, 1];
    private static readonly sbyte[] _dy = [0, 1, 1, 1, 0, -1, -1, -1];

    // Indexed by (sy + 1) * 3 + (sx + 1); -1 for no direction.
    private static readonly sbyte[] _lookup = [5, 6, 7, 4, -1, 0, 3, 2, 1];

    public static int Dx(int facing) => _dx[facing];

    public static int Dy(int facing) => _dy[facing];

    /// <summary>Facing index for an intent vector, or <paramref name="current"/> when the intent is (near) zero.</summary>
    public static int FromIntent(float moveX, float moveY, int current)
    {
        var length = MathF.Sqrt(moveX * moveX + moveY * moveY);
        if (length < 0.01f)
            return current;
        var nx = moveX / length;
        var ny = moveY / length;
        var sx = nx > AXIS_THRESHOLD ? 1 : nx < -AXIS_THRESHOLD ? -1 : 0;
        var sy = ny > AXIS_THRESHOLD ? 1 : ny < -AXIS_THRESHOLD ? -1 : 0;
        var index = _lookup[(sy + 1) * 3 + (sx + 1)];
        return index < 0 ? current : index;
    }
}
