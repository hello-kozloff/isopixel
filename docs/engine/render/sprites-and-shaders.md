# Sprites and shaders: one instanced draw for the world

The sprite instance format, how one draw call renders the world, how iso depth ordering works, what the shaders do
(light, sight shading, see-through hole, wall cut) and how GLSL is built.

## 1. What it is

Every flat thing in the world (floor, wall, block, stairs, item, optionally a character) is one `SpriteInstance` of 64
bytes. All of them are written into a mapped storage buffer and drawn by `SpriteRenderer` with a single
`vkCmdDraw(6, count)`. The vertex shader builds each quad from `gl_VertexIndex` and reads the instance by
`gl_InstanceIndex`.

## 2. Why it exists

An isometric scene holds thousands to hundreds of thousands of overlapping quads. Drawing them one by one, or grouping
them per texture, costs CPU time per sprite and breaks ordering. The renderer therefore needs a format that a builder
can fill cheaply, one pipeline and one descriptor set for every sprite, and an order that the GPU resolves by depth
instead of the CPU sorting each frame.

## 3. Abstractions

| Type | Responsibility | Produced by, consumed by |
| --- | --- | --- |
| `SpriteInstance` | 64 byte std430 record; packing helpers; CPU mirror of the cut shape | builders and `ChunkMeshCache`; shaders; audits |
| `SpriteRenderer` | Pipeline, per-slot sprite and sight buffers, push constants | owned by `FrameRenderer` |
| `SceneView` | Per-frame view: origin, integer zoom, depth bias, light, hole, dim level, cursor, wall thickness | built by the game |
| `SceneLight` | Linear sun and ambient colour; `Full`, `AtHour` (from `DayCycle`) | game |
| `SeeThroughHole` | Subject position, depth, cell, level, radius; `InRange`, `InBody`, `Overlaps` | visibility module; shader and audit |
| `SightMask` | A `ref struct` over packed shade bytes, with version, origin and level | fog of war module; `SetSight` |
| `SpriteAtlas`, `SpriteRegion` | Name to page and UV rectangle | loading; builders |
| `SpriteMask`, `SpriteMasks` | 1 bit per texel copy of sprite alpha (alpha 128 or more) | loading; CPU audits |
| `EntitySpriteBuilder`, `EntityLight`, `EntityBodies` | Entities to instances | samples |

All are in `Isopixel.Render`. `ItemSpriteBuilder` (items module) produces the same instances for item stacks.

## 4. How it works

### Coordinates

Positions are art pixels: screen pixels at zoom 1. `IsoProjection.ToScreen` gives `sx = (x - y) * 32` and
`sy = (x + y) * 16 - z * 96` for a world position in tiles with `z` in levels. The vertex shader turns art pixels into
device pixels with `(p - origin) * zoom`. `IsoCamera` snaps the origin to whole device pixels and zoom is an integer, so
texels land on device pixels without shimmer.

### The instance

| Field | Offset | Meaning |
| --- | --- | --- |
| `X`, `Y`, `Width`, `Height` | 0 | quad, art pixels |
| `U0`, `V0`, `U1`, `V1` | 16 | atlas rectangle; swapped U mirrors the sprite |
| `Layer`, `Depth` | 32 | atlas page, depth key |
| `Tint` | 40 | RGBA8, sRGB; alpha is the fade |
| `Flags` | 44 | light: bit 7 lit, bits 0..6 sky openness, bytes 1..3 lamp RGB; 0 means unlit |
| `Cut` | 48 | wall cut: stub height (255 whole), wall slot, rim bit, corner radius |
| `Cell` | 52 | x and y wrapped to 12 bits, level, wall slot, valid bit 31 |
| `CutSpan` | 56 | cut window ends, two signed 16 bit offsets from the anchor |
| `Opening` | 60 | window or doorway to outline: left, right, bottom, top |

`Cell` is what lets a shader reason about the world: without it (`valid = 0`) a sprite gets no sight shading and never
opens a hole. Entity sprites leave it at 0 and are faded through tint alpha instead. The new record defaults `Cut` to
`UNCUT`.

### Draw state

Set 0 has three bindings: the sprite buffer (vertex), the atlas as `sampler2DArray` (fragment) and the sight buffer
(vertex). Push constants are 124 bytes (31 floats) holding the view, sun and ambient, hole, cursor, sight window and
wall thickness. Blending is off, culling is off, viewport and scissor are dynamic. `Begin` returns a span over the
mapped buffer of the frame slot; `SetCount` clamps to `Capacity` and counts the excess in `Dropped`. A zero count skips
the draw. `SetSight` copies the mask only when its `Version` differs from what that slot already holds.

### Depth ordering

There is no CPU sort. Each sprite carries a key, larger means nearer:

```text
key = level * 262144 + (x + y) * 16 + layer
depth = clamp((key - depthBias) / 2097152, 0, 1)
```

Depth is cleared to 0 and compared with `GREATER_OR_EQUAL` (reverse-Z), so equal keys resolve to the later instance.
`layer` (0 to 15) orders sprites inside one tile: tile definitions supply it, items use 6, people use 8 plus up to
3 units per axis of their position inside the tile. A person on stairs is ordered one diagonal nearer so the steps ahead
do not cut across the legs. Any sprite on a higher level is nearer than any sprite on a lower one.

