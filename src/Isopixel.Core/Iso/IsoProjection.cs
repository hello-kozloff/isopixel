using System.Runtime.CompilerServices;

namespace Isopixel.Core.Iso;

/// <summary>
/// 2:1 isometric projection for a 64x32 tile diamond. World axes: +X goes down-right on screen, +Y goes
/// down-left, +Z (level height) goes up. Screen space is in pixels at zoom 1, Y down, origin at world (0,0,0).
/// Pure math, no GPU: unit-tested.
/// </summary>
public static class IsoProjection
{
    public const int TILE_WIDTH = 64;
    public const int TILE_HEIGHT = 32;

    /// <summary>
    /// Screen pixels per meter of height for 3D models (1 tile = 1 m). The tile diamond fixes the camera: yaw 45 degrees,
    /// elevation 30 degrees (sin 30 = 16 / (32 * sqrt 2 / 2 ... ) = 0.5), so height scales by cos 30 * 32 * sqrt 2 = 39.19.
    /// </summary>
    public const float MESH_HEIGHT_PX = 39.1918f;

    /// <summary>Screen pixels of one floor level of height. Wall sprites are authored to this height.</summary>
    public const int LEVEL_HEIGHT = 96;

    private const float HALF_W = TILE_WIDTH / 2f;
    private const float HALF_H = TILE_HEIGHT / 2f;

    /// <summary>Projects a world position (tile units, Z in levels) to screen pixels.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static (float X, float Y) ToScreen(float x, float y, float z) =>
        ((x - y) * HALF_W, (x + y) * HALF_H - z * LEVEL_HEIGHT);

    /// <summary>Inverse of <see cref="ToScreen"/> on the plane of a given level height.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static (float X, float Y) ToWorld(float screenX, float screenY, float z)
    {
        var sy = screenY + z * LEVEL_HEIGHT;
        var a = screenX / HALF_W; // x - y
        var b = sy / HALF_H; // x + y
        return ((a + b) * 0.5f, (b - a) * 0.5f);
    }

    /// <summary>
    /// Draw order key: larger is nearer the viewer. Anything with a higher level is nearer than every
    /// sprite on a lower level at the same tile; within a level it grows with x + y.
    /// Ties between sprites of one tile are broken by the caller with <paramref name="layer"/> (0..15).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float DepthKey(float x, float y, int level, int layer) =>
        level * DEPTH_PER_LEVEL + (x + y) * DEPTH_PER_DIAGONAL + layer * DEPTH_PER_LAYER;

    /// <summary>Layer of people inside their tile, and the extra depth across the tile (0 to 2 diagonals worth of fraction) that orders them against neighbours.</summary>
    public const int ENTITY_LAYER = 8;

    public const float ENTITY_SUBTILE = 3f;

    /// <summary>Draw order key of a person standing at a continuous position; the sprite and model builders and the occlusion hole all use it.</summary>
    public static float EntityDepthKey(float x, float y, int level)
    {
        var tileX = MathF.Floor(x);
        var tileY = MathF.Floor(y);
        return DepthKey(tileX, tileY, level, ENTITY_LAYER) + (x - tileX + y - tileY) * ENTITY_SUBTILE;
    }

    /// <summary>
    /// Draw order key of a person at a continuous position and height (level + stair lift): on stairs (a height above the whole level) the
    /// person is ordered one diagonal nearer, so the steps of the flight just ahead do not cut across their legs (as in Project Zomboid,
    /// characters on stairs are drawn over the flight).
    /// </summary>
    public static float EntityDepthKey(float x, float y, float height, int level) =>
        height > level + 1e-4f ? EntityDepthKey(x + 1f, y + 1f, level) : EntityDepthKey(x, y, level);

    /// <summary>
    /// Bias the renderer subtracts from every depth key so the keys near the camera land in the middle of the first
    /// level's range, whatever the world position. Keeps float precision and the 0..1 clamp valid at negative or far coordinates.
    /// </summary>
    public static float DepthBiasAround(float worldX, float worldY) => (worldX + worldY) * DEPTH_PER_DIAGONAL - DEPTH_BIAS_HEADROOM;

    /// <summary>Room below the camera's diagonal (and above it, up to the level span) that stays inside the depth range.</summary>
    public const float DEPTH_BIAS_HEADROOM = 32_768f;

    /// <summary>Depth spans of the key; <see cref="DepthKey"/> must stay inside <see cref="DEPTH_RANGE"/>.</summary>
    public const float DEPTH_PER_LAYER = 1f;

    public const float DEPTH_PER_DIAGONAL = 16f;

    public const float DEPTH_PER_LEVEL = 262_144f;

    /// <summary>Largest key magnitude the renderer maps to the 0..1 depth range (8 levels; 1 unit stays above float32 depth epsilon near 1.0).</summary>
    public const float DEPTH_RANGE = 2_097_152f;
}
