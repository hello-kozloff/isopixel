# Render: the isopixel renderer (`Isopixel.Render`)

The renderer turns a tile world, entities and view rules into one Vulkan frame: instanced 2D sprites plus skinned 3D
models sharing one depth buffer, with the ImGui overlay on top. It is written on raw BRUTAL Vulkan, not on an existing
2D or 3D engine. This page is the overview; four detail articles cover the parts.

## 1. What it is

`src/Isopixel.Render` is one assembly of the engine. It owns:

| Area | Article |
| --- | --- |
| Device, swapchain, frame loop, depth, buffers, textures, colour, ImGui pass | [frame-and-vulkan.md](frame-and-vulkan.md) |
| Sprite format, the single instanced draw, depth keys, shaders, masks, occlusion hole, sight shading | [sprites-and-shaders.md](sprites-and-shaders.md) |
| Cached chunk meshes, light baking, level cut, wall joins, screen-space wall cutaway | [chunk-meshing-and-wall-cut.md](chunk-meshing-and-wall-cut.md) |
| glTF models, pre-sampled skinning, facing, depth against sprites | [models.md](models.md) |

It references `Isopixel.Core`, `Isopixel.World` and `Isopixel.Sim`, and the BRUTAL packages for GLFW, ImGui,
logging, numerics, strings and Vulkan. `IsAotCompatible` is set. The project file states the direction of the
dependency: the renderer reads world and simulation data and never mutates them.

## 2. Why it exists

An isometric world has needs that a general renderer does not serve well:

- Very many small quads (floors, walls, blocks, items) that overlap in a fixed, game-defined order.
- Pixel art that must stay crisp: integer zoom, whole device pixel camera, no blending blur at edges.
- Vertical structure: up to 8 levels, with walls on tile edges that have to be cut away so the player stays visible.
- 3D characters that must sit correctly between 2D sprites.
- A steady frame with no garbage collections, so the hot path cannot allocate.

Without a renderer that knows these rules, every consumer (sample, module, tool) would reimplement ordering, culling,
cutaway and pixel snapping, and they would drift apart. The engine puts the rules in one place and lets modules supply
policy (what to cut, what to hide) through small contracts.

## 3. Abstractions

The public surface, grouped by responsibility:

| Type | Responsibility | Consumed by |
| --- | --- | --- |
| `VulkanContext`, `Swapchain`, `FrameRenderer` | Device and the frame (begin, record, submit, present, capture) | `Isopixel.Runtime` |
| `TextureArray`, `SpriteAtlas`, `SpriteRegion`, `UiTexture` | Sprite pixels on the GPU | runtime content loading, tool windows |
| `SpriteInstance`, `SpriteRenderer`, `SceneView`, `SceneLight` | One sprite, one draw call, per-frame view state | builders, samples |
| `SeeThroughHole`, `SightMask`, `SpriteMasks` | Occlusion hole, line of sight shading, per-pixel audit data | visibility modules |
| `ChunkMeshCache`, `ILevelCut`, `IWallCut` | World tiles to instances, with cut rules | samples; building and visibility adapters |
| `EntitySpriteBuilder`, `ModelInstanceBuilder`, `EntityPose`, `EntityLight` | Entities to sprite or model instances | samples |
| `ModelRenderer`, `ModelInstance` | Skinned instanced models | `FrameRenderer.Models` |

The contracts that let the engine's optional modules change the picture without the renderer knowing them are
`ILevelCut`, `IWallCut`, `SeeThroughHole` and `SightMask`. The modules own the policy, the renderer owns the drawing.

## 4. How it works

One frame, end to end:

```mermaid
flowchart LR
  World[WorldMap chunks] --> Mesh[ChunkMeshCache.Collect]
  Cut[ILevelCut / IWallCut] --> Mesh
  Ent[EntityStore] --> Builders[entity and item builders]
  Mesh --> SSBO[mapped sprite buffer]
  Builders --> SSBO
  Ent --> MB[ModelInstanceBuilder] --> MSSBO[mapped model buffer]
  Sight[SightMask] --> SG[sight buffer]
  SSBO --> Draw[one instanced sprite draw]
  SG --> Draw
  MSSBO --> Models[model draw]
  Draw --> Depth[(shared D32 depth)]
  Models --> Depth
  Depth --> UI[ImGui overlay pass] --> Present
```

