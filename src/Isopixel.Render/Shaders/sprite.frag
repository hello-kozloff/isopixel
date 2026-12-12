#version 450
#extension GL_GOOGLE_include_directive : require
#include "constants.glsl"
#include "common.glsl"
#include "sprite.glsl"

layout(set = 0, binding = 1) uniform sampler2DArray uAtlas; // R8G8B8A8_SRGB: sampling returns linear color

layout(location = 0) in vec3 vUv;
layout(location = 1) in vec4 vTint; // sRGB encoded
layout(location = 2) in vec3 vLight; // linear light multiplier
layout(location = 3) in vec2 vArt;   // art pixel position of the fragment
layout(location = 4) in float vOcc;  // 0..1: how much this sprite is an occluder of the player
layout(location = 5) flat in vec2 vAnchor; // wall anchor (cell top corner), art pixels
layout(location = 6) flat in uint vCut;    // bits 0..7 stub height (255 whole), 8..9 wall slot (1 north, 2 west, 3 post), 10 rim, 11..17 corner radius
layout(location = 7) in float vCursorOcc;  // 1 when the aim cursor's hole applies to this sprite
layout(location = 8) in float vDesat;      // how much to grey out (cells out of sight)
layout(location = 9) flat in vec2 vSpan;   // cut window, art pixel x
layout(location = 10) flat in uint vOpening; // wall opening (SpriteInstance.Opening), outlined where the cut removes the wall
layout(location = 11) flat in uint vSlot;    // wall slot of the sprite's cell (SLOT_NONE for anything but a wall)

layout(location = 0) out vec4 outColor;

// Whether an art pixel point lies on the player's body box grown by a pixel (Isopixel.Render.SeeThroughHole.InBody); false with no hole.
bool inBody(vec2 p) {
    if (pc.holeOn < 0.5) return false;
    float feet = pc.holeY + CHEST_HEIGHT;
    return p.x >= pc.holeX - BODY_HALF_WIDTH - 1.0 && p.x <= pc.holeX + BODY_HALF_WIDTH + 1.0 && p.y >= feet - BODY_HEIGHT - 1.0 && p.y <= feet + 1.0;
}

// The top face of a wall slab drawn pc.wallThickness deep instead of the art's CUT_BASE_OFFSET: for an art pixel 'h' above the base of
// the front face, true when the pixel is above the front face's top edge, with 'texel' set to the top face there (or the pixel to be
// discarded, 'keep' false). A point s px above the top edge lies on the top face over the front edge's column x - s (north: the slab
// goes back up-right) or x + s (west: up-left); it exists where that column is on the front face, and takes the art's top at the same
// share of its depth.
bool wallTop(uint slot, vec2 a, float h, vec2 uvPerArt, inout vec4 texel, out bool keep) {
    keep = false;
    float s = h - LEVEL_HEIGHT;
    if (s <= 0.0) return false;
    if (s >= pc.wallThickness) return true;
    bool north = slot == SLOT_NORTH;
    float front = north ? a.x - s : a.x + s;
    float lo = north ? vAnchor.x - CUT_BASE_OFFSET : vAnchor.x + CUT_BASE_OFFSET - TILE_HEIGHT;
    if (front < lo || front > lo + TILE_HEIGHT) return true;
    float art = clamp(s * CUT_BASE_OFFSET / pc.wallThickness, 0.5, CUT_BASE_OFFSET - 0.5);
    vec2 p = vec2(north ? front + art : front - art, cutBase(slot, vAnchor, front) - LEVEL_HEIGHT - art * 0.5);
    vec4 top = texture(uAtlas, vec3(vUv.xy + (p - vArt) * uvPerArt, vUv.z));
    if (top.a < 0.5) return true;
    texel = top;
    keep = true;
    return true;
}