`depthBias` is `DepthBiasAround(cameraCentre)`: the diagonal of the camera times 16, minus 32768. Global keys lose float
precision and leave the clamp range at negative or far coordinates, so keys are made camera relative at draw time.
Cached meshes keep absolute keys and never need rebuilding when the camera moves.

### Alpha, fades and dithering

The fragment shader discards texels with alpha below 0.5 and writes depth. A sprite that is partly faded (level reveal,
entity fade, see-through hole, cursor hole) drops fragments by a 4x4 Bayer matrix indexed by art pixel
(`ditherDrops` in `common.glsl`). The pattern is fixed to the world, so it does not crawl when the camera moves.

### Lighting

If `Flags` has the lit bit, the vertex shader computes
`min(sun * (sky + (1 - sky) * 0.35) + lamp + ambient, 1)`: daylight reaches covered cells at 35 percent and lamps add on
top. The lamp part is baked into the instance by meshing
([chunk meshing](chunk-meshing-and-wall-cut.md)), the sun part is a push constant, so changing the time of day rebuilds
nothing.

### Line of sight shading

The sight buffer holds a 192x192 window of bytes (`SightMask.SIDE`), packed four per `uint`, in two halves: the shade of
each cell, then a shade for what stands above the player's level or belongs to another building's facade. 255 is in
sight, 128 seen before, 0 never seen, values between are a fade in progress. The vertex shader maps them to a light
multiplier (1.0, 0.45, 0.08) and a grey amount (0, 0.8, 1.0), linearly in between. Rules that avoid striped facades:

- walls read their facade half and also take the brighter cell across their edge;
- a corner post takes the brightest of its neighbours (this assumes a south-east outer corner);
- levels below the player's are at least "seen";
- floors below the player's level are also multiplied by 0.85 while upstairs; walls are not
  (dimming them drew a band at the storey line).

Producing the window is the job of the [fog of war](../../modules/fog-of-war.md) module.

### See-through hole

The hole is a small x-ray around the player for walls and roofs that the cutaway leaves standing. A sprite takes part
only if all of these hold:

1. it is tall (more than 48 art pixels) or more than half a level nearer in depth, and not cut;
2. its cell is on the player's level or above, at most one cell north or west and at most 3 diagonals south-east;
3. its drawn shape overlaps the player's body box (24 wide, 74 high, rising from the feet, 20 pixels below the hole centre):
   a wall is tested as its slab parallelogram, anything else as its quad.

Strength ramps over one diagonal of depth, then the fragment shader fades alpha inside a circle of radius 112 around the
chest, clear to 75 percent of the radius and soft beyond. While aiming, a second circle at the cursor opens any tall
uncut sprite, without a depth test.

### Wall cut in the shader

The fragment shader also evaluates the wall cutaway (rounded window, cap band, opening outline) and can redraw a wall's
top face when the view asks for a wall thickness other than the art's. The shape is described in
[chunk meshing and wall cut](chunk-meshing-and-wall-cut.md).

### Output

Linear texel times linearised tint times light (and cut shade), desaturated, then encoded with the exact sRGB curve.

### Building the shaders

```mermaid
flowchart LR
  V[*.vert *.frag] --> C[glslangValidator -V --target-env vulkan1.2]
  I[*.glsl includes] --> C
  C --> S[obj/shaders/*.spv] --> E[embedded resource] --> L[ShaderLoader]
```

The project file has MSBuild targets `CompileShaders` and `EmbedShaders`. Resources are named
`Isopixel.Render.Shaders.<file>.spv`. A change to any `.glsl` include rebuilds all stages. The tool is found on PATH or
through `-p:GlslangValidator=...`; a failure prints install hints.

### Entity sprites

`EntitySpriteBuilder` interpolates position between ticks, rounds to device pixels (`PixelZoom`), culls, mirrors by
swapping U, keys depth with `EntityDepthKey`, applies opacity as tint alpha and light from `EntityLight`. `EntityLight`
samples lamps around the entity ignoring walls, plus whether the sky is open above. The samples use this path only with
`--entity-sprites`; by default characters are [models](models.md).

## 5. Why this approach

### One storage buffer, no vertex buffers, one draw

Recorded in [ADR 0004](../../adr/0004-sprite-batching-and-shaders.md): low CPU cost per sprite and no per-page draw
calls. The ADR still says 48 bytes per instance; the record grew to 64 in the visibility milestone (cut, cell and two
then-reserved words that now hold the cut span and opening), in its own step verified by byte-identical captures.

### Texture array instead of several textures

One descriptor set covers every sprite and the page is just a number in the instance. Cost: every page has the same
size, and ImGui needs its own texture type.

### Depth buffer and alpha test instead of painter's sort

No per-frame sorting and no draw order constraints between builders: chunk meshes, items and entities are appended in
any order. Cost: edges are hard, and truly translucent things (glass, shadows) need a second sorted pass that does not
exist yet. ADR 0004 names that as future work.

### Dithered fades instead of blending

