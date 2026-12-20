#!/usr/bin/env python3
"""Generates the placeholder sprites in samples/Sample.Character/assets/test (RGBA8, non-interlaced PNG, stdlib only).

Run: python3 eng/gen-test-sprites.py

Floors, walls, blocks and stairs are textured with Kenney's "Retro Textures Fantasy" (CC0, www.kenney.nl), vendored in
eng/assets/kenney-retro-textures-fantasy. Those are flat 2D textures (64 px = 1 m); this script projects them onto the
isometric shapes: a floor texture onto the 2:1 tile diamond, a wall texture onto the faces of the ray-marched solids. The
geometry (and so every alpha mask the engine and the tests read) is unchanged from the procedural placeholders; only the
colour comes from the textures. Items and the person stay procedural (the pack has no sprites for them).
"""
import os
import struct
import zlib

HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.path.join(HERE, "..", "samples", "Sample.Character", "assets", "test")
SRC = os.path.join(HERE, "assets", "kenney-retro-textures-fantasy")


# --- PNG I/O ---------------------------------------------------------------------------------------------------------


def write_png(name, width, height, pixels):
    raw = bytearray()
    for y in range(height):
        raw.append(0)  # filter: none
        raw.extend(pixels[y * width * 4 : (y + 1) * width * 4])

    def chunk(kind, data):
        body = kind + data
        return struct.pack(">I", len(data)) + body + struct.pack(">I", zlib.crc32(body) & 0xFFFFFFFF)

    png = b"\x89PNG\r\n\x1a\n"
    png += chunk(b"IHDR", struct.pack(">IIBBBBB", width, height, 8, 6, 0, 0, 0))
    png += chunk(b"IDAT", zlib.compress(bytes(raw), 9))
    png += chunk(b"IEND", b"")
    with open(os.path.join(OUT, name), "wb") as f:
        f.write(png)


