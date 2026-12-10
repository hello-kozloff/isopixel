#version 450
// Flat vertex colors with one fixed directional shade so capsule forms stay readable. No light system yet (M6).

layout(location = 0) in vec3 vNormal;
layout(location = 1) in vec4 vColor; // sRGB encoded

layout(location = 0) out vec4 outColor;

vec3 srgbToLinear(vec3 c) {
    return mix(c / 12.92, pow((c + 0.055) / 1.055, vec3(2.4)), step(vec3(0.04045), c));
}

vec3 linearToSrgb(vec3 c) {
    return mix(c * 12.92, 1.055 * pow(c, vec3(1.0 / 2.4)) - 0.055, step(vec3(0.0031308), c));
}

const vec3 LIGHT = vec3(0.35, 0.10, 0.85); // toward the light, game space

void main() {
    float shade = 0.55 + 0.45 * max(dot(normalize(vNormal), normalize(LIGHT)), 0.0);
    vec3 linear = srgbToLinear(vColor.rgb) * shade;
    outColor = vec4(linearToSrgb(linear), 1.0);
}
