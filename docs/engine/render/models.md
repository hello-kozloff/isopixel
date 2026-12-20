# Models: skinned characters inside a sprite world

How a glb file becomes instanced, skinned 3D characters that share the depth buffer with the 2D sprites: loading,
pre-sampled animation, facing, smoothing, projection, depth and light.

## 1. What it is

A small mesh pass next to the sprite pass. `GlbReader` parses a model, `AnimationPalette` samples every clip into
skinning matrices once, `ModelInstanceBuilder` writes one 32 byte `ModelInstance` per visible entity each frame, and
`ModelRenderer` draws them all with one instanced draw inside the same rendering scope as the sprites. The vertex
shader applies the isometric projection itself, so a mesh lines up with the tiles to the pixel grid's scale.

The camera is fixed, tiles stay sprites, and only the characters are 3D.

## 2. Why it exists

The reference look (Project Zomboid since build 41) has skinned 3D characters seen through an isometric camera over 2D
tiles. With sprites, every character needs hand-drawn or pre-rendered frames for each of 8 directions, each clip and
each outfit. A mesh gets any yaw and any clip from one asset. The pass was added before buildings and lighting on
purpose, because depth and light rules shape everything built after it.

## 3. Abstractions

| Type | Assembly | Responsibility | Consumer |
| --- | --- | --- | --- |
| `GlbReader` | `Isopixel.Core` | Parse the supported glTF 2.0 binary subset; pure, no I/O | games, at load |
| `ModelData`, `ModelVertex`, `ModelClip`, `JointChannel` | `Isopixel.Core` | Mesh, joints, rest pose, keyframes | palette, renderer, builder |
| `AnimationPalette` | `Isopixel.Core` | Pre-sampled skinning matrices; `Locate` maps clip time to two frames | builder, renderer |
| `ModelRenderer` | `Isopixel.Render` | Pipeline, static buffers, per-slot instance buffers | `FrameRenderer.Models` |
| `ModelInstance` | `Isopixel.Render` | Ground point, depth, yaw, two frames, blend, tint | builder, shader |
| `ModelInstanceBuilder` | `Isopixel.Render` | `EntityStore` to instances: interpolate, cull, light | samples |
| `EntityPose` | `Isopixel.Render` | Render-only smoothing of yaw and clip changes | builder |
| `EntityLight` | `Isopixel.Render` | Sampled light as a tint | builder |

The simulation side supplies the inputs: entity definitions (a body or none), the 8-way `Facing8`, the current clip and
its time, and `AnimationSet` clips that name a `modelClip` and a `refSpeed`. See [sim](../sim.md) and
[content](../runtime/content.md).

A game owns the `ModelRenderer`: it creates it, assigns it to `FrameRenderer.Models` and disposes it before the frame
renderer.

## 4. How it works

```mermaid
flowchart LR
  subgraph load
    G[person.glb] --> R[GlbReader] --> D[ModelData] --> P[AnimationPalette.Build 30 Hz]
    D --> SB[vertex, index, palette buffers]
    P --> SB
  end
  subgraph frame
    E[EntityStore] --> PO[EntityPose.Step] --> B[ModelInstanceBuilder.Build]
    B --> IB[instance buffer of the frame slot]
  end
  SB --> V[model.vert: skin, rotate, project]
  IB --> V --> F[model.frag: shade, dither]
```

### Loading

The reader takes the first mesh (all primitives merged into one), the first skin and the animations:

- triangle lists only; `POSITION`, and optionally `NORMAL`, `COLOR_0`, `JOINTS_0`, `WEIGHTS_0`;
- at most 256 joints (indices up to 255), ordered parents first;
- `LINEAR` translation, rotation and scale channels; no sparse accessors;
- weights are normalised; a missing colour is white;
- textures and materials are ignored: colour comes from vertices.

A mesh without a skin becomes a single joint named `root`. Anything outside the subset throws `FormatException`
instead of rendering wrong. A clip the content asks for but the model lacks throws `KeyNotFoundException` when the
builder is constructed.

### The palette

`AnimationPalette.Build(model, fps)` walks each clip at a fixed rate (the sample passes 30), evaluates the channels
(slerp for rotation, lerp otherwise), composes joint world matrices down the hierarchy and stores
`inverseBind * world` for every frame and joint. A clip has `ceil(duration * fps)` frames. All clips share one array;
the matrix of a pose is at `frame * jointCount + joint`. The memory layout of the `System.Numerics` row-vector matrices
is what GLSL reads as a column-major `mat4`, so nothing is transposed.

`Locate(clip, seconds)` returns two absolute frame indices and a blend factor, looping and blending the last frame back
into the first.

