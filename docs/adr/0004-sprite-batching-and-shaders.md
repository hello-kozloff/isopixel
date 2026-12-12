# 0004: Instanced sprites from a storage buffer, shaders built with glslangValidator

Status: accepted (M1)

## Context

The renderer draws one 2D quad per sprite with a depth buffer for iso ordering. Needs: low CPU cost per sprite,
no per-page draw calls, shaders compiled reproducibly on macOS first, Windows later.

## Decision

- Sprites are 48-byte `SpriteInstance` structs written straight into a host-visible mapped storage buffer, one
  buffer per frame in flight. The vertex shader builds the quad from `gl_VertexIndex` and reads the instance by
  `gl_InstanceIndex`: no vertex or index buffers, one `vkCmdDraw(6, count)` per frame for the world.
- All atlas pages are layers of one 2D array texture, so a single descriptor set covers every sprite; the layer is
  an instance field.
- Depth is reverse-Z style `D32_SFLOAT` (larger is nearer, compare GREATER_OR_EQUAL, clear 0). The key is
  `IsoProjection.DepthKey` (level, then x + y, then layer) scaled by `1 / DEPTH_RANGE`; it covers 8 levels and
  stays above float32 depth epsilon. Pixel art is alpha-tested with `discard` and writes depth.
- Shaders are GLSL, compiled to SPIR-V by `glslangValidator` during the Isopixel.Render build (target env vulkan1.2: the
  1.3 target emits `OpDemoteToHelperInvocation` for `discard`, which needs a device feature) and embedded as
  resources.
- The camera snaps its origin to whole device pixels and zoom is an integer count of device pixels per art pixel.

## Consequences

- Build needs `glslangValidator` on PATH (Homebrew `glslang`, apt `glslang-tools`). CI installs it.
- Translucent sprites (shadows, glass) need a second pipeline without depth write, drawn after opaque, sorted by
  depth: not in M1.
- The instance buffer is host memory read by the GPU. On Apple silicon that is unified memory; on discrete GPUs the
  same path works but a device-local copy may be faster. Revisit with Windows.
