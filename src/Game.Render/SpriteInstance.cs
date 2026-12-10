using System.Runtime.InteropServices;

namespace Game.Render;

/// <summary>
/// One sprite as the vertex shader reads it from the storage buffer (std430, 64 bytes). Positions and sizes are in
/// iso art pixels. Layout must match <c>Shaders/sprite.vert</c>.
/// </summary>
[StructLayout(LayoutKind.Sequential, Size = SIZE)]
public struct SpriteInstance
{
    public const int SIZE = 64;

    public SpriteInstance()
    {
    }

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

    /// <summary>Wall cut, see <see cref="PackCut"/>: bits 0..7 stub height in art pixels (255 = not cut), bits 8..9 the wall axis, bit 10 the rim.</summary>
    public uint Cut = UNCUT;

    /// <summary>World cell the sprite stands on, see <see cref="PackCell"/> (0: none).</summary>
    public uint Cell;

    public uint Reserved0;
    public uint Reserved1;

    /// <summary><see cref="Cut"/> value of a sprite drawn whole.</summary>
    public const uint UNCUT = 0xFF;

    /// <summary>Wall axis in <see cref="Cut"/> bits 8..9.</summary>
    public const uint AXIS_NORTH = 0, AXIS_WEST = 1, AXIS_POST = 2;

    /// <summary>Packs a wall cut: <paramref name="stub"/> art pixels kept above the wall's base (255 = whole), the axis and whether to draw the rim.</summary>
    public static uint PackCut(uint stub, uint axis, bool rim) => Math.Min(stub, 255u) | axis << 8 | (rim ? 1u << 10 : 0u);

    /// <summary>Packs a world cell: x and y wrapped to 12 bits, level in bits 24..27, bit 31 marks it valid.</summary>
    public static uint PackCell(int x, int y, int level) => (uint)x & 4095u | ((uint)y & 4095u) << 12 | ((uint)level & 15u) << 24 | 1u << 31;

    /// <summary>Packs sRGB-encoded RGBA bytes the way <c>unpackUnorm4x8</c> reads them (R in the low byte).</summary>
    public static uint PackTint(byte r, byte g, byte b, byte a) => r | (uint)g << 8 | (uint)b << 16 | (uint)a << 24;

    public const uint WHITE = 0xFFFFFFFF;

    /// <summary>Flags value 0 draws the sprite unlit (full bright). Lit sprites set this bit, see <see cref="PackLight"/>.</summary>
    public const uint LIT = 0x80;

    /// <summary>Packs light for the sprite shader: sky openness 0..127 in bits 0..6, the lit bit, then lamp R, G, B in bytes 1..3.</summary>
    public static uint PackLight(uint sky127, uint lampPacked) => LIT | sky127 | lampPacked;
}
