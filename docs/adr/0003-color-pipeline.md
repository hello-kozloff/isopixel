# 0003: Color pipeline: sRGB textures, UNORM swapchain, encode in the shader

Status: accepted (M1)

## Context

Pixel art is authored in sRGB. Correct lighting and blending (M6) want linear values. The swapchain is shared with
the ImGui overlay, which draws gamma-space colors and expects a UNORM target: drawing it into an sRGB swapchain
makes the UI look washed out, and ImGui's Vulkan backend has no per-draw conversion.

## Decision

- Atlas pages are `R8G8B8A8_SRGB`: the sampler returns linear color.
- The swapchain stays UNORM (`B8G8R8A8_UNORM`, see `SurfaceSelection.ChooseFormat`).
- `sprite.frag` multiplies linear texel by the linearized tint and writes sRGB-encoded color (exact piecewise
  transfer function).

## Consequences

- Lighting math in M6 can run in linear space inside shaders. Fixed-function blending of translucent sprites happens
  on sRGB-encoded values, which is slightly off. If that is visible, M6 renders the world into an offscreen
  `R16G16B16A16_SFLOAT` or sRGB target and tone-maps into the swapchain, which also fixes it for good.
- An sRGB swapchain with a UNORM view for ImGui (mutable format) was not tried: MoltenVK support is unverified.
