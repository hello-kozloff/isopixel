#!/usr/bin/env python3
"""Generates the original placeholder sprites in samples/Sample.Character/assets/test (RGBA8, non-interlaced PNG, stdlib only).

Run: python3 eng/gen-test-sprites.py
The art is procedural and deliberately plain: it exists to exercise the renderer (tile diamond fit, depth order,
atlas packing), not to look good. Real content comes with the M7 content pipeline.
"""
import os
import struct
import zlib

OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "samples", "Sample.Character", "assets", "test")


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


def hash2(x, y, seed):
    h = (x * 374761393 + y * 668265263 + seed * 2147483647) & 0xFFFFFFFF
    h = ((h ^ (h >> 13)) * 1274126177) & 0xFFFFFFFF
    return (h ^ (h >> 16)) & 0xFFFF


def canvas(w, h):
    return [0] * (w * h * 4)


def put(px, w, x, y, rgb, a=255):
    i = (y * w + x) * 4
    px[i : i + 4] = [rgb[0], rgb[1], rgb[2], a]


def shade(rgb, k):
    return tuple(max(0, min(255, int(c * k))) for c in rgb)


def in_diamond(x, y, w, h, y0=0):
    """Pixel center inside the 2:1 diamond spanning width w and height h starting at row y0."""
    cx = w / 2.0
    cy = y0 + h / 2.0
    return abs(x + 0.5 - cx) / (w / 2.0) + abs(y + 0.5 - cy) / (h / 2.0) <= 1.0


def floor_tile(name, base, seed, noise):
    w, h = 64, 32
    px = canvas(w, h)
    for y in range(h):
        for x in range(w):
            if in_diamond(x, y, w, h):
                n = (hash2(x, y, seed) % 100) / 100.0
                k = 1.0 - noise + noise * 2 * n
                edge = abs(x + 0.5 - w / 2.0) / (w / 2.0) + abs(y + 0.5 - h / 2.0) / (h / 2.0)
                if edge > 0.93:
                    k *= 0.8  # darker rim so tile borders read
                put(px, w, x, y, shade(base, k))
    write_png(name, w, h, px)


