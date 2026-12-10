#version 450
// Instanced sprite quads. One instance = one sprite, read from a storage buffer (no vertex buffers).
// Positions are in iso art pixels (see Game.Core.Iso.IsoProjection); zoom is device pixels per art pixel.

struct Sprite {
    vec2 pos;      // top-left of the quad, art pixels
    vec2 size;     // art pixels
    vec4 uv;       // u0 v0 u1 v1
    float layer;   // texture array layer
    float depth;   // IsoProjection.DepthKey
    uint tint;     // RGBA8, sRGB encoded
    uint flags;
    uint cut;      // bits 0..7 stub height (255 whole), 8..9 wall axis, 10 rim
    uint cell;     // x, y wrapped to 12 bits, level in 24..27, bit 31 valid
    uint reserved0;
    uint reserved1;
};

layout(std430, set = 0, binding = 0) readonly buffer Sprites { Sprite sprites[]; };
// Line of sight per cell (Game.Render.SightWindow.ShadePacked): 128x128 bytes packed four to a uint, 255 in sight, 128 seen before,
// 0 never seen, values in between while a cell fades.
layout(std430, set = 0, binding = 2) readonly buffer Sight { uint sight[]; };

layout(push_constant) uniform Push {
    vec2 origin;       // art pixel position of the viewport top-left
    vec2 viewport;     // device pixels
    float zoom;        // device pixels per art pixel
    float depthScale;  // 1 / IsoProjection.DEPTH_RANGE
    float depthBias;   // subtracted from every depth key (IsoProjection.DepthBiasAround)
    float sunR, sunG, sunB;       // linear sun colour (DayCycle)
    float ambR, ambG, ambB;       // linear ambient floor
    float holeX, holeY;           // player chest, art pixels
    float holeDepth;              // player depth key
    float holeOn;                 // 1 when the occlusion hole is active
    float holeRadius;             // hole radius, art pixels
    float holeMinAlpha;           // opacity in the clear core of the hole
    float dimBelow;               // cells on a level below this are lit x0.85 (player upstairs); 0 dims nothing
    float holeCellX, holeCellY;   // the player's cell, wrapped to 12 bits like Sprite.cell
    float holeLevel;              // the player's level
    float cursorX, cursorY;       // aim cursor, art pixels
    float cursorOn;               // 1 while aiming: a second hole at the cursor
    float sightX, sightY;         // cell of the sight window's top-left, wrapped to 12 bits
    float sightLevel;             // level the sight window is for
    float sightOn;                // 1 when line of sight shading is on
} pc;

layout(location = 0) out vec3 vUv;
layout(location = 1) out vec4 vTint;
layout(location = 2) out vec3 vLight;
layout(location = 3) out vec2 vArt;
layout(location = 4) out float vOcc;
layout(location = 7) out float vCursorOcc;
layout(location = 8) out float vDesat;

// half 0: the cell's own shade; half 1: the shade of what stands above the player's level on it (a building's roof takes the
// brightest shade around the building, see Game.Render.SightWindow).
uint sightAt(int cx, int cy, int part) {
    int dx = (cx - int(pc.sightX)) & 4095;
    int dy = (cy - int(pc.sightY)) & 4095;
    if (dx >= 128 || dy >= 128) return 0u;
    int index = part * 16384 + dy * 128 + dx;
    return (sight[index >> 2] >> uint((index & 3) * 8)) & 255u;
}
layout(location = 5) flat out vec2 vAnchor; // wall anchor (cell top corner), art pixels
layout(location = 6) flat out uint vCut;    // SpriteInstance.Cut

