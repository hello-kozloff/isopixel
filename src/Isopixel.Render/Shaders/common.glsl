// Helpers shared by the sprite and model shaders.

vec3 srgbToLinear(vec3 c) {
    return mix(c / 12.92, pow((c + 0.055) / 1.055, vec3(2.4)), step(vec3(0.04045), c));
}

vec3 linearToSrgb(vec3 c) {
    return mix(c * 12.92, 1.055 * pow(c, vec3(1.0 / 2.4)) - 0.055, step(vec3(0.0031308), c));
}

// Ordered dither of a fade (4x4 Bayer on art pixels, so the pattern sticks to the world and does not crawl when the camera moves):
// true when a fragment of something at this alpha is dropped. A CPU occlusion audit (CharacterVisibility module) repeats this rule.
bool ditherDrops(float alpha, vec2 art) {
    const float bayer[16] = float[16](0.0, 8.0, 2.0, 10.0, 12.0, 4.0, 14.0, 6.0, 3.0, 11.0, 1.0, 9.0, 15.0, 7.0, 13.0, 5.0);
    ivec2 p = ivec2(floor(art)) & 3;
    return alpha <= (bayer[p.y * 4 + p.x] + 0.5) / 16.0;
}
