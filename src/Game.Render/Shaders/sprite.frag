#version 450

layout(set = 0, binding = 1) uniform sampler2DArray uAtlas; // R8G8B8A8_SRGB: sampling returns linear color

layout(location = 0) in vec3 vUv;
layout(location = 1) in vec4 vTint; // sRGB encoded
layout(location = 2) in vec3 vLight; // linear light multiplier
layout(location = 3) in vec2 vArt;   // art pixel position of the fragment
layout(location = 4) in float vOcc;  // 0..1: how much this sprite is an occluder of the player
layout(location = 5) flat in vec2 vAnchor; // wall anchor (cell top corner), art pixels
layout(location = 6) flat in uint vCut;    // bits 0..7 stub height (255 whole), 8..9 axis (north, west, post), 10 rim
layout(location = 7) in float vCursorOcc;  // 1 when the aim cursor's hole applies to this sprite
layout(location = 8) in float vDesat;      // how much to grey out (cells out of sight)

layout(push_constant) uniform Push {
    vec2 origin;
    vec2 viewport;
    float zoom;
    float depthScale;
    float depthBias;
    float sunR, sunG, sunB;
    float ambR, ambG, ambB;
    float holeX, holeY;
    float holeDepth;
    float holeOn;
    float holeRadius;
    float holeMinAlpha;
    float dimBelow;
    float holeCellX, holeCellY;
    float holeLevel;
    float cursorX, cursorY;
    float cursorOn;
    float sightX, sightY;
    float sightLevel;
    float sightOn;
} pc;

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
    // Wall cutaway: keep only the stub, the part of the wall up to 'stub' art pixels above the base of its front face (a line
    // down-right for north walls, down-left for west walls, a V for corner posts). Measured at art pixel centres, like
    // Game.Render.SpriteInstance.CutBase and the CPU audit.
    float shade = 1.0;
    uint stub = vCut & 255u;
    if (stub != 255u) {
        vec2 a = floor(vArt) + 0.5;
        uint axis = (vCut >> 8) & 3u;
        float dx = a.x - vAnchor.x;
        float slope = axis == 0u ? 0.5 * dx : (axis == 1u ? -0.5 * dx : -0.5 * abs(dx));
        float h = vAnchor.y + 3.84 + slope - a.y;
        if (h > float(stub)) discard;
        if ((vCut & 0x400u) != 0u && h > float(stub) - 2.0) shade = 0.6;
    }
    float alpha = vTint.a;
    // Occlusion hole: sprites between the camera and the player turn see-through in a circle around the player's chest
    // (clear core, soft band in the outer quarter), so the player stays visible behind buildings and trees while the rest stays solid.
    if (vOcc > 0.0) {
        float r = length(vArt - vec2(pc.holeX, pc.holeY)) / pc.holeRadius;
        float hole = mix(pc.holeMinAlpha, 1.0, smoothstep(0.75, 1.0, r));
        alpha = min(alpha, mix(1.0, hole, vOcc));
    }
    if (vCursorOcc > 0.0) {
        float r = length(vArt - vec2(pc.cursorX, pc.cursorY)) / pc.holeRadius;
        alpha = min(alpha, mix(pc.holeMinAlpha, 1.0, smoothstep(0.75, 1.0, r)));
    }
    // Alpha below 1 fades a sprite by ordered dithering (4x4 Bayer on art pixels, so the pattern sticks to the world and does
    // not crawl when the camera moves), keeping hard edges. Game.Render.OcclusionAudit repeats this rule on the CPU.
    if (alpha < 0.999) {
        const float bayer[16] = float[16](0.0, 8.0, 2.0, 10.0, 12.0, 4.0, 14.0, 6.0, 3.0, 11.0, 1.0, 9.0, 15.0, 7.0, 13.0, 5.0);
        ivec2 p = ivec2(floor(vArt)) & 3;
        if (alpha <= (bayer[p.y * 4 + p.x] + 0.5) / 16.0) discard;
    }
    vec3 linear = texel.rgb * srgbToLinear(vTint.rgb) * vLight * shade;
    linear = mix(linear, vec3(dot(linear, vec3(0.2126, 0.7152, 0.0722))), vDesat);
    // The swapchain is UNORM (ImGui draws gamma-space colors into it), so encode here. See ADR 0003.
    outColor = vec4(linearToSrgb(linear), 1.0);
}
