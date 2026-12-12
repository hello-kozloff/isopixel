#!/usr/bin/env python3
"""Generates the placeholder character samples/Sample.Character/assets/models/person.glb (glTF 2.0 binary, stdlib only).

Run: python3 eng/gen-test-model.py
A rigged humanoid made of capsules: 7 joints (hips, torso, head, two arms, two legs), every part rigidly weighted to
one joint, vertex colors, a nose so the facing is readable, and three looping clips: "idle" (2 s), "walk" (1 s,
authored for about 1.5 m/s) and "jog" (0.7 s, authored for about 3.5 m/s). Y is up, the character faces +Z, 1 unit is 1 meter (about 1.83 m tall).
Like the sprites it exists to exercise the renderer (skinning, depth, facing), not to look good.
"""
import json
import math
import os
import struct

OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "samples", "Sample.Character", "assets", "models", "person.glb")

JOINT_NAMES = ["hips", "torso", "head", "arm_l", "arm_r", "leg_l", "leg_r"]
PARENTS = [-1, 0, 1, 1, 1, 0, 0]
REST_T = [(0, 0.95, 0), (0, 0.10, 0), (0, 0.52, 0), (0.23, 0.45, 0), (-0.23, 0.45, 0), (0.10, 0, 0), (-0.10, 0, 0)]

SHIRT, SLEEVE, SKIN, NOSE, PANTS = (200, 60, 70), (170, 50, 60), (230, 190, 150), (190, 120, 100), (50, 60, 110)


def joint_world(i):
    x = y = z = 0.0
    while i >= 0:
        t = REST_T[i]
        x, y, z = x + t[0], y + t[1], z + t[2]
        i = PARENTS[i]
    return (x, y, z)


def capsule(cx, cz, y0, y1, r, joint, color, sx=1.0, sz=1.0, segs=10, rings=3):
    """Capsule along Y: cylinder between y0 and y1 (centers of the end spheres) plus hemispheres of radius r."""
    rows = []
    for cap, base_y in ((0, y0), (1, y1)):
        for i in range(rings + 1):
            # Bottom cap runs from the south pole up to its equator, top cap from its equator to the north pole.
            phi = -(math.pi / 2) * (1 - i / rings) if cap == 0 else (math.pi / 2) * (i / rings)
            rows.append((base_y + r * math.sin(phi), r * math.cos(phi), math.sin(phi), math.cos(phi)))
    verts, tris = [], []
    for y, ring_r, ny, nr in rows:
        for k in range(segs):
            th = 2 * math.pi * k / segs
            px, pz = ring_r * math.cos(th) * sx, ring_r * math.sin(th) * sz
            n = (nr * math.cos(th) / sx, ny, nr * math.sin(th) / sz)
            ln = math.sqrt(sum(c * c for c in n))
            verts.append(((cx + px, y, cz + pz), tuple(c / ln for c in n), color, joint))
    for j in range(len(rows) - 1):
        for k in range(segs):
            a, b = j * segs + k, j * segs + (k + 1) % segs
            c, d = (j + 1) * segs + k, (j + 1) * segs + (k + 1) % segs
            tris += [(a, c, b), (b, c, d)]
    return verts, tris


def build_mesh():
    parts = [
        capsule(0, 0, 1.12, 1.40, 0.17, 1, SHIRT, sx=1.0, sz=0.72),
        capsule(0, 0, 1.70, 1.70, 0.13, 2, SKIN),
        capsule(0, 0.14, 1.69, 1.69, 0.035, 2, NOSE, segs=6, rings=2),
        capsule(0.26, 0, 1.12, 1.42, 0.05, 3, SLEEVE, segs=8),
        capsule(-0.26, 0, 1.12, 1.42, 0.05, 4, SLEEVE, segs=8),
        capsule(0.10, 0, 0.12, 0.88, 0.075, 5, PANTS, segs=8),
        capsule(-0.10, 0, 0.12, 0.88, 0.075, 6, PANTS, segs=8),
    ]
    verts, indices = [], []
    for v, t in parts:
        base = len(verts)
        verts += v
        indices += [base + i for tri in t for i in tri]
    return verts, indices