def block(name, top, left, right):
    """Cube whose footprint is one tile: 64 wide, 96 high walls plus the 32 high diamond = 128 tall."""
    w, hgt, wall = 64, 128, 96
    px = canvas(w, hgt)
    for y in range(hgt):
        for x in range(w):
            if in_diamond(x, y, w, 32, 0):
                put(px, w, x, y, shade(top, 0.9 + 0.1 * ((x // 4 + y // 4) % 2)))
                continue
            # side faces: below the top diamond's lower edges, down to the ground diamond's lower edges
            t = abs(x + 0.5 - w / 2.0) / (w / 2.0)  # 0 center, 1 side
            upper = 16 + 16 * t  # lower edge of the top diamond
            lower = upper + wall
            if upper <= y + 0.5 < lower:
                base = left if x < w // 2 else right
                brick = 0.9 + 0.1 * (((y // 8) + (x // 16)) % 2)
                put(px, w, x, y, shade(base, brick))
    write_png(name, w, hgt, px)


def solid_sprite(name, solid, base, pattern, top_k=1.0):
    """Renders a one-tile structure into a 64x128 sprite (cell top corner at 32, 96) by marching the view ray.

    solid(u, v, h): u runs along world +x and v along world +y inside the cell (0..1), h is height in pixels (0..96).
    pattern(u, v, h, face): brightness factor 0.8..1.1; face is 'top', 'u' (faces +x, down-right) or 'v' (faces +y, down-left).
    A pixel sees the nearest solid point of its ray: the one with the largest h.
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
                elif not solid(u + 0.03, v, h):
                    face, k = "u", 0.8
                else:
                    face, k = "v", 0.62
                put(px, w, x, y, shade(base, k * pattern(u, v, h, face)))
                break
    write_png(name, w, hgt, px)


def brick(u, v, h, face, top_as="v"):
    # The top face repeats the brick of the front face it continues: the ray march classifies the last 1.5 px under the top edge as
    # top, and a flat top band showed as a thin line between stacked storeys.
    if face == "top":
        face = top_as
    along = u if face == "v" else v
    row = int(h // 8)
    col = int((along * 64 + (row % 2) * 8) // 16)
    return 0.92 + 0.12 * ((row + col) % 2)


def brick_w(u, v, h, face):
    return brick(u, v, h, face, "u")


def wall_sprites(suffix, thick, door):
    def n(u, v, h):
        return 0 <= h < 96 and v < thick and not (door and 0.08 < u < 0.92 and h < 82)

    def west(u, v, h):
        return 0 <= h < 96 and u < thick and not (door and 0.08 < v < 0.92 and h < 82)

    # The top face takes the shade of the side face, so stacked storeys show no lit cap line between them.
    solid_sprite("wall_%s_n.png" % suffix, n, (190, 150, 120) if not door else (150, 110, 80), brick, 0.62)
    solid_sprite("wall_%s_w.png" % suffix, west, (190, 150, 120) if not door else (150, 110, 80), brick_w, 0.8)


def window_sprites():
    """Wall with a window: an opening (no glass drawn, sight passes) split by a cross bar, 0.7 m wide, sill at 36 px (0.92 m), lintel
    at 80 px (2.04 m). Scale: 1 tile = 1 m, 1 m of height = 39.2 px (a 96 px storey is 2.45 m, the person 1.83 m = 72 px)."""

    def opening(along, h):
        inside = 0.15 < along < 0.85 and 36 <= h < 80
        bar = abs(along - 0.5) < 0.03 or 56 <= h < 60
        return inside and not bar

    def n(u, v, h):
        return 0 <= h < 96 and v < 0.12 and not opening(u, h)

    def west(u, v, h):
        return 0 <= h < 96 and u < 0.12 and not opening(v, h)

    solid_sprite("wall_window_n.png", n, (190, 150, 120), brick, 0.62)
    solid_sprite("wall_window_w.png", west, (190, 150, 120), brick_w, 0.8)


def wall_head():
    """West wall segment of the north-west corner cell: the corner square belongs to the north wall's sprite, so this one starts after it
    (both sprites draw the same cell, and the west slab's inner face inside the corner square would paint over the north wall)."""

    def head(u, v, h):
        return 0 <= h < 96 and u < 0.12 and v >= 0.12

    solid_sprite("wall_brick_w_head.png", head, (190, 150, 120), brick_w, 0.8)


def wall_post():
    """The corner square of two walls, for the house corner that has no wall of its own."""

    def post(u, v, h):
        return 0 <= h < 96 and u < 0.12 and v < 0.12

    solid_sprite("wall_post.png", post, (190, 150, 120), brick_w, 0.8)


def water_tile(name):
    """Water: a blue diamond with pale ripples, darker toward its rim."""
    w, h = 64, 32
    px = canvas(w, h)
    for y in range(h):
        for x in range(w):
            if in_diamond(x, y, w, h):
                ripple = 1.12 if (hash2(x // 6, y // 2, 11) % 7 == 0 and (x + y) % 3 == 0) else 1.0
                edge = abs(x + 0.5 - w / 2.0) / (w / 2.0) + abs(y + 0.5 - h / 2.0) / (h / 2.0)
                k = ripple * (0.82 if edge > 0.93 else 1.0)
                put(px, w, x, y, shade((52, 112, 190), k))
    write_png(name, w, h, px)


def item_sprite(name, w, h, parts):
    """A small ground item; parts are (x0, y0, x1, y1, rgb) boxes, later boxes paint over earlier ones."""
    px = canvas(w, h)
    for x0, y0, x1, y1, rgb in parts:
        for y in range(y0, y1):
            for x in range(x0, x1):
                put(px, w, x, y, rgb[:3], rgb[3] if len(rgb) > 3 else 255)
    write_png(name, w, h, px)


def stairs_sprite(name, axis, sign):
    steps = 6

    def solid(u, v, h):
        t = (u if axis == "x" else v)
        t = t if sign > 0 else 1 - t
        return 0 <= h < (int(t * steps) + 1) * 96.0 / steps

    def pattern(u, v, h, face):
        t = (u if axis == "x" else v)
        t = t if sign > 0 else 1 - t
        return 0.9 + 0.2 * (int(t * steps) % 2) if face == "top" else 0.95

    solid_sprite(name, solid, (170, 130, 90), pattern)


def flight_sprite(name, sign, segment, segments=3, steps_per=4):
    """One cell of a flight of `segments` cells along x that climbs one storey (96 px): steps of 96 / (segments * steps_per) px, solid
    below. Scale: 1 m = 39.2 px, so a 3 cell flight of 12 steps rises 20 cm per step over 25 cm treads."""
    total = segments * steps_per

    def solid(u, v, h):
        t = u if sign > 0 else 1 - u
        return 0 <= h < (segment * steps_per + int(t * steps_per) + 1) * 96.0 / total

    def pattern(u, v, h, face):
        t = u if sign > 0 else 1 - u
        return 0.9 + 0.2 * (int(t * steps_per) % 2) if face == "top" else 0.95

    solid_sprite(name, solid, (170, 130, 90), pattern)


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


def main():
    os.makedirs(OUT, exist_ok=True)
    floor_tile("grass_a.png", (88, 150, 70), 1, 0.10)
    floor_tile("grass_b.png", (80, 140, 64), 2, 0.12)
    floor_tile("grass_c.png", (96, 158, 76), 3, 0.08)
    floor_tile("dirt.png", (130, 96, 64), 4, 0.15)
    floor_tile("stone.png", (140, 140, 148), 5, 0.06)
    block("block_brick.png", (190, 150, 120), (150, 90, 70), (120, 70, 55))
    block("block_stone.png", (170, 170, 176), (120, 122, 130), (92, 94, 102))
    floor_tile("floor_wood.png", (176, 132, 84), 6, 0.07)
    floor_tile("sand.png", (222, 200, 140), 7, 0.08)
    water_tile("water.png")
    item_sprite("item_apple.png", 10, 10, [(2, 3, 8, 9, (200, 40, 40)), (3, 2, 7, 3, (200, 40, 40)), (5, 0, 6, 3, (90, 60, 30)), (6, 1, 8, 2, (60, 150, 60))])
    item_sprite("item_plank.png", 16, 8, [(0, 2, 16, 7, (176, 132, 84)), (0, 2, 16, 3, (200, 156, 108)), (4, 4, 5, 5, (130, 96, 60)), (11, 5, 12, 6, (130, 96, 60))])
    item_sprite("item_can.png", 8, 12, [(1, 2, 7, 11, (170, 170, 180)), (1, 1, 7, 2, (210, 210, 220)), (1, 5, 7, 8, (190, 70, 60)), (1, 11, 7, 12, (130, 130, 140))])
    item_sprite("item_key.png", 12, 8, [(0, 1, 5, 5, (230, 190, 60)), (1, 2, 4, 4, (0, 0, 0, 0)), (5, 2, 12, 4, (230, 190, 60)), (9, 4, 10, 7, (230, 190, 60)), (11, 4, 12, 6, (230, 190, 60))])
    wall_sprites("brick", 0.12, False)
    wall_sprites("door", 0.12, True)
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


main()
