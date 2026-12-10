#version 450
// Flat vertex colors with one fixed directional shade so capsule forms stay readable. No light system yet (M6).

layout(location = 0) in vec3 vNormal;
layout(location = 1) in vec4 vColor; // sRGB encoded, alpha from the instance tint (Game.Render.EntityFade)
layout(location = 2) in vec2 vArt;   // art pixel position

layout(location = 0) out vec4 outColor;

vec3 srgbToLinear(vec3 c) {
    return mix(c / 12.92, pow((c + 0.055) / 1.055, vec3(2.4)), step(vec3(0.04045), c));
}

vec3 linearToSrgb(vec3 c) {
    return mix(c * 12.92, 1.055 * pow(c, vec3(1.0 / 2.4)) - 0.055, step(vec3(0.0031308), c));
}

const vec3 LIGHT = vec3(0.35, 0.10, 0.85); // toward the light, game space

void main() {
    // Fading characters dither on art pixels like sprites (4x4 Bayer), so the pattern sticks to the world.
    if (vColor.a < 0.999) {
        const float bayer[16] = float[16](0.0, 8.0, 2.0, 10.0, 12.0, 4.0, 14.0, 6.0, 3.0, 11.0, 1.0, 9.0, 15.0, 7.0, 13.0, 5.0);
        ivec2 p = ivec2(floor(vArt)) & 3;
        if (vColor.a <= (bayer[p.y * 4 + p.x] + 0.5) / 16.0) discard;
    }
    float shade = 0.55 + 0.45 * max(dot(normalize(vNormal), normalize(LIGHT)), 0.0);
    vec3 linear = srgbToLinear(vColor.rgb) * shade;
    outColor = vec4(linearToSrgb(linear), 1.0);
}
