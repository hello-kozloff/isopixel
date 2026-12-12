#version 450
#extension GL_GOOGLE_include_directive : require
#include "common.glsl"
// Flat vertex colors with one fixed directional shade so capsule forms stay readable. No light system yet (M6).

layout(location = 0) in vec3 vNormal;
layout(location = 1) in vec4 vColor; // sRGB encoded, alpha from the instance tint (entity opacities, see Isopixel.Render.ModelInstanceBuilder)
layout(location = 2) in vec2 vArt;   // art pixel position

layout(location = 0) out vec4 outColor;

const vec3 LIGHT = vec3(0.35, 0.10, 0.85); // toward the light, game space

void main() {
    // Fading characters dither on art pixels like sprites (4x4 Bayer), so the pattern sticks to the world.
    if (vColor.a < 0.999 && ditherDrops(vColor.a, vArt)) discard;
    float shade = 0.55 + 0.45 * max(dot(normalize(vNormal), normalize(LIGHT)), 0.0);
    vec3 linear = srgbToLinear(vColor.rgb) * shade;
    outColor = vec4(linearToSrgb(linear), 1.0);
}