def qaxis(axis, deg):
    h = math.radians(deg) / 2
    s = math.sin(h)
    return (axis[0] * s, axis[1] * s, axis[2] * s, math.cos(h))


def animations():
    walk_keys = 8
    times = [k / walk_keys for k in range(walk_keys + 1)]
    ph = [2 * math.pi * k / walk_keys for k in range(walk_keys + 1)]
    walk = {
        "name": "walk",
        "rot": {
            5: [qaxis((1, 0, 0), 25 * math.sin(p)) for p in ph],
            6: [qaxis((1, 0, 0), -25 * math.sin(p)) for p in ph],
            3: [qaxis((1, 0, 0), -30 * math.sin(p)) for p in ph],
            4: [qaxis((1, 0, 0), 30 * math.sin(p)) for p in ph],
            1: [qaxis((0, 1, 0), 4 * math.sin(p)) for p in ph],
        },
        "trans": {0: [(0, REST_T[0][1] + 0.025 * math.cos(2 * p), 0) for p in ph]},
        "times": times,
    }
    idle_keys = 4
    itimes = [2.0 * k / idle_keys for k in range(idle_keys + 1)]
    ip = [2 * math.pi * k / idle_keys for k in range(idle_keys + 1)]
    idle = {
        "name": "idle",
        "rot": {
            1: [qaxis((1, 0, 0), 1.5 * math.sin(p)) for p in ip],
            3: [qaxis((1, 0, 0), 2.5 * math.sin(p)) for p in ip],
            4: [qaxis((1, 0, 0), -2.5 * math.sin(p)) for p in ip],
        },
        "trans": {0: [(0, REST_T[0][1] + 0.006 * math.sin(p), 0) for p in ip]},
        "times": itimes,
    }
    # Jog: authored for about 3.5 m/s (the player's speed), 0.7 s per cycle (two steps of about 1.2 m), longer swings, a forward lean.
    jog_keys = 8
    jtimes = [0.7 * k / jog_keys for k in range(jog_keys + 1)]
    jp = [2 * math.pi * k / jog_keys for k in range(jog_keys + 1)]
    jog = {
        "name": "jog",
        "rot": {
            5: [qaxis((1, 0, 0), 38 * math.sin(p)) for p in jp],
            6: [qaxis((1, 0, 0), -38 * math.sin(p)) for p in jp],
            3: [qaxis((1, 0, 0), -45 * math.sin(p) - 10) for p in jp],
            4: [qaxis((1, 0, 0), 45 * math.sin(p) - 10) for p in jp],
            1: [qaxis((1, 0, 0), 8) for p in jp],
        },
        "trans": {0: [(0, REST_T[0][1] - 0.03 + 0.045 * math.cos(2 * p), 0) for p in jp]},
        "times": jtimes,
    }
    return [idle, walk, jog]


class Bin:
    def __init__(self):
        self.data = bytearray()
        self.views = []
        self.accessors = []

    def add(self, payload, comp, kind, count, mn=None, mx=None, normalized=False):
        while len(self.data) % 4:
            self.data.append(0)
        self.views.append({"buffer": 0, "byteOffset": len(self.data), "byteLength": len(payload)})
        self.data += payload
        acc = {"bufferView": len(self.views) - 1, "componentType": comp, "count": count, "type": kind}
        if mn is not None:
            acc["min"], acc["max"] = mn, mx
        if normalized:
            acc["normalized"] = True
        self.accessors.append(acc)
        return len(self.accessors) - 1


FLOAT, UBYTE, USHORT = 5126, 5121, 5123