The shipped placeholder, written by `eng/gen-test-model.py`, is a 1.83 m capsule figure with 7 joints, 452 vertices and
788 triangles, rigidly weighted, with clips `idle` (2 s), `walk` (1 s, authored for 1.5 m/s) and `jog` (0.7 s, authored
for 3.5 m/s). At 30 Hz that is 111 frames, under 50 KB of matrices.

### Clip time

The simulation picks idle, walk or jog and advances the clip clock at `moved speed / refSpeed` (rate 1 without a
`refSpeed`), so feet keep up with the distance actually covered. The builder interpolates between the clip times of the
last two ticks.

### Building instances

For each live entity whose definition has a body, the builder interpolates the position between ticks, rounds the
ground point to whole device pixels (`PixelZoom`, so characters move on the same grid as tiles), skips entities above
`maxLevel` or at opacity 0, culls with a box of 64 art pixels to each side, 200 above and 40 below, and writes the
instance. Opacity goes into the tint alpha. `total` counts everyone who wanted a slot, including those that did not
fit.

### Facing and smoothing

The sim keeps an 8-way facing derived from movement without trigonometry, so it stays deterministic. Yaw for facing
`k` is `atan2(Dy(k), Dx(k))`. `EntityPose` smooths only what is drawn:

- yaw turns toward the target the short way at `TURN_RATE` (720 degrees per second), so a reversal takes 0.25 s;
- while aiming, the target is the exact cursor direction instead of the 8-way facing;
- on a clip change the last drawn frame is held still and blended into the new clip over `CROSSFADE_SECONDS` (0.15);
  during that time the new clip is taken at its nearest sampled frame, because a shader blend has only two inputs;
- a reused entity slot is detected by its generation and starts fresh.

### Vertex shader

The draw is `vkCmdDraw(indexCount, instanceCount)` with no vertex or index buffers: the shader reads the index, then
the vertex, from storage buffers. For each vertex it:

1. blends up to four joints, each between the two palette frames;
2. converts model space (metres, Y up, facing +Z) to game space with `x = Z, y = X, z = Y`;
3. rotates by yaw about the vertical axis;
4. projects the offset from the ground point:

```text
screen = base + ((x - y) * 32, (x + y) * 16 - z * 39.1918)
depth  = entityKey + dot(offset, toCamera) * 2
```

The 64x32 diamond fixes an orthographic camera at yaw 45 and elevation 30 degrees with 1 tile = 1 m, so one metre of
height is `cos 30 * 32 * sqrt 2 = 39.19` pixels (`IsoProjection.MESH_HEIGHT_PX`).

### Sharing depth with sprites

The entity key is `IsoProjection.EntityDepthKey`: the key of the tile the entity stands in at layer 8, plus up to 3
units per axis for its position inside the tile; on stairs it is taken one diagonal nearer. The mesh adds about 2 units
toward the camera for its own geometry. Inside that narrow band the depth buffer resolves a body against itself and
against other bodies; against tiles and walls, which are 16 units apart per diagonal, the sprite keys decide. A
character therefore passes correctly behind and in front of walls and blocks without any sorting.

Instances use the same origin, zoom and `depthBias` as the sprites (`SceneView`). Depth test and write are on with
`GREATER_OR_EQUAL`. Culling is off because the projection flips handedness.

### Shading, light and fading

`model.frag` applies one fixed directional shade (0.55 ambient plus 0.45 diffuse) so capsule forms read as forms. World
light does not reach the shader: `EntityLight.ModelTint` computes sun, sky exposure, nearby lamps and ambient on the
CPU, encodes with gamma 1/2.2 (tints multiply in sRGB space) and puts the result in the instance tint. A partly visible
character is dithered with the same 4x4 Bayer pattern as sprites.

The see-through hole, line-of-sight shading and lower-floor dimming are sprite shader features and do not apply to
models. What a character shows is decided before drawing, by level and opacity
([character visibility](../../modules/character-visibility/README.md)).

## 5. Why this approach

### Meshes instead of pre-rendered sprites

Pre-rendering models into sprite sheets was proposed first and dropped once it was checked that the reference game uses
real 3D meshes. The 2D path still exists (`EntitySpriteBuilder`, `--entity-sprites`) and served as the comparison. Cost
of meshes: a second pipeline, a loader and a depth convention to maintain.

### Pre-sampled palette, skinning on the GPU

No skeleton is evaluated per entity on the CPU; an instance carries two frame numbers and a weight. Costs: memory grows
with clips times frames times joints, there is no procedural posing (look-at, IK, attachments), and every entity shares
one clip set. The vertex shader does four joint lookups on two frames per vertex; LOD meshes or baked vertex animation
were named as options if that becomes the limit.

### Vertex pulling and one instanced draw

The same pattern as the sprite pass: storage buffers, no input layout, one call for all characters. Cost: one renderer
holds one model; a second model needs a second `ModelRenderer` or a model table.

### A subset reader that fails loudly