void main() {
    // Atlas uv per art pixel (the quad maps art to uv affinely; negative u for mirrored sprites), taken before any discard.
    vec2 uvPerArt = vec2(dFdx(vUv.x) / dFdx(vArt.x), dFdy(vUv.y) / dFdy(vArt.y));
    vec4 texel = texture(uAtlas, vUv);
    // Walls drawn thicker or thinner than their art: the top face is redrawn from the slab's geometry (the art as is at its own depth).
    if ((vSlot == SLOT_NORTH || vSlot == SLOT_WEST) && abs(pc.wallThickness - CUT_BASE_OFFSET) > 0.01) {
        vec2 c = floor(vArt) + 0.5;
        bool keep;
        if (wallTop(vSlot, c, cutBase(vSlot, vAnchor, c.x) - c.y, uvPerArt, texel, keep) && !keep) discard;
    }
    // Hard-edged pixel art: alpha test with depth write. Translucent sprites get their own pass later.
    if (texel.a < 0.5) discard;
    // Wall cutaway: inside the cut window keep only the stub, the part of the wall up to 'stub' art pixels above the base of its front
    // face (a line down-right for north walls, down-left for west walls, a V for corner posts); at the window's ends the cut rises to a
    // vertical edge through rounded corners. With the rim the cut shows the slab's volume: a lit cap band (the slab's top, see
    // cutCap) above the line with a dark back edge, and a dark 1 px front edge just under it. Measured at art pixel centres, like
    // Isopixel.Render.SpriteInstance.IsCutAway and the CPU audit.
    float shade = 1.0;
    bool outline = false;
    uint stub = vCut & 255u;
    if (stub != CUT_UNCUT) {
        vec2 a = floor(vArt) + 0.5;
        float h = cutBase((vCut >> 8) & 3u, vAnchor, a.x) - a.y;
        float radius = float((vCut >> 11) & 127u);
        float d = cutDistance(a.x, h, float(stub), radius, vSpan);
        bool rim = (vCut & 0x400u) != 0u;
        if (d < 0.0) {
            // The cap: the slab's top (and its seen end face) laid open by the cut, lit like a top face, with a dark back edge.
            uint slot = (vCut >> 8) & 3u;
            if (rim && cutCap(slot, a.x, h, float(stub), radius, vSpan, d, pc.wallThickness)) {
                shade = d < 1.0 - pc.wallThickness ? CUT_CAP_EDGE : CUT_CAP_LIGHT;
            } else if (openingOutline(vOpening, slot, vAnchor.x, a.x, h) && !inBody(vArt)) {
                // A window or a doorway in the removed part keeps its frame as a thin pale outline, left out over the player's body.
                outline = true;
            } else {
                discard;
            }
        } else if (rim && d < 1.0) {
            shade = CUT_FRONT_EDGE;
        }
    }
    float alpha = vTint.a;
    // Occlusion hole: sprites between the camera and the player turn see-through in a circle around the player's chest
    // (clear core, soft band in the outer quarter), so the player stays visible behind buildings and trees while the rest stays solid.
    if (vOcc > 0.0) {
        float r = length(vArt - vec2(pc.holeX, pc.holeY)) / pc.holeRadius;
        float hole = mix(pc.holeMinAlpha, 1.0, smoothstep(HOLE_SOFT_START, 1.0, r));
        alpha = min(alpha, mix(1.0, hole, vOcc));
    }
    if (vCursorOcc > 0.0) {
        float r = length(vArt - vec2(pc.cursorX, pc.cursorY)) / pc.holeRadius;
        alpha = min(alpha, mix(pc.holeMinAlpha, 1.0, smoothstep(HOLE_SOFT_START, 1.0, r)));
    }
    // Alpha below 1 fades a sprite by ordered dithering, keeping hard edges.
    if (alpha < 0.999 && ditherDrops(alpha, vArt)) discard;
    vec3 linear = (outline ? CUT_OPENING_COLOR : texel.rgb * srgbToLinear(vTint.rgb)) * vLight * shade;
    linear = mix(linear, vec3(dot(linear, vec3(0.2126, 0.7152, 0.0722))), vDesat);
    // The swapchain is UNORM (ImGui draws gamma-space colors into it), so encode here. See ADR 0003.
    outColor = vec4(linearToSrgb(linear), 1.0);
}