def main():
    verts, indices = build_mesh()
    b = Bin()
    pos = b.add(b"".join(struct.pack("<3f", *v[0]) for v in verts), FLOAT, "VEC3", len(verts),
                [min(v[0][i] for v in verts) for i in range(3)], [max(v[0][i] for v in verts) for i in range(3)])
    nor = b.add(b"".join(struct.pack("<3f", *v[1]) for v in verts), FLOAT, "VEC3", len(verts))
    col = b.add(b"".join(struct.pack("<4B", *v[2], 255) for v in verts), UBYTE, "VEC4", len(verts), normalized=True)
    jnt = b.add(b"".join(struct.pack("<4B", v[3], 0, 0, 0) for v in verts), UBYTE, "VEC4", len(verts))
    wgt = b.add(b"".join(struct.pack("<4f", 1, 0, 0, 0) for _ in verts), FLOAT, "VEC4", len(verts))
    idx = b.add(struct.pack("<%dH" % len(indices), *indices), USHORT, "SCALAR", len(indices))
    ibm = b.add(b"".join(struct.pack("<16f", 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, *(-c for c in joint_world(i)), 1)
                         for i in range(len(JOINT_NAMES))), FLOAT, "MAT4", len(JOINT_NAMES))

    nodes = []
    for i, name in enumerate(JOINT_NAMES):
        node = {"name": name, "translation": list(REST_T[i])}
        kids = [j for j, p in enumerate(PARENTS) if p == i]
        if kids:
            node["children"] = kids
        nodes.append(node)
    nodes.append({"name": "body", "mesh": 0, "skin": 0})

    anims = []
    for a in animations():
        t_acc = b.add(struct.pack("<%df" % len(a["times"]), *a["times"]), FLOAT, "SCALAR", len(a["times"]), [a["times"][0]], [a["times"][-1]])
        samplers, channels = [], []
        for joint, quats in a["rot"].items():
            out = b.add(b"".join(struct.pack("<4f", *q) for q in quats), FLOAT, "VEC4", len(quats))
            samplers.append({"input": t_acc, "output": out, "interpolation": "LINEAR"})
            channels.append({"sampler": len(samplers) - 1, "target": {"node": joint, "path": "rotation"}})
        for joint, ts in a["trans"].items():
            out = b.add(b"".join(struct.pack("<3f", *t) for t in ts), FLOAT, "VEC3", len(ts))
            samplers.append({"input": t_acc, "output": out, "interpolation": "LINEAR"})
            channels.append({"sampler": len(samplers) - 1, "target": {"node": joint, "path": "translation"}})
        anims.append({"name": a["name"], "samplers": samplers, "channels": channels})

    doc = {
        "asset": {"version": "2.0", "generator": "isopixel eng/gen-test-model.py"},
        "scene": 0,
        "scenes": [{"nodes": [0, len(JOINT_NAMES)]}],
        "nodes": nodes,
        "skins": [{"joints": list(range(len(JOINT_NAMES))), "inverseBindMatrices": ibm, "skeleton": 0}],
        "meshes": [{"name": "person", "primitives": [{
            "attributes": {"POSITION": pos, "NORMAL": nor, "COLOR_0": col, "JOINTS_0": jnt, "WEIGHTS_0": wgt},
            "indices": idx, "material": 0}]}],
        "materials": [{"name": "vertex_color", "pbrMetallicRoughness": {"baseColorFactor": [1, 1, 1, 1], "metallicFactor": 0.0, "roughnessFactor": 1.0}}],
        "animations": anims,
        "accessors": b.accessors,
        "bufferViews": b.views,
        "buffers": [{"byteLength": len(b.data)}],
    }
    js = json.dumps(doc, separators=(",", ":")).encode()
    js += b" " * (-len(js) % 4)
    binary = bytes(b.data) + b"\0" * (-len(b.data) % 4)
    total = 12 + 8 + len(js) + 8 + len(binary)
    os.makedirs(os.path.dirname(OUT), exist_ok=True)
    with open(OUT, "wb") as f:
        f.write(struct.pack("<4sII", b"glTF", 2, total))
        f.write(struct.pack("<I4s", len(js), b"JSON") + js)
        f.write(struct.pack("<I4s", len(binary), b"BIN\0") + binary)
    print("wrote", OUT, total, "bytes,", len(verts), "vertices,", len(indices) // 3, "triangles")


main()
