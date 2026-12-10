#version 450

layout(set = 0, binding = 1) uniform sampler2DArray uAtlas; // R8G8B8A8_SRGB: sampling returns linear color

layout(location = 0) in vec3 vUv;
layout(location = 1) in vec4 vTint; // sRGB encoded
layout(location = 2) in vec3 vLight; // linear light multiplier

layout(location = 0) out vec4 outColor;

vec3 srgbToLinear(vec3 c) {
    return mix(c / 12.92, pow((c + 0.055) / 1.055, vec3(2.4)), step(vec3(0.04045), c));
}

vec3 linearToSrgb(vec3 c) {
    return mix(c * 12.92, 1.055 * pow(c, vec3(1.0 / 2.4)) - 0.055, step(vec3(0.0031308), c));
}

void main() {
    vec4 texel = texture(uAtlas, vUv);
    // Hard-edged pixel art: alpha test with depth write. Translucent sprites get their own pass later.
    if (texel.a < 0.5) discard;
    // Tint alpha below 1 fades a sprite by ordered dithering (4x4 Bayer on device pixels), so the cutaway keeps hard edges.
    if (vTint.a < 0.999) {
        const float bayer[16] = float[16](0.0, 8.0, 2.0, 10.0, 12.0, 4.0, 14.0, 6.0, 3.0, 11.0, 1.0, 9.0, 15.0, 7.0, 13.0, 5.0);
        ivec2 p = ivec2(gl_FragCoord.xy) & 3;
        if (vTint.a <= (bayer[p.y * 4 + p.x] + 0.5) / 16.0) discard;
    }
    vec3 linear = texel.rgb * srgbToLinear(vTint.rgb) * vLight;
    // The swapchain is UNORM (ImGui draws gamma-space colors into it), so encode here. See ADR 0003.
    outColor = vec4(linearToSrgb(linear), 1.0);
}
