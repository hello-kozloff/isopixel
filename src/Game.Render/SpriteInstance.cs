using System.Runtime.InteropServices;

namespace Game.Render;

/// <summary>
/// One sprite as the vertex shader reads it from the storage buffer (std430, 48 bytes). Positions and sizes are in
/// iso art pixels. Layout must match <c>Shaders/sprite.vert</c>.
/// </summary>
[StructLayout(LayoutKind.Sequential, Size = SIZE)]
public struct SpriteInstance
{
    public const int SIZE = 48;

    public float X;
    public float Y;
    public float Width;
    public float Height;
    public float U0;
    public float V0;
    public float U1;
    public float V1;
    public float Layer;
    public float Depth;
    public uint Tint;
    public uint Flags;

    /// <summary>Packs sRGB-encoded RGBA bytes the way <c>unpackUnorm4x8</c> reads them (R in the low byte).</summary>
    public static uint PackTint(byte r, byte g, byte b, byte a) => r | (uint)g << 8 | (uint)b << 16 | (uint)a << 24;

    public const uint WHITE = 0xFFFFFFFF;

    /// <summary>Flags value 0 draws the sprite unlit (full bright). Lit sprites set this bit, see <see cref="PackLight"/>.</summary>
    public const uint LIT = 0x80;

    /// <summary>Packs light for the sprite shader: sky openness 0..127 in bits 0..6, the lit bit, then lamp R, G, B in bytes 1..3.</summary>
    public static uint PackLight(uint sky127, uint lampPacked) => LIT | sky127 | lampPacked;
}
