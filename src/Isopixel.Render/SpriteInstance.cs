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

    /// <summary>
    /// Wall cut, see <see cref="PackCut"/>: bits 0..7 stub height in art pixels (255 = not cut), bits 8..9 the <see cref="WallSlot"/>, bit 10 the
    /// rim, bits 11..17 the corner radius of the cut window in art pixels.
    /// </summary>
    public uint Cut = UNCUT;

    /// <summary>World cell the sprite stands on, see <see cref="PackCell"/> (0: none).</summary>
    public uint Cell;

    /// <summary>Screen window of a cut wall, see <see cref="PackCutSpan"/>: its left and right ends as signed 16-bit art pixel offsets from the wall's anchor x.</summary>
    public uint CutSpan;

    /// <summary>The opening of a wall (a window, a doorway), see <see cref="PackOpening"/> (0: none); outlined where the cutaway removes the wall.</summary>
    public uint Opening;

    /// <summary><see cref="Cut"/> value of a sprite drawn whole.</summary>
    public const uint UNCUT = 0xFF;

    /// <summary>Largest corner radius <see cref="PackCut"/> holds, art pixels.</summary>
    public const uint MAX_CUT_RADIUS = 127;

    /// <summary>
    /// Packs a wall cut: <paramref name="stub"/> art pixels kept above the wall's base (255 = whole), the wall's slot, whether to draw the
    /// rim and the radius of the rounded corners where the cut meets its window's ends (see <see cref="CutDistance"/>).
    /// </summary>
    public static uint PackCut(uint stub, WallSlot slot, bool rim, uint radius = 0) =>
        Math.Min(stub, 255u) | (uint)slot << 8 | (rim ? 1u << 10 : 0u) | Math.Min(radius, MAX_CUT_RADIUS) << 11;

    /// <summary>The corner radius a <see cref="Cut"/> value was packed with, art pixels.</summary>
    public static uint CutRadius(uint cut) => (cut >> 11) & MAX_CUT_RADIUS;

    /// <summary>Packs a cut window (<paramref name="left"/>..<paramref name="right"/>, art pixel x) as offsets from the wall's anchor x, clamped to 16 bits.</summary>
    public static uint PackCutSpan(float left, float right, float anchorX)
    {
        var l = (int)Math.Clamp(MathF.Round(left - anchorX), short.MinValue, short.MaxValue);
        var r = (int)Math.Clamp(MathF.Round(right - anchorX), short.MinValue, short.MaxValue);
        return (uint)(ushort)l | (uint)(ushort)r << 16;
    }

    /// <summary>The cut window a <see cref="CutSpan"/> value holds, back in art pixel x (sprite.vert repeats this).</summary>
    public static (float Left, float Right) UnpackCutSpan(uint span, float anchorX) =>
        (anchorX + (short)(span & 0xFFFF), anchorX + (short)(span >> 16));

    /// <summary>
    /// Signed distance in art pixels from a point of a wall to the part the cut removes (sprite.glsl cutDistance repeats this): negative
    /// inside it (the shader discards), positive on what stays. <paramref name="x"/> is the art x, <paramref name="height"/> the art
    /// pixels above the wall's base there (<see cref="CutBase"/>). The removed part is everything above <paramref name="stub"/> inside the
    /// window <paramref name="left"/>..<paramref name="right"/>, with its two bottom corners rounded by <paramref name="radius"/>: at the
    /// window's ends the cut line rises from the stub through a quarter circle into a vertical edge.
    /// </summary>
    public static float CutDistance(float x, float height, float stub, float radius, float left, float right)
    {
        var qx = MathF.Min(x - left, right - x);
        var qy = height - stub;
        var wx = radius - qx;
        var wy = radius - qy;
        var outside = MathF.Sqrt(MathF.Max(wx, 0f) * MathF.Max(wx, 0f) + MathF.Max(wy, 0f) * MathF.Max(wy, 0f));
        return outside + MathF.Min(MathF.Max(wx, wy), 0f) - radius;
    }

    /// <summary>
    /// Whether a removed point (<paramref name="d"/> = <see cref="CutDistance"/> there, negative) is part of the cut's cap, the top of
    /// the wall slab the cut lays open, drawn instead of discarded (sprite.glsl cutCap repeats this). A slab is
    /// <see cref="CUT_BASE_OFFSET"/> deep on screen, so its top shows as a band that deep above the cut line. Where the cut rises into a
    /// vertical edge the band is the end face of the standing part, seen only on one side: a north slab's left end, a west slab's right
    /// end; a post shows both.
    /// </summary>
    public static bool CutCap(WallSlot slot, float x, float height, float stub, float radius, float left, float right, float d)
    {
        if (d <= -CUT_BASE_OFFSET)
            return false;
        if (height <= stub + radius || slot == WallSlot.Post)
            return true;
        var nearLeft = x - left < right - x;
        return slot == WallSlot.North ? nearLeft : !nearLeft;
    }

    /// <summary>What the cutaway does with an art pixel of a sprite (sprite.frag, same rules), see <see cref="CutPixelAt"/>.</summary>
    public enum CutPixel : byte
    {
        /// <summary>Drawn as the sprite's art: not cut, the stub, or the cap.</summary>
        Kept,

        /// <summary>Discarded.</summary>
        Removed,

        /// <summary>Removed wall drawn as the outline of its opening (unless it lies over the player's body, see sprite.frag).</summary>
        Outline,
    }

    /// <summary>What the cutaway does with the art pixel at (<paramref name="px"/>, <paramref name="py"/>) of a sprite (sprite.frag, same rule).</summary>
    public static CutPixel CutPixelAt(in SpriteInstance s, float px, float py)
    {
        var stub = s.Cut & 0xFF;
        if (stub == UNCUT)
            return CutPixel.Kept;
        var cx = MathF.Floor(px) + 0.5f;
        var cy = MathF.Floor(py) + 0.5f;
        var anchorX = s.X + s.Width / 2f;
        var slot = CutSlot(s.Cut);
        var height = CutBase(slot, anchorX, s.Y + s.Height - Isopixel.Core.Iso.IsoProjection.TILE_HEIGHT, cx) - cy;
        var (left, right) = UnpackCutSpan(s.CutSpan, anchorX);
        var radius = CutRadius(s.Cut);
        var d = CutDistance(cx, height, stub, radius, left, right);
        if (d >= 0f)
            return CutPixel.Kept;
        var rim = (s.Cut & (1u << 10)) != 0;
        if (rim && CutCap(slot, cx, height, stub, radius, left, right, d))
            return CutPixel.Kept;
        return OpeningOutline(s.Opening, slot, anchorX, cx, height) ? CutPixel.Outline : CutPixel.Removed;
    }

    /// <summary>Whether the cutaway removes the art pixel at (<paramref name="px"/>, <paramref name="py"/>) of a sprite (an opening's outline counts as drawn).</summary>
    public static bool IsCutAway(in SpriteInstance s, float px, float py) => CutPixelAt(s, px, py) == CutPixel.Removed;

    /// <summary>
    /// Packs a wall's opening (<see cref="WallOpening"/>) into <see cref="Opening"/>: bytes 0 and 1 its left and right ends along the edge in
    /// 1/255 steps, bytes 2 and 3 its bottom and top in art pixels above the base. 0 when there is none.
    /// </summary>
    public static uint PackOpening(WallOpening? opening)
    {
        if (opening is not { } o)
            return 0;
        static uint Byte(float v) => (uint)Math.Clamp(MathF.Round(v), 0f, 255f);
        return Byte(o.Left * 255f) | Byte(o.Right * 255f) << 8 | Byte(o.Bottom) << 16 | Byte(o.Top) << 24;
    }

    /// <summary>
    /// Whether the art pixel centre (<paramref name="x"/>, <paramref name="height"/> above the wall's base there) of a wall in
    /// <paramref name="slot"/> anchored at <paramref name="anchorX"/> lies on the 1 px outline just outside its packed
    /// <paramref name="opening"/> (sprite.glsl openingOutline repeats this). Along the edge a front face runs <c>IsoProjection.TILE_HEIGHT</c>
    /// art pixels of screen x per cell, shifted by the slab's depth: a north face from anchor x - CUT_BASE_OFFSET rightward, a west face
    /// from anchor x + CUT_BASE_OFFSET leftward.
    /// </summary>
    public static bool OpeningOutline(uint opening, WallSlot slot, float anchorX, float x, float height)
    {
        if (opening == 0 || slot is not (WallSlot.North or WallSlot.West))
            return false;
        var tile = Isopixel.Core.Iso.IsoProjection.TILE_HEIGHT;
        var along = slot == WallSlot.North ? x - anchorX + CUT_BASE_OFFSET : anchorX + CUT_BASE_OFFSET - x;
        var left = (opening & 0xFF) / 255f * tile;
        var right = ((opening >> 8) & 0xFF) / 255f * tile;
        var bottom = (float)((opening >> 16) & 0xFF);
        var top = (float)(opening >> 24);
        var outside = MathF.Max(MathF.Max(left - along, along - right), MathF.Max(bottom - height, height - top));
        return outside > 0f && outside <= 1f;
    }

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
