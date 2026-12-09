#version 450

layout(set = 0, binding = 1) uniform sampler2DArray uAtlas; // R8G8B8A8_SRGB: sampling returns linear color

layout(location = 0) in vec3 vUv;
layout(location = 1) in vec4 vTint; // sRGB encoded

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
    if (texel.a * vTint.a < 0.5) discard;
    vec3 linear = texel.rgb * srgbToLinear(vTint.rgb);
    // The swapchain is UNORM (ImGui draws gamma-space colors into it), so encode here. See ADR 0003.
    outColor = vec4(linearToSrgb(linear), 1.0);
}
