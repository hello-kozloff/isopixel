using System.Runtime.InteropServices;
using Isopixel.World;

namespace Isopixel.Render;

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

    /// <summary>Wall cut, see <see cref="PackCut"/>: bits 0..7 stub height in art pixels (255 = not cut), bits 8..9 the <see cref="WallSlot"/>, bit 10 the rim.</summary>
    public uint Cut = UNCUT;

    /// <summary>World cell the sprite stands on, see <see cref="PackCell"/> (0: none).</summary>
    public uint Cell;

    public uint Reserved0;
    public uint Reserved1;

    /// <summary><see cref="Cut"/> value of a sprite drawn whole.</summary>
    public const uint UNCUT = 0xFF;

    /// <summary>Packs a wall cut: <paramref name="stub"/> art pixels kept above the wall's base (255 = whole), the wall's slot and whether to draw the rim.</summary>
    public static uint PackCut(uint stub, WallSlot slot, bool rim) => Math.Min(stub, 255u) | (uint)slot << 8 | (rim ? 1u << 10 : 0u);

    /// <summary>The wall slot a <see cref="Cut"/> value was packed with.</summary>
    public static WallSlot CutSlot(uint cut) => (WallSlot)((cut >> 8) & 3);

    /// <summary>The wall slot a <see cref="Cell"/> value was packed with (<see cref="WallSlot.None"/> for no cell).</summary>
    public static WallSlot CellSlot(uint cell) => cell >> 31 != 0 ? (WallSlot)((cell >> 28) & 3) : WallSlot.None;

    /// <summary>Art pixels from a wall sprite's anchor (its cell's top corner, <see cref="Isopixel.Core.Iso.IsoProjection.ToScreen(float, float, float)"/>) down to the base of its front face at the anchor's column.</summary>
    public const float CUT_BASE_OFFSET = 3.84f;

    /// <summary>
    /// Screen y of the base of a wall's front face at art x <paramref name="x"/> (sprite.frag repeats this): a north wall runs down to the
    /// right, a west wall down to the left, a corner post is a V with its lowest point under the anchor. The anchor is the bottom
    /// centre of the sprite minus 32 px.
    /// </summary>
    public static float CutBase(WallSlot slot, float anchorX, float anchorY, float x)
    {
        var dx = x - anchorX;
        var slope = slot switch { WallSlot.North => 0.5f * dx, WallSlot.West => -0.5f * dx, _ => -0.5f * MathF.Abs(dx) };
        return anchorY + CUT_BASE_OFFSET + slope;
    }

    /// <summary>
    /// Packs a world cell: x and y wrapped to 12 bits, level in bits 24..27, the <see cref="WallSlot"/> in bits 28..29 (the line of sight
    /// shading of a wall also looks at the cells across the edge, of a post around the corner), bit 31 marks it valid.
    /// </summary>
    public static uint PackCell(int x, int y, int level, WallSlot slot = WallSlot.None) => (uint)x & 4095u | ((uint)y & 4095u) << 12 | ((uint)level & 15u) << 24 | ((uint)slot & 3u) << 28 | 1u << 31;

    /// <summary>Packs sRGB-encoded RGBA bytes the way <c>unpackUnorm4x8</c> reads them (R in the low byte).</summary>
    public static uint PackTint(byte r, byte g, byte b, byte a) => r | (uint)g << 8 | (uint)b << 16 | (uint)a << 24;

    public const uint WHITE = 0xFFFFFFFF;

    /// <summary>Flags value 0 draws the sprite unlit (full bright). Lit sprites set this bit, see <see cref="PackLight"/>.</summary>
    public const uint LIT = 0x80;

    /// <summary>Packs light for the sprite shader: sky openness 0..127 in bits 0..6, the lit bit, then lamp R, G, B in bytes 1..3.</summary>
    public static uint PackLight(uint sky127, uint lampPacked) => LIT | sky127 | lampPacked;
}
