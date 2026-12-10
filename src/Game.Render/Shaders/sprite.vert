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
};

layout(std430, set = 0, binding = 0) readonly buffer Sprites { Sprite sprites[]; };

layout(push_constant) uniform Push {
    vec2 origin;       // art pixel position of the viewport top-left
    vec2 viewport;     // device pixels
    float zoom;        // device pixels per art pixel
    float depthScale;  // 1 / IsoProjection.DEPTH_RANGE
    float depthBias;   // subtracted from every depth key (IsoProjection.DepthBiasAround)
    float sunR, sunG, sunB;       // linear sun colour (DayCycle)
    float ambR, ambG, ambB;       // linear ambient floor
} pc;

layout(location = 0) out vec3 vUv;
layout(location = 1) out vec4 vTint;
layout(location = 2) out vec3 vLight;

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
}