Chosen over alpha blending because it keeps hard pixel edges and depth writes and needs no sorting. The first version
anchored the pattern to the screen; it now uses art pixels so it sticks to the world.

### Lighting and sight applied in the shader

Meshes are cached per chunk. Keeping time of day, line of sight and dimming out of the instance data means they change
every frame for free. Moving the dimming of lower levels into the shader improved collect time in an A/B run (0.319
against 0.432 ms before).

### Analytic shapes, mirrored on the CPU

The cut and hole shapes are formulas, evaluated in GLSL and repeated in C# so audits can measure what a player sees
without a GPU. The duplication is guarded by `ShaderConstantsTests`, which parses the constants out of
`constants.glsl`. Generating the constants from C# was considered and rejected to avoid a build step.

### SPIR-V target 1.2

A 1.3 target turns `discard` into `OpDemoteToHelperInvocation`, which needs a device feature that is not enabled, and
validation rejects it.

A related shader pitfall: GLSL `mix` has no `mat4` overload, so `model.vert` blends the two skinning matrices as
`a * (1 - t) + b * t`.

## 6. Invariants, limits and known debts

- `SpriteInstance` layout must match the GLSL `Sprite` struct; change both.
- The push block is 124 bytes. The guaranteed minimum limit before Vulkan 1.4 is 128, so there is room for one more
  float; anything larger belongs in a buffer.
- Cells wrap at 4096; differences are taken modulo, so only nearby comparisons are meaningful.
- Depth keys cover 8 levels around the camera.
- Sprites beyond `Capacity` are dropped silently apart from `Dropped`.
- Body box and hole constants describe one character size; making holes data-driven is planned for a later engine
  milestone.
- The post shading rule assumes one corner orientation.
- The CPU occlusion audit does not reproduce the redrawn wall top face for a non-default thickness, and the CPU cap
  test uses the art's thickness while the shader uses the view's.
- No sprite normal maps, no translucent pass, no mipmaps.

### Measurements

Machine for all: M1 Pro, macOS 26.6.2, MoltenVK 1.4.2, 3200x1800, Release, validation off.

| 2026-12-10, sprite scene | Period avg / p99 ms | Work and build |
| --- | --- | --- |
| about 1.8k sprites, FIFO | 8.42 / 14.5 | work 0.42 / 1.8, scene build 0.09 ms |
| 100k on screen, FIFO | 8.44 / 15.2 | work 2.39 / 7.2, build 2.06 ms |
| 100k, IMMEDIATE | 4.59 / 12.2 (218 FPS) | work 1.62 / 6.3, build 1.40, fence 1.65 ms |
| 300k, IMMEDIATE | 10.43 / 18.3 (96 FPS) | GPU bound at about 100 layers of overdraw |
| 1M instances, mostly off screen | 5.19 / 7.8 | build 4.45 ms |

That is roughly 20 ns of CPU per sprite, with no allocations in any run.

## 7. Tests and verification

- `tests/Isopixel.Tests/Render/SpriteInstanceLayoutTests.cs`: size, offsets and packing.
- `tests/Isopixel.Tests/Render/ShaderConstantsTests.cs`: GLSL constants equal their C# sources.
- `tests/Isopixel.Tests/Core/IsoProjectionTests.cs`: projection and depth keys.
- `tests/Sample.Character.Tests/Render/PresentationTests.cs`, `SpriteManifestTests.cs`: presentation and content.
- Occlusion audit tests (see [character visibility](../../modules/character-visibility/README.md)) evaluate hole, cut and
  dither on the CPU. The regression run diffs their audit lines against a baseline.

The shaders themselves are not unit tested.

## 8. Code map

| File | What is in it |
| --- | --- |
| `src/Isopixel.Render/SpriteInstance.cs` | record, packing, CPU cut shape |
| `src/Isopixel.Render/SpriteRenderer.cs` | pipeline, buffers, `SceneView`, `SceneLight` |
| `src/Isopixel.Render/Shaders/sprite.vert, sprite.frag` | the two stages |
| `src/Isopixel.Render/Shaders/sprite.glsl, common.glsl, constants.glsl` | shared push block, helpers, mirrored constants |
| `src/Isopixel.Render/SeeThroughHole.cs, SightMask.cs` | visibility inputs |
| `src/Isopixel.Render/SpriteAtlas.cs, SpriteMasks.cs` | regions and alpha masks |
| `src/Isopixel.Render/EntitySpriteBuilder.cs, EntityLight.cs, EntityBodies.cs` | entity path |
| `src/Isopixel.Render/ShaderLoader.cs`, `Isopixel.Render.csproj` | SPIR-V build and load |
| `src/Isopixel.Core/Iso/IsoProjection.cs, IsoCamera.cs` | projection, depth keys, pixel snapping |

Related articles: [render overview](README.md), [frame and Vulkan](frame-and-vulkan.md),
[chunk meshing and wall cut](chunk-meshing-and-wall-cut.md), [models](models.md), [core](../core.md),
[items](../../modules/items.md), [fog of war](../../modules/fog-of-war.md),
[character visibility](../../modules/character-visibility/README.md).