def read_png(path):
    """Decodes an 8-bit non-interlaced PNG (grey, RGB, palette, grey+alpha, RGBA) to (width, height, RGBA bytes)."""
    with open(path, "rb") as f:
        data = f.read()
    if data[:8] != b"\x89PNG\r\n\x1a\n":
        raise ValueError(path + ": not a PNG")
    pos, idat, palette, trns = 8, bytearray(), None, None
    while pos < len(data):
        (length,) = struct.unpack(">I", data[pos : pos + 4])
        kind, body = data[pos + 4 : pos + 8], data[pos + 8 : pos + 8 + length]
        pos += 12 + length
        if kind == b"IHDR":
            width, height, depth, ctype, _, _, interlace = struct.unpack(">IIBBBBB", body)
            if depth != 8 or interlace:
                raise ValueError(path + ": only 8-bit non-interlaced PNGs")
        elif kind == b"PLTE":
            palette = body
        elif kind == b"tRNS":
            trns = body
        elif kind == b"IDAT":
            idat += body
    channels = {0: 1, 2: 3, 3: 1, 4: 2, 6: 4}[ctype]
    stride = width * channels
    raw = zlib.decompress(bytes(idat))
    rows, prev = [], bytearray(stride)
    for y in range(height):
        f, line = raw[y * (stride + 1)], bytearray(raw[y * (stride + 1) + 1 : (y + 1) * (stride + 1)])
        for i in range(stride):
            a = line[i - channels] if i >= channels else 0
            b, c = prev[i], prev[i - channels] if i >= channels else 0
            if f == 1:
                line[i] = (line[i] + a) & 255
            elif f == 2:
                line[i] = (line[i] + b) & 255
            elif f == 3:
                line[i] = (line[i] + (a + b) // 2) & 255
            elif f == 4:
                p = a + b - c
                pa, pb, pc = abs(p - a), abs(p - b), abs(p - c)
                line[i] = (line[i] + (a if pa <= pb and pa <= pc else b if pb <= pc else c)) & 255
        rows.append(line)
        prev = line
    out = bytearray()
    for line in rows:
        for x in range(width):
            px = line[x * channels : (x + 1) * channels]
            if ctype == 6:
                out += px
            elif ctype == 2:
                out += px + b"\xff"
            elif ctype == 0:
                out += bytes((px[0], px[0], px[0], 255))
            elif ctype == 4:
                out += bytes((px[0], px[0], px[0], px[1]))
            else:
                i = px[0]
                out += palette[i * 3 : i * 3 + 3] + bytes((trns[i] if trns is not None and i < len(trns) else 255,))
    return width, height, out


# --- textures ----------------------------------------------------------------------------------------------------------


class Texture:
    def __init__(self, name):
        self.name = name
        self.w, self.h, self.px = read_png(os.path.join(SRC, name + ".png"))

    def box(self, s, t, fs=1.0, ft=1.0, wrap=True):
        """Average of the texels under a box of fs x ft texels centred on (s, t): a cheap prefilter for the 2..4x minification
        of the projection. Returns (r, g, b, a) with the colour weighted by alpha."""
        s0, s1 = int(s - fs / 2 + 0.5), max(int(s - fs / 2 + 0.5) + 1, int(s + fs / 2 + 0.5))
        t0, t1 = int(t - ft / 2 + 0.5), max(int(t - ft / 2 + 0.5) + 1, int(t + ft / 2 + 0.5))
        r = g = b = a = n = 0
        for ty in range(t0, t1):
            for sx in range(s0, s1):
                if wrap:
                    xx, yy = sx % self.w, ty % self.h
                else:
                    xx, yy = min(max(sx, 0), self.w - 1), min(max(ty, 0), self.h - 1)
                i = (yy * self.w + xx) * 4
                al = self.px[i + 3]
                r += self.px[i] * al
                g += self.px[i + 1] * al
                b += self.px[i + 2] * al
                a += al
                n += 1
        if a == 0:
            return (0, 0, 0, 0)
        return (r / a, g / a, b / a, a / n)


_cache = {}


def tex(name):
    if name not in _cache:
        _cache[name] = Texture(name)
    return _cache[name]


def canvas(w, h):
    return [0] * (w * h * 4)


def put(px, w, x, y, rgb, a=255):
    i = (y * w + x) * 4
    px[i : i + 4] = [rgb[0], rgb[1], rgb[2], a]


def shade(rgb, k):
    return tuple(max(0, min(255, int(c * k + 0.5))) for c in rgb[:3])


def over(top, bottom):
    """Alpha-composites a texel (r, g, b, a) over an opaque colour."""
    a = top[3] / 255.0
    return tuple(top[i] * a + bottom[i] * (1 - a) for i in range(3))


def in_diamond(x, y, w, h, y0=0):
    """Pixel center inside the 2:1 diamond spanning width w and height h starting at row y0."""
    cx = w / 2.0
    cy = y0 + h / 2.0
    return abs(x + 0.5 - cx) / (w / 2.0) + abs(y + 0.5 - cy) / (h / 2.0) <= 1.0


# --- floors ------------------------------------------------------------------------------------------------------------


def floor_tile(name, texture, offset=(0, 0), k=1.0, rotate=False, overlay=None):
    """Projects a 64x64 texture (1 m) onto the 64x32 tile diamond: u (world +x) runs down-right, v (world +y) down-left. A screen
    pixel covers about 2x2 texels, hence the 2x2 box filter."""
    w, h = 64, 32
    t = tex(texture)
    o = tex(overlay) if overlay else None
    px = canvas(w, h)
    for y in range(h):
        for x in range(w):
            if not in_diamond(x, y, w, h):
                continue
            a = (x + 0.5 - 32) / 32.0  # u - v
            b = (y + 0.5) / 16.0  # u + v
            u, v = (a + b) / 2, (b - a) / 2
            s, q = (v, u) if rotate else (u, v)
            s, q = s * t.w + offset[0], q * t.h + offset[1]
            rgb = t.box(s, q, 2, 2)
            if o is not None:
                rgb = over(o.box(s, q, 2, 2), rgb)
            put(px, w, x, y, shade(rgb, k))
    write_png(name, w, h, px)


# --- solids ------------------------------------------------------------------------------------------------------------


def solid_sprite(name, solid, paint, top_k=1.0, side=None):
    """Renders a one-tile structure into a 64x128 sprite (cell top corner at 32, 96) by marching the view ray.

    solid(u, v, h): u runs along world +x and v along world +y inside the cell (0..1), h is height in pixels (0..96).
    paint(u, v, h, face): the texel colour (r, g, b); face is 'top', 'u' (faces +x, down-right) or 'v' (faces +y, down-left).
    The face shade (top_k, 0.8, 0.62) multiplies it. A pixel sees the nearest solid point of its ray: the one with the largest h.
    side ('u' or 'v'): a wall slab whose only side face is that one. Its ends join the next wall's slab, so they show no end face (the
    march would take the last 0.03 of a north slab before the cell's +x edge, and a west slab's +y end, for a lit end face: a light or
    dark stripe with the texture running the other way at every tile seam).
    """
    w, hgt = 64, 128
    px = canvas(w, hgt)
    for y in range(hgt):
        for x in range(w):
            a = (x + 0.5 - 32) / 32.0  # u - v
            for h10 in range(960, -1, -5):
                h = h10 / 10.0
                b = (y + 0.5 - 96 + h) / 16.0  # u + v
                u, v = (a + b) / 2, (b - a) / 2
                if not (0 <= u < 1 and 0 <= v < 1) or not solid(u, v, h):
                    continue
                if not solid(u, v, h + 1.5):
                    face, k = "top", top_k
                elif side is not None:
                    face, k = side, (0.8 if side == "u" else 0.62)
                elif u + 0.03 >= 1 or not solid(u + 0.03, v, h):  # the cell's +x edge is open: solids ignore the cell bounds
                    face, k = "u", 0.8
                else:
                    face, k = "v", 0.62
                put(px, w, x, y, shade(paint(u, v, h, face), k))
                break
    write_png(name, w, hgt, px)


def wall_texel(texture, along, h):
    """A 64x128 wall texture (1 m wide, 2 m tall) stretched over one 96 px storey: the texture's top row at h = 96."""
    t = tex(texture)
    return t.box(along * t.w, (96 - h) / 96.0 * t.h, 2, 1.4)


def faced(side, top=None, top_as="v"):
    """A paint function: side texture on the u and v faces (running along v and u), top texture (a floor) on the top face, or,
    with top None, the side texture continued over the top, as the face named by top_as. The ray march classifies the last
    1.5 px under a top edge as top, and a flat top band showed as a thin line between stacked storeys."""

    def paint(u, v, h, face):
        if face == "top":
            if top is not None:
                t = tex(top)
                return t.box(u * t.w, v * t.h, 2, 2)
            face = top_as
        return wall_texel(side, u if face == "v" else v, h)

    return paint


WALL = "wall_brick_sand_center"
# Depth of a wall slab in tiles. On screen its top face is 32 * WALL_THICK art px deep: SpriteInstance.CUT_BASE_OFFSET must match.
WALL_THICK = 0.05
WOOD = "floor_wood_planks"


def wall_sprites(prefix, texture, thick=WALL_THICK):
    def n(u, v, h):
        return 0 <= h < 96 and v < thick

    def west(u, v, h):
        return 0 <= h < 96 and u < thick

    # The top face takes the shade of the side face, so stacked storeys show no lit cap line between them.
    solid_sprite(prefix + "_n.png", n, faced(texture, None, "v"), 0.62, side="v")
    solid_sprite(prefix + "_w.png", west, faced(texture, None, "u"), 0.8, side="u")
    joint_sprites(prefix, west, faced(texture, None, "u"), faced(texture, None, "u"), thick)


def joint_sprites(prefix, west, paint_west, paint_post, thick=WALL_THICK):
    """The two sprites the mesher joins wall corners with (tile fields spriteCorner and spritePost):
    <prefix>_w_corner: the west slab without the corner square, drawn when the same cell also has a north wall (the inner corner; the
    square belongs to the north slab, and the full west slab's inner face inside it would paint over the north wall);
    <prefix>_post: the corner square alone, drawn in the empty cell whose corner closes an outer corner of a west wall and a north wall."""

    def corner(u, v, h):
        return west(u, v, h) and v >= thick

    def post(u, v, h):
        return 0 <= h < 96 and u < thick and v < thick

    solid_sprite(prefix + "_w_corner.png", corner, paint_west, 0.8, side="u")
    solid_sprite(prefix + "_post.png", post, paint_post, 0.8)


def door_sprites():
    """Doorway 0.84 m wide and 82 px (2.09 m) high: the posts and the head of the opening carry Kenney's wooden door frame, the
    wall above it is brick."""

    def frame(along, h):
        t = tex("door_wood_frame")
        if h < 82:
            return t.box(along * t.w, (82 - h) / 82.0 * (t.h - 6) + 6, 1.6, 1.4, wrap=False)
        if h < 88:
            return t.box(along * t.w, (88 - h) / 6.0 * 5, 1.6, 1, wrap=False)
        return None

    def painter(top_as):
        def paint(u, v, h, face):
            if face == "top":
                face = top_as
            along = u if face == "v" else v
            texel = frame(along, h)
            if texel is not None and texel[3] >= 128:
                return texel
            return wall_texel(WALL, along, h)

        return paint

    def n(u, v, h):
        return 0 <= h < 96 and v < WALL_THICK and not (0.08 < u < 0.92 and h < 82)

    def west(u, v, h):
        return 0 <= h < 96 and u < WALL_THICK and not (0.08 < v < 0.92 and h < 82)

    solid_sprite("wall_door_n.png", n, painter("v"), 0.62, side="v")
    solid_sprite("wall_door_w.png", west, painter("u"), 0.8, side="u")
    joint_sprites("wall_door", west, painter("u"), faced(WALL, None, "u"))


def window_sprites():
    """Wall with a window: a dark wooden frame 20 px (0.62 m) wide, centred on the edge, from 38 px (0.97 m) to 74 px (1.89 m) above the
    floor, split in four panes by a cross (no glass drawn, sight passes), with a pale roller blind over its top 10 px.
    Scale: 1 tile = 1 m = 32 px along a wall, 1 m of height = 39.2 px (a 96 px storey is 2.45 m, the person 1.83 m = 72 px).
    tiles.json repeats the outline as the tile's opening."""
    left, right, bottom, top = 6 / 32.0, 26 / 32.0, 38, 74
    frame, half_bar, sill, blind = 2 / 32.0, 0.5 / 32.0, 4, 64.5  # a bar also shows its side, 1 to 2 px more
    wood, cloth = (44, 34, 30), (250, 238, 222)

    def opening(along, h):
        inside = left + frame <= along < right - frame and bottom + sill <= h < blind
        bar = abs(along - 0.5) < half_bar or 55.5 <= h < 57
        return inside and not bar

    def blind_shade(h):
        if h >= 72:
            return 1.0  # the roller, lit from above
        if h >= 70.5:
            return 0.74  # its shadow on the cloth
        if h >= 66:
            return 0.82 + (70.5 - h) / 4.5 * 0.14
        return 0.74  # the hem

    def painter(top_as):
        def paint(u, v, h, face):
            if face == "top":
                face = top_as
            along = u if face == "v" else v
            if left <= along < right and bottom <= h < top:
                return shade(cloth, blind_shade(h)) if h >= blind else wood
            return wall_texel(WALL, along, h)

        return paint

    def n(u, v, h):
        return 0 <= h < 96 and v < WALL_THICK and not opening(u, h)

    def west(u, v, h):
        return 0 <= h < 96 and u < WALL_THICK and not opening(v, h)

    solid_sprite("wall_window_n.png", n, painter("v"), 0.62, side="v")
    solid_sprite("wall_window_w.png", west, painter("u"), 0.8, side="u")
    joint_sprites("wall_window", west, painter("u"), faced(WALL, None, "u"))


def wall_head():
    """West wall segment of the north-west corner cell: the corner square belongs to the north wall's sprite, so this one starts after it
    (both sprites draw the same cell, and the west slab's inner face inside the corner square would paint over the north wall)."""

    def head(u, v, h):
        return 0 <= h < 96 and u < WALL_THICK and v >= WALL_THICK

    solid_sprite("wall_brick_w_head.png", head, faced(WALL, None, "u"), 0.8)


def wall_post():
    """The corner square of two walls, for the house corner that has no wall of its own."""

    def post(u, v, h):
        return 0 <= h < 96 and u < WALL_THICK and v < WALL_THICK

    solid_sprite("wall_post.png", post, faced(WALL, None, "u"), 0.8)


def block(name, side, top):
    """Cube whose footprint is one tile: 64 wide, 96 high walls plus the 32 high diamond = 128 tall."""

    def cube(u, v, h):
        return 0 <= h < 96

    solid_sprite(name, cube, faced(side, top))


def water_tile(name):
    """Water: Kenney's water texture with pale ripples, darker toward its rim so the coast reads."""
    w, h = 64, 32
    t = tex("floor_ground_water")
    px = canvas(w, h)
    for y in range(h):
        for x in range(w):
            if in_diamond(x, y, w, h):
                a = (x + 0.5 - 32) / 32.0
                b = (y + 0.5) / 16.0
                u, v = (a + b) / 2, (b - a) / 2
                edge = abs(x + 0.5 - w / 2.0) / (w / 2.0) + abs(y + 0.5 - h / 2.0) / (h / 2.0)
                put(px, w, x, y, shade(t.box(u * t.w, v * t.h, 2, 2), 0.88 if edge > 0.93 else 1.0))
    write_png(name, w, h, px)


def stairs_sprite(name, axis, sign):
    steps = 6

    def solid(u, v, h):
        t = (u if axis == "x" else v)
        t = t if sign > 0 else 1 - t
        return 0 <= h < (int(t * steps) + 1) * 96.0 / steps

    solid_sprite(name, solid, faced(WOOD, WOOD))


def flight_sprite(name, sign, segment, segments=3, steps_per=4):
    """One cell of a flight of segments cells along x that climbs one storey (96 px): steps of 96 / (segments * steps_per) px, solid
    below. Scale: 1 m = 39.2 px, so a 3 cell flight of 12 steps rises 20 cm per step over 25 cm treads."""
    total = segments * steps_per

    def solid(u, v, h):
        t = u if sign > 0 else 1 - u
        return 0 <= h < (segment * steps_per + int(t * steps_per) + 1) * 96.0 / total

    solid_sprite(name, solid, faced(WOOD, WOOD))


# --- procedural (no counterpart in the texture pack) -------------------------------------------------------------------


def item_sprite(name, w, h, parts):
    """A small ground item; parts are (x0, y0, x1, y1, rgb) boxes, later boxes paint over earlier ones."""
    px = canvas(w, h)
    for x0, y0, x1, y1, rgb in parts:
        for y in range(y0, y1):
            for x in range(x0, x1):
                put(px, w, x, y, rgb[:3], rgb[3] if len(rgb) > 3 else 255)
    write_png(name, w, h, px)


def legs(step, x, y):
    """Walk frames: legs spread (step 1) or crossed over (step -1), widening with height above the feet."""
    if y < 33:
        return 4 <= x < 12
    spread = (y - 32) // 2
    left = 4 + (spread if step > 0 else -spread // 2)
    right = 10 - (spread if step > 0 else -spread // 2)
    return left <= x < left + 2 or right <= x < right + 2


def person(name, step=0):
    w, h = 16, 40
    px = canvas(w, h)
    skin, shirt, pants = (230, 190, 150), (200, 60, 70), (50, 60, 110)
    for y in range(h):
        for x in range(w):
            if 2 <= y < 10 and 4 <= x < 12:
                put(px, w, x, y, skin)
            elif 10 <= y < 26 and 3 <= x < 13:
                put(px, w, x, y, shirt)
            elif 26 <= y < 40 and 4 <= x < 12 and not (7 <= x < 9 and y > 32) and step == 0:
                put(px, w, x, y, pants)
            elif 26 <= y < 40 and step != 0 and legs(step, x, y):
                put(px, w, x, y, pants)
    write_png(name, w, h, px)


# --- the rest of the pack: every floor and wall texture as an extra tile, sprites k_<texture> (k_<texture>_n / _w for walls),
# registered in assets/defs/tiles.json under the same names -------------------------------------------------------------

EXTRA_FLOORS = sorted(f[:-4] for f in os.listdir(SRC) if f.startswith("floor_") and f.endswith(".png"))
EXTRA_WALLS = sorted(f[:-4] for f in os.listdir(SRC) if f.startswith("wall_") and f.endswith(".png"))


def main():
    os.makedirs(OUT, exist_ok=True)
    floor_tile("grass_a.png", "floor_ground_grass")
    floor_tile("grass_b.png", "floor_ground_grass", offset=(32, 32), k=0.97)
    floor_tile("grass_c.png", "floor_ground_grass", rotate=True, k=1.03)
    floor_tile("dirt.png", "floor_ground_dirt")
    floor_tile("stone.png", "floor_stone")
    block("block_brick.png", WALL, "floor_tiles_sand_large")
    block("block_stone.png", "wall_stone", "floor_stone_pattern")
    floor_tile("floor_wood.png", WOOD)
    floor_tile("sand.png", "floor_ground_sand")
    water_tile("water.png")
    item_sprite("item_apple.png", 10, 10, [(2, 3, 8, 9, (200, 40, 40)), (3, 2, 7, 3, (200, 40, 40)), (5, 0, 6, 3, (90, 60, 30)), (6, 1, 8, 2, (60, 150, 60))])
    item_sprite("item_plank.png", 16, 8, [(0, 2, 16, 7, (176, 132, 84)), (0, 2, 16, 3, (200, 156, 108)), (4, 4, 5, 5, (130, 96, 60)), (11, 5, 12, 6, (130, 96, 60))])
    item_sprite("item_can.png", 8, 12, [(1, 2, 7, 11, (170, 170, 180)), (1, 1, 7, 2, (210, 210, 220)), (1, 5, 7, 8, (190, 70, 60)), (1, 11, 7, 12, (130, 130, 140))])
    item_sprite("item_key.png", 12, 8, [(0, 1, 5, 5, (230, 190, 60)), (1, 2, 4, 4, (0, 0, 0, 0)), (5, 2, 12, 4, (230, 190, 60)), (9, 4, 10, 7, (230, 190, 60)), (11, 4, 12, 6, (230, 190, 60))])
    wall_sprites("wall_brick", WALL)
    door_sprites()
    wall_post()
    wall_head()
    window_sprites()
    stairs_sprite("stairs_px.png", "x", 1)
    stairs_sprite("stairs_nx.png", "x", -1)
    stairs_sprite("stairs_py.png", "y", 1)
    stairs_sprite("stairs_ny.png", "y", -1)
    for segment in range(3):
        flight_sprite("stairs_px_%d.png" % segment, 1, segment)
        flight_sprite("stairs_nx_%d.png" % segment, -1, segment)
    person("person.png")
    person("person_walk_0.png", 1)
    person("person_walk_1.png", -1)
    for name in EXTRA_FLOORS:
        if name == "floor_ground_grass_overlay":  # a grass border with a transparent centre: laid over dirt
            floor_tile("k_%s.png" % name, "floor_ground_dirt", overlay=name)
        else:
            floor_tile("k_%s.png" % name, name)
    for name in EXTRA_WALLS:
        wall_sprites("k_" + name, name)


main()