void main() {
    Sprite s = sprites[gl_InstanceIndex];
    // Triangle strip corners: 0 TL, 1 TR, 2 BL, 3 BR via a two-triangle list of 6 vertices.
    const vec2 corners[6] = vec2[6](vec2(0, 0), vec2(1, 0), vec2(0, 1), vec2(1, 0), vec2(1, 1), vec2(0, 1));
    vec2 c = corners[gl_VertexIndex];
    vec2 p = s.pos + c * s.size;
    vec2 device = (p - pc.origin) * pc.zoom;
    vec2 ndc = device / pc.viewport * 2.0 - 1.0;
    // Larger key = nearer. Reverse-Z style: depth grows toward the viewer, compare GREATER_OR_EQUAL.
    gl_Position = vec4(ndc, clamp((s.depth - pc.depthBias) * pc.depthScale, 0.0, 1.0), 1.0);
    vArt = p;
    vAnchor = vec2(s.pos.x + s.size.x * 0.5, s.pos.y + s.size.y - 32.0);
    vCut = s.cut;
    // Occlusion hole eligibility (see sprite.frag, Game.Render.PlayerOccluder): nearer than the player (ramped over one diagonal, 16
    // depth units), able to cover a person (tall: walls, blocks, stairs; or on a higher level, half a level is 131072 depth units),
    // not cut down to a stub, and standing at most 3 diagonals south-east of the player's cell (and at most one cell north or west).
    float ahead = s.depth - pc.holeDepth;
    bool tall = (s.size.y > 48.0 || ahead > 131072.0) && (s.cut & 255u) == 255u;
    bool near = false;
    if ((s.cell >> 31) != 0u) {
        int dx = ((int(s.cell & 4095u) - int(pc.holeCellX) + 2048) & 4095) - 2048;
        int dy = ((int((s.cell >> 12) & 4095u) - int(pc.holeCellY) + 2048) & 4095) - 2048;
        int dl = int((s.cell >> 24) & 15u) - int(pc.holeLevel);
        near = dl >= 0 && dx >= -1 && dy >= -1 && dx + dy <= 6;
    }
    // Only a sprite whose drawn shape can overlap the player's body box opens (Game.Render.PlayerOccluder.Overlaps): a wall is its
    // slab's parallelogram (96 px above the edge line), anything else its quad. A side wall beside the player stays solid.
    bool overlaps = false;
    if (pc.holeOn > 0.5 && tall && near) {
        float feet = pc.holeY + 20.0;
        float left = pc.holeX - 12.0, right = pc.holeX + 12.0, top = feet - 74.0;
        uint wallEdge = (s.cell >> 31) != 0u ? (s.cell >> 28) & 3u : 0u;
        if (wallEdge != 0u) {
            // A corner post (edge 3) stands on a north edge and is tested like a north wall.
            bool north = wallEdge != 2u;
            vec2 a = vec2(s.pos.x + s.size.x * 0.5, s.pos.y + s.size.y - 32.0);
            float dir = north ? 1.0 : -1.0;
            float lo = max(north ? a.x : a.x - 32.0, left);
            float hi = min(north ? a.x + 32.0 : a.x, right);
            if (lo <= hi) {
                float b1 = a.y + dir * (lo - a.x) * 0.5;
                float b2 = a.y + dir * (hi - a.x) * 0.5;
                overlaps = max(b1, b2) >= top && min(b1, b2) - 96.0 <= feet;
            }
        } else {
            overlaps = s.pos.x < right && s.pos.x + s.size.x > left && s.pos.y < feet && s.pos.y + s.size.y > top;
        }
    }
    vOcc = overlaps ? clamp(ahead / 16.0, 0.0, 1.0) : 0.0;
    // The aim cursor opens any tall sprite that is not cut (Project Zomboid B42 cursor stencil).
    vCursorOcc = (pc.cursorOn > 0.5 && (s.size.y > 48.0) && (s.cut & 255u) == 255u) ? 1.0 : 0.0;
    vUv = vec3(mix(s.uv.xy, s.uv.zw, c), s.layer);
    vTint = unpackUnorm4x8(s.tint);
    // flags: bit 7 lit, bits 0..6 sky openness, bytes 1..3 lamp light. Flags 0 = unlit.
    if ((s.flags & 0x80u) != 0u) {
        float sky = float(s.flags & 0x7Fu) / 127.0;
        vec3 lamp = vec3(float((s.flags >> 8) & 255u), float((s.flags >> 16) & 255u), float((s.flags >> 24) & 255u)) / 255.0;
        vec3 sun = vec3(pc.sunR, pc.sunG, pc.sunB);
        // Daylight reaches covered cells at 35 percent (windows, open doors); lamps add on top.
        vLight = min(sun * (sky + (1.0 - sky) * 0.35) + lamp + vec3(pc.ambR, pc.ambG, pc.ambB), vec3(1.0));
    } else {
        vLight = vec3(1.0);
    }
    // Line of sight: cells seen before are dimmed and greyed, cells never seen nearly black. A wall also counts as visible from the
    // cell across its edge (its other face), so a stub seen from inside the room stays lit; a corner post from the four cells around
    // its corner. Walls on every level take the shade of their cell on the player's level, so a facade is shaded the same on every
    // storey, and walls of other buildings the shade of their whole side (half 1 of the window). Lower levels take the shade of the cell above them on the player's level: from upstairs the ground is seen through the
    // open air above it (out of a window), or not (behind the player's own walls). Floors and roofs above the player's level take the
    // shade of their building's outside (half 1 of the window).
    vDesat = 0.0;
    if (pc.sightOn > 0.5 && (s.cell >> 31) != 0u) {
        int cx = int(s.cell & 4095u);
        int cy = int((s.cell >> 12) & 4095u);
        int level = int((s.cell >> 24) & 15u);
        uint edge = (s.cell >> 28) & 3u;
        // Walls read half 1 on the cell their visible face looks at, so a facade of another building is shaded as a whole.
        uint shade = sightAt(cx, cy, edge != 0u || level > int(pc.sightLevel) ? 1 : 0);
        if (edge == 1u) shade = max(shade, sightAt(cx, cy - 1, 0));
        if (edge == 2u) shade = max(shade, sightAt(cx - 1, cy, 0));
        // A post takes the brighter of the two walls it joins (its own cell is the diagonal one outside the corner).
        if (edge == 3u) shade = max(sightAt(cx - 1, cy - 1, 0), max(sightAt(cx - 1, cy, 1), sightAt(cx, cy - 1, 1)));
        // Below the player's level at least "seen": what is not in sight through the open air shows as remembered, never black.
        if (level < int(pc.sightLevel)) shade = max(shade, 128u);
        // 255 in sight: as lit; 128 seen: x0.45 and 80 percent grey; 0 never seen: x0.08 and grey; linear in between.
        float v = float(shade) / 255.0;
        float upper = clamp((v - 0.502) / 0.498, 0.0, 1.0);
        float lower = clamp(v / 0.502, 0.0, 1.0);
        float lightScale = v >= 0.502 ? mix(0.45, 1.0, upper) : mix(0.08, 0.45, lower);
        vDesat = v >= 0.502 ? mix(0.8, 0.0, upper) : mix(1.0, 0.8, lower);
        vLight *= lightScale;
    }
    // Floors below the player's level are darker while the player is upstairs (Project Zomboid: light x0.85). Walls are not, so a
    // facade does not change shade at a storey line.
    if ((s.cell >> 31) != 0u && ((s.cell >> 28) & 3u) == 0u && float((s.cell >> 24) & 15u) < pc.dimBelow) {
        vLight *= 0.85;
    }
}