1. The host calls `FrameRenderer.BeginFrame`, which waits for the frame slot and acquires a swapchain image.
2. The game writes `SpriteInstance`s straight into the mapped buffer of that slot (chunk meshes first, then entities
   and items), and model instances into the model renderer's buffer.
3. `EndFrame` records the scene pass (sprites, then models), the ImGui pass, submits and presents.

Coordinates: world positions are in tiles with level height on Z. `IsoProjection` (in `Isopixel.Core`) maps them to
"art pixels" (screen pixels at zoom 1, 64x32 tile diamond, 96 pixels per level). The camera supplies an origin in art
pixels and an integer zoom in device pixels per art pixel. All sprite and cut maths is done in art pixels.

## 5. Why this approach

### A renderer of its own, on BRUTAL Vulkan

The project is an engine distribution over BRUTAL (ADR 0006 and ADR 0007). BRUTAL is a framework, not a game engine:
its contribution rules decline high-level renderers, scene graphs and editors upstream, so an isometric renderer has
to live in isopixel. BRUTAL provides the Vulkan bindings, windowing, ImGui backends and numerics.

Inferred: building on an existing 2D engine would have hidden exactly the parts that define an isometric renderer
(depth ordering, cut shaders, instance layout). No source records a comparison with other engines.

### Fork policy

BRUTAL comes from NuGet with versions pinned in `Directory.Packages.props`. A package is forked into
`vendor/brutal/<Package>/` only when it needs a patch, one ADR per fork; a full fork was rejected because upstream
ships no project files and native libraries would have to be built first
([ADR 0007](../../adr/0007-brutal-distribution-and-selective-forks.md)). The renderer's two BRUTAL gaps are worked
around in isopixel code, not by forking: raw acquire and present ([ADR 0002](../../adr/0002-raw-acquire-present.md))
and a classic render pass for ImGui ([ADR 0001](../../adr/0001-imgui-overlay-render-pass.md)). Every game built on
the engine inherits BRUTAL licence obligations (credits, logo splash, NOTICE file).

### Sprites as data, one draw

The world is drawn with one instanced draw from a storage buffer
([ADR 0004](../../adr/0004-sprite-batching-and-shaders.md)). Details in
[sprites-and-shaders.md](sprites-and-shaders.md).

## 6. Invariants, limits and known debts

- One render thread submits to the queue. ADR 0002 depends on it.
- The renderer does not mutate world or simulation state.
- Contracts duplicated between C# and GLSL (constants, cut shape, hole shape) must change together. See
  [sprites-and-shaders.md](sprites-and-shaders.md).
- No translucent pass: fades are done by ordered dithering, and alpha is a test, not a blend.
- No textured models, no post processing, no device-local geometry. macOS (MoltenVK) is the only platform the
  reports measured.

## 7. Tests and verification

Pure CPU parts are unit tested without a GPU: surface selection, shader constant parity, instance layout, chunk
meshing, wall joins, cut shape, shelf packing, projection and the model reader, plus CPU occlusion audits in the
module and sample tests. GPU behaviour is checked by the smoke and regression runs (validation layers on, captured
audit lines). See [build and test gates](../../tooling/build-test-gates.md). Each detail article lists its tests.

## 8. Code map

| File | What is in it |
| --- | --- |
| `src/Isopixel.Render/VulkanContext.cs`, `Swapchain.cs`, `FrameRenderer.cs` | Device and frame |
| `src/Isopixel.Render/SpriteRenderer.cs`, `SpriteInstance.cs` | Sprite draw and format |
| `src/Isopixel.Render/ChunkMeshCache.cs`, `ILevelCut.cs`, `IWallCut.cs` | World meshing and cut contracts |
| `src/Isopixel.Render/ModelRenderer.cs`, `ModelInstanceBuilder.cs` | Models |
| `src/Isopixel.Render/Shaders/` | GLSL sources |

Related articles: [frame and Vulkan](frame-and-vulkan.md), [sprites and shaders](sprites-and-shaders.md),
[chunk meshing and wall cut](chunk-meshing-and-wall-cut.md), [models](models.md), [core](../core.md),
[world](../world.md), [runtime](../runtime/README.md), [building interiors](../../modules/building-interiors.md),
[character visibility](../../modules/character-visibility/README.md), [fog of war](../../modules/fog-of-war.md).
