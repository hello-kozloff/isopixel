namespace Isopixel.Render;

/// <summary>
/// The line of sight the sprite shader shades with (binding 2): <see cref="SIDE"/> x <see cref="SIDE"/> cells around
/// (<see cref="OriginX"/>, <see cref="OriginY"/>) on <see cref="Level"/>, two halves of one byte per cell packed four to a uint (see
/// Shaders/sprite.vert). <see cref="Version"/> changes whenever <see cref="Packed"/> does, so the renderer uploads only then.
/// </summary>
public readonly ref struct SightMask(ReadOnlySpan<uint> packed, int version, int originX, int originY, int level)
{
    /// <summary>Cells per side; the shader's SIGHT_SIDE.</summary>
    public const int SIDE = 192;

    public ReadOnlySpan<uint> Packed { get; } = packed;

    public int Version { get; } = version;

    public int OriginX { get; } = originX;

    public int OriginY { get; } = originY;

    public int Level { get; } = level;
}