Only what the engine can draw is accepted. A silent fallback would show a broken character and hide the cause.

Inferred: writing a small reader avoided a glTF dependency in `Isopixel.Core`; no source records a library being
evaluated.

### Smoothing outside the simulation

The first pass snapped the model between 8 yaw angles, while the reference game turns over a few frames. Turning and
clip cross-fades were added later, in the renderer only. The simulation, its determinism and its view cone still use the 8-way facing.

### Light as a tint

Models got 3D before the light system existed, and the light then reached them through the tint that was already there.

Inferred: this keeps the model shader free of the sprite pass's light inputs, at the price of one flat value per
character.

## 6. Invariants, limits and known debts

- `ModelVertex` is 48 bytes and `ModelInstance` 32; both must match the structs in `model.vert`.
- Joints must be ordered parents first.
- Every animation clip needs a `modelClip` that exists in the model, when models are drawn.
- A clip loops over `frame count / fps`, so its duration should be a multiple of 1/30 s.
- Inferred from the reader: transforms on non-joint ancestors (for example an armature object node) are ignored, so an
  exported rig that relies on them would be misplaced.
- The shipped model was generated by script and had not been opened in Blender or compared with a Blender-exported rig
  when the pass was built. That is the next real test of the loader.
- No textures, normal maps, materials, LOD, static mesh props or attachment points. Textured models need a texture
  binding and a shader path and are deferred to roadmap milestone E7.
- One model per frame.
- Rigid single-joint weights in the placeholder give stiff joints; loader and shader already take four weights.
- `EntityLight` ignores walls for lamps, so a lamp can light a character through a wall.
- Inferred from the code: the clip clock only runs forward, so walking backwards while aiming plays the forward gait.
- Inferred from the code: a second clip change during a cross-fade fades from the pose before the first change.
- The comment in `model.frag` still says there is no light system; light now arrives through the tint.

### Measurements

2026-12-10, M1 Pro (16-core GPU), macOS 26.6.2, MoltenVK 1.4.2, Release, IMMEDIATE present, 3200x1800, zoom 1, 1500
frames. These predate the lighting, the jog clip and `EntityPose`.

| Run | Period avg / p99 / max ms | Scene build avg / p99 ms | Tick avg ms |
| --- | --- | --- | --- |
| about 1950 visible meshes | 3.76 / 10.7 / 11.8 | 0.24 / 0.95 | 0.47 |
| same crowd as sprites | 3.75 / 10.3 / 10.5 | 0.27 / 3.2 | 0.71 |
| 8260 visible meshes (6.5M triangles) | 7.02 / 15.3 / 17.8 | 1.36 / 7.9 | 2.24 |

No allocations in any run, and a Debug run with validation and 200 entities reported nothing. A base M1 has about half
the GPU of the machine measured, so the 8260 figure does not carry over to it.

Depth precision was checked at the same time: float32 reverse-Z resolves about 0.12 key units at level 7 and much finer
at level 0, enough for the 2-unit band of a body.

## 7. Tests and verification

`tests/Isopixel.Tests/Models/ModelTests.cs` parses the shipped model (joints, vertex count, clips, height, facing),
checks normalised weights and that the rest pose skins to identity, rejects garbage and truncated files, checks palette
frame counts and looping, leg swing, the metre-to-pixel scale, facing snapping and yaw, the builder's interpolation,
depth band and culling, and that the shipped animation file maps onto the shipped clips.

`tests/Sample.Character.Tests/Render/PresentationTests.cs` covers the turn rate and the clip cross-fade.

The shaders and `ModelRenderer` are only exercised by running the sample.

## 8. Code map

| File | What is in it |
| --- | --- |
| `src/Isopixel.Core/Models/GlbReader.cs` | glb subset parser |
| `src/Isopixel.Core/Models/ModelData.cs` | vertex layout, joints, clips |
| `src/Isopixel.Core/Models/AnimationPalette.cs` | pre-sampling and frame lookup |
| `src/Isopixel.Render/ModelRenderer.cs, ModelInstance.cs` | pipeline and instance layout |
| `src/Isopixel.Render/ModelInstanceBuilder.cs, EntityPose.cs` | per-frame instances and smoothing |
| `src/Isopixel.Render/EntityLight.cs, EntityBodies.cs` | light tint, which definitions have a body |
| `src/Isopixel.Render/Shaders/model.vert, model.frag` | projection, skinning, shade |
| `eng/gen-test-model.py` | generator of the placeholder `person.glb` |

Related articles: [render overview](README.md), [sprites and shaders](sprites-and-shaders.md),
[frame and Vulkan](frame-and-vulkan.md), [core](../core.md), [sim](../sim.md),
[sample character](../../samples/sample-character.md),
[character visibility](../../modules/character-visibility/README.md).
