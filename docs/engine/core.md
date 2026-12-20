# Core: math, time, pixels and content primitives

`Isopixel.Core` is the bottom of the engine: the isometric projection and camera, the frame pacer, image and model
readers, the atlas packer, content-file rules and a few small utilities. It has no project references, no GPU code and
no file I/O, so everything in it runs in a headless unit test.

## What it is

One assembly (`src/Isopixel.Core`) with independent, small pieces grouped by folder:

| Area | Namespace | Contents |
| --- | --- | --- |
| Projection and camera | `Isopixel.Core.Iso` | `IsoProjection`, `IsoCamera` |
| Time | `Isopixel.Core.Timing` | `FramePacer` |
| Images | `Isopixel.Core.Imaging` | `RgbaImage`, `PngReader`, `PngWriter`, `ImageScaling` |
| Atlas | `Isopixel.Core.Atlas` | `ShelfPacker`, `AtlasRect`, `SpriteManifest` |
| Models | `Isopixel.Core.Models` | `GlbReader`, `ModelData`, `AnimationPalette` |
| Content files | `Isopixel.Core.Content` | `JsonContent`, `ContentException` |
| Diagnostics | `Isopixel.Core.Diagnostics` | `RollingSamples` |
| Utilities | `Isopixel.Core` | `Hashing`, `EntityId` |

The project is marked `IsAotCompatible` and `IsopixelDeterministic`. The second flag adds a banned-API analyzer
(`eng/BannedSymbols.Deterministic.txt`): wall clock, `Stopwatch`, `System.Random`, `Guid.NewGuid`, `Parallel` and LINQ
do not compile here.

## Why it exists

Every layer above needs the same answers to a few questions: where does a world position land on screen, which of two
things is nearer, how is a PNG turned into texels, what does a broken content file say. If each layer answered them on
its own, the mesher, the sprite shader, the model shader, picking and the camera would drift apart by a pixel or a
depth unit, and a bug would only show on screen. Core holds one definition of each, as pure functions and plain data
that tests can check without a window.

## Abstractions

| Type | Responsibility | Main consumers |
| --- | --- | --- |
| `IsoProjection` | World to screen and back, depth keys, the constants of the 2:1 view | Render, Runtime, camera and visibility modules, samples |
| `IsoCamera` | Centre, integer zoom, pixel-snapped viewport origin, cursor to art pixel | Runtime (host, editor, overlay, probe), `CameraRig`, samples |
| `FramePacer` | Measured frame period to the time step the game advances by | `GameHost` |
| `RgbaImage` | Tightly packed RGBA8, row 0 at the top | atlas, masks, captures |
| `PngReader`, `PngWriter` | The content pipeline's PNG subset in, deterministic captures out | `ContentLoader`, `GameHost`, probe |
| `ImageScaling` | Integer box downscale with alpha weighting | splash logo, probe screenshots |
| `ShelfPacker` | Places rectangles on fixed-size pages | `SpriteAtlas`, the editor's tile icons |
| `SpriteManifest` | The ordered list of sprites and models of a content root | `ContentLoader` |
| `GlbReader`, `ModelData`, `AnimationPalette` | Skinned mesh and pre-sampled poses | model renderer, samples |
| `JsonContent`, `ContentException` | Shared strictness and error format of definition files | every content parser |
| `RollingSamples` | Ring of float samples with average, max, percentile | `FrameStats`, `WorldStats` |
| `Hashing` | Stateless integer hash for procedural content and AI | sample terrain, item scatter, wanderers |
| `EntityId` | Generational entity handle | Sim and modules |

Inferred: `EntityId` sits in Core rather than in Sim so that code which only needs to name an entity does not have to
depend on the simulation's types.

## How it works

### Coordinate spaces

| Space | Unit | Notes |
| --- | --- | --- |
| World | tiles for x and y, levels for z | 1 tile is 1 m; +x goes down-right on screen, +y down-left, +z up |
| Screen ("art pixels") | pixels of the art at zoom 1 | Y down, origin at world (0, 0, 0) |
| Device pixels | framebuffer pixels | art pixels times the integer zoom, relative to the snapped origin |

The projection is a 2:1 diamond, 64 x 32 art pixels per tile, and 96 art pixels per level:

```text
screenX = (x - y) * 32
screenY = (x + y) * 16 - z * 96
```

`ToWorld` is the inverse on a chosen level plane: a screen point alone does not determine a height, so the caller
supplies it. `LEVEL_HEIGHT` (96) is the height wall sprites are authored to.

3D models must line up with the 2D tiles. The 64 x 32 diamond fixes an orthographic camera at 45 degrees yaw and 30
degrees elevation, so one metre of height covers `cos 30 * 32 * sqrt 2` = 39.19 art pixels (`MESH_HEIGHT_PX`). One
level is therefore about 2.45 m. The model renderer details are in [render/models.md](render/models.md).

### Depth keys

All sprites and meshes share one depth buffer, so draw order is a single float per thing: larger is nearer.

```text
key = level * 262144 + (x + y) * 16 + layer      (layer 0..15, breaks ties inside one tile)
```

- Level dominates: anything on a higher level is nearer than everything on a lower one. A visibility audit
  (prototype phase, 2026-12-10..11) found that this causes no overlap errors with the current art, because walls and
  blocks are exactly one level high: a level-0 sprite one or more diagonals in front never overlaps level-1 geometry.
  Art taller than a level would break that assumption.
- Within a level, the diagonal `x + y` decides, then the layer. 16 units per diagonal is exactly the room 16 layers
  need.
- A person uses `EntityDepthKey`: the key of the tile they stand in, on layer 8, plus
  `(fracX + fracY) * 3`. The sum stays below 16, so a walker never leaves its diagonal band. Using the continuous
  position instead was found wrong in M3: an entity at `x + y = 10.3` standing in the tile of
  diagonal 9 drew over a block of diagonal 10.
- On stairs (height above the whole level) the key is computed one tile further along both axes, so the steps just
  ahead do not cut across the legs. The code comment calls this "one diagonal nearer"; numerically `x + y` grows by 2.

The GPU receives `clamp((key - bias) * (1 / DEPTH_RANGE), 0, 1)` with a `GreaterOrEqual` test on a D32 float buffer
cleared to 0 (reverse-Z). `DEPTH_RANGE` is 2^21 = 8 levels of 2^18.

`DepthBiasAround(worldX, worldY)` is subtracted from every key and is recomputed from the camera each frame. Global
keys (the first design) clamped to 0 at negative coordinates and lost float precision far from the origin (found in
M2, 2026-12-10). With the bias, the camera's own diagonal on level 0 maps to 32768 (`DEPTH_BIAS_HEADROOM`), leaving
2048 diagonal units behind it before clamping. M3.5 measured about 0.12 key units of float resolution at level 7,
and far finer at level 0.

### Pixel-perfect camera

`IsoCamera` holds a centre in art pixels and a zoom step from `ZoomSteps` = 1, 2, 3, 4, 6, 8 device pixels per art
pixel (the initial step is 2). `SnappedOrigin` returns the viewport's top-left corner rounded so that
`origin * zoom` is a whole number: art texel boundaries then always fall on device pixel boundaries and sprites do
not shimmer while the camera moves.

Snapping the origin alone is not enough when the camera chases a walker: the walker and the world round
independently, and the walker wobbles by a pixel against the screen. The optional `Anchor` (the followed point)
fixes that:

```text
a      = round(anchor * zoom)                              the walker on the device pixel grid
offset = round(anchor * zoom - (centre * zoom - view / 2)) where the walker should sit in the viewport
origin = (a - offset) / zoom
```

The walker's screen position is `offset`, which changes only when the camera's distance to the walker changes by a
pixel. The follower must draw the anchored entity at `SnapToPixel` of its position. A non-finite anchor is ignored.

`ZoomBy` keeps the art pixel under the cursor fixed: it converts the cursor with the old zoom, changes the step,
converts again and moves the centre by the difference. `SetZoom` accepts only the listed steps and throws otherwise.
The spring follow itself lives in the [character camera module](../modules/character-camera.md).

### Frame pacing

With vsync the display shows frames at whole multiples of its refresh interval, but the measured period jitters
around them (OS wake-up, timestamp placement). Fed to the simulation accumulator, interpolation and camera springs,
that jitter shows as uneven motion. `FramePacer.Step(measured)` removes it:

```mermaid
flowchart TD
    M[measured period] --> K{"within 15% of k * interval, k = 1..4?"}
    K -- yes --> S["step = k * interval; learn interval if k = 1"]
    S --> P["residual += measured - step; pay back 1% of residual"]
    K -- no --> R["return measured; after 16 misses in a row, re-seed interval"]
```

- The interval is learned from the periods themselves: a plain average at first, then a running average with rate
  0.005. No display query is needed.
- The difference between measured and snapped time is not thrown away but paid back at 1 percent per frame, so game
  time follows the wall clock. A 1 ms jitter moves a step by 0.01 ms.
- Re-seeding after 16 consecutive misses handles a moved window (another refresh rate) or vsync turned off.
- A zero, negative or NaN period returns 0.

The host then clamps the step to 0.1 s; with `HostOptions.FixedStep` it ignores the pacer's result and uses 1/120 s
(see [runtime](runtime/README.md)).

### PNG in and out

`PngReader` accepts 8-bit RGB or RGBA, non-interlaced: the formats Aseprite and the test sprite generator export.
It concatenates the `IDAT` chunks, inflates them with `ZLibStream`, reverses the five scanline filters and widens RGB
to RGBA with alpha 255. Everything else (palette, grayscale, 16-bit, interlace) throws. Pixels stay sRGB encoded,
because the atlas texture has an sRGB format and the hardware decodes it
([ADR 0003](../adr/0003-color-pipeline.md)). Chunk CRCs are not verified.

`PngWriter` writes RGBA with filter 0 on every row and `CompressionLevel.Fastest`, with its own CRC-32 table. The goal
is that the same frame gives the same bytes, so captures can be compared by hash.

`ImageScaling.BoxDownscale` shrinks by an integer factor. Colour is averaged weighted by alpha, so transparent texels
do not darken the edges. It exists because the BRUTAL logo (4096 x 896) is wider than a 2048 atlas page and its
license allows scaling only: the host shrinks it 4x.

### Atlas packing and the sprite manifest

`ShelfPacker` places rectangles left to right on horizontal shelves, opens a new shelf below when a row is full and
a new page when a page is full. Each rectangle gets a 1 texel gutter on every side, so nearest sampling cannot bleed
into a neighbour. A rectangle that cannot fit any page throws; running out of pages returns `false`. The host's
defaults are 4 pages of 2048 x 2048 (`HostSetup`), which are the layers of one texture array.

`SpriteManifest` parses `assets/sprites.json`:

```text
{ "schema": 1,
  "sprites": [ { "name", "file", "mask"? (default true) } ],
  "models"?: [ { "name", "file" } ] }
```

Atlas order is manifest order, so page layout, and with it every capture hash, is a function of this file and not of
the file system. Duplicate names are errors. `mask` controls whether the loader builds a CPU hit mask for the sprite.
Loading is described in [runtime/content.md](runtime/content.md).

### Content files and errors

Every definition file of the engine and modules follows the same rules, implemented once in `JsonContent`
([ADR 0010](../adr/0010-content-definitions.md)):

- the root is an object with `"schema": 1`; a missing or other version is an error;
- unknown properties are errors, at the root and in every entry;
- typed getters report a wrong type with the file, the entry and the property;
- errors are `ContentException` (a `FormatException`) with `File` and `Entry`, for example
  `tiles.json: tiles[17] 'water': unknown property 'water'`.

Parsers take the text plus a source name used only in messages; reading the file is the caller's job.

### Models: glb and animation palettes

`GlbReader` reads a deliberately small subset of glTF 2.0 binary: all primitives of the first mesh merged into one
triangle list with `POSITION`, `NORMAL`, `COLOR_0`, `JOINTS_0`, `WEIGHTS_0`, the first skin, and `LINEAR` TRS
animations. Textures and materials are ignored (vertex colours only). Sparse accessors, other interpolations, other
primitive modes, joint indices above 255 and joints listed before their parents throw `FormatException`. A file
without a skin becomes a static model with one identity joint.

`ModelVertex` is a 48-byte std430 layout that must match `model.vert`. `AnimationPalette.Build` samples every clip at a
fixed rate into `joint world * inverse bind` matrices, so the GPU only looks up two frames and blends them: there is
no per-entity skeleton work on the CPU. The full story is in [render/models.md](render/models.md).

### Small utilities

- `Hashing.Hash2(x, y, seed)` is a stateless integer hash, `Unit` maps it to [0, 1). Generators use it instead of a
  sequential random stream, so a result depends only on coordinates and seed, never on the order of generation.
- `RollingSamples` allocates only in its constructor. `Percentile` is nearest rank and sorts into a scratch buffer.
  `OldestIndex` is the offset a ring-aware plot needs.
- `EntityId(Index, Generation)`: the generation changes when a slot is reused, so a stale id never names a newer
  entity. `EntityId.None` has index -1. The store that issues ids is described in [sim.md](sim.md).

## Why this approach

**A separate bottom assembly with no dependencies.** Engine, module and sample code are split by assembly so the
compiler enforces the direction ([ADR 0008](../adr/0008-engine-modules-samples-layout.md)); projection and parsing
sit at the bottom where both headless logic and rendering can use them.

**Pure functions, no I/O, no clock.** Time and bytes are passed in. The cost is that the runtime has to do the
reading and the timing; the gain is that the pacer, the camera and every parser are unit tests.

**Integer zoom only.** Rejected: the smooth zoom of the reference game (Project Zomboid), which was reviewed during
the M7.5 camera work and not adopted in order to stay pixel-perfect. Cost: coarse zoom steps and no fractional
scale. The roadmap's future strategy camera asks for smooth zoom, so this is open there.

**Depth as one float key instead of sorting.** The sprite pass writes depth and does no CPU sorting (100k sprites in
one draw, M1). Cost: the key layout bounds the world (8 levels), and nothing translucent can rely on it.

**Camera-relative depth bias instead of a wider depth format.** It fixes negative and far coordinates with one push
constant and keeps D32 (D24 is not available on MoltenVK).

**Own frame pacer instead of raw deltas.** Measured in M7.6: jitter reached the simulation, interpolation and camera
springs. Inferred: asking the display for its interval was avoided because learning it also covers vsync off and
moving between monitors without platform code.

**Hand-written PNG and glb readers.** Inferred: the inputs are a narrow, known subset produced by our own tools, a
library would add a dependency and AOT risk, and a small reader can fail loudly on anything it does not fully
support. Cost: exporting from another tool can hit an unsupported feature, which the error names.

**Strict content parsing.** Decided in ADR 0010: a typo must not silently become a default, and a schema number gives
saves and migrations a hook. Cost: any new field needs an engine change before content may use it.

**Manifest instead of folder scans.** Before E1 the sample loaded every PNG of a folder, so atlas pages depended on
the file system. A PNG that the manifest does not list is a test failure, not a runtime error, because a shipped game
may carry extra files.

## Invariants, limits and known debts

- `DEPTH_RANGE` covers 8 levels. More levels, or art taller than a level, needs a different depth mapping.
- Keys are computed in float32 world units before the bias is applied on the GPU, so at very large coordinates
  (`x + y` in the millions) layer-sized differences are lost.
- `IsoCamera.SnappedOrigin` allocates 72 B per call in unoptimised (Debug) code because of the
  `Anchor is { } anchor` pattern on a nullable tuple; Release is 0 B (measured in E0, 2026-12-12). Not fixed.
- `FramePacer` re-seeds from a single sample, so it can learn a wrong interval from one outlier and needs another 16
  misses to recover.
- `PngReader` does not check CRCs; `GlbReader` ignores textures and materials (planned with textured models,
  roadmap phase E7). Clips are pre-sampled, so memory grows with clips x frames x joints (M3.5: 90 frames x 7 joints =
  40 KiB at 30 Hz).
- `JsonContent` does not detect a property written twice in one object.
- `PngWriter` output is byte-stable for one build of the runtime's zlib; do not assume identical hashes across
  .NET versions or platforms (inferred from the dependency on `ZLibStream`).
- `ShelfPacker` never frees space; an atlas is built once per run.

## Tests and verification

All in `tests/Isopixel.Tests` unless noted; no GPU needed.

| Test file | What it pins |
| --- | --- |
| `Core/IsoProjectionTests.cs` | inverse projection, diamond axes, depth ordering, bias range at any position, origin snapping, zoom about the cursor |
| `Modules/CharacterCamera/CameraFeelTests.cs` | an anchored walker keeps its screen pixel; the pacer under +-0.8 ms jitter without drift and after a refresh change |
| `Core/PngReaderTests.cs`, `PngWriterTests.cs` | decode of shipped tiles, rejection, CRC check value, round trip, same bytes |
| `Core/ImageScalingTests.cs` | box filter and alpha weighting |
| `Core/ShelfPackerTests.cs` | no overlap, page budget, oversize, determinism |
| `Core/ContentSchemaTests.cs` | schema and unknown-property errors; every shipped content file parses |
| `Core/HashingTests.cs`, `RollingSamplesTests.cs` | hash stability, statistics, no allocation |
| `Models/ModelTests.cs` | shipped glb, weights, rest pose, palette looping, mesh height scale |
| `Sample.Character.Tests/Render/SpriteManifestTests.cs` | manifest parsing, every PNG listed once, order |
| `SourceRulesTests.cs` | no folder scans for content |

## Code map

| File (under `src/Isopixel.Core`) | What is in it |
| --- | --- |
| `Iso/IsoProjection.cs` | projection, constants, depth keys and bias |
| `Iso/IsoCamera.cs` | zoom steps, snapping, anchor, cursor mapping |
| `Timing/FramePacer.cs` | frame period snapping |
| `Imaging/PngReader.cs`, `PngWriter.cs`, `ImageScaling.cs` | image I/O and scaling |
| `Atlas/ShelfPacker.cs`, `SpriteManifest.cs` | packing and the content manifest |
| `Models/GlbReader.cs`, `ModelData.cs`, `AnimationPalette.cs` | models and poses |
| `Content/JsonContent.cs`, `ContentException.cs` | definition file rules |
| `Diagnostics/RollingSamples.cs` | sample ring |
| `Hashing.cs`, `EntityId.cs` | utilities |

Related articles: [world](world.md), [sim](sim.md), [render](render/README.md), [models](render/models.md),
[runtime](runtime/README.md), [content](runtime/content.md), [character camera](../modules/character-camera.md),
[build, test and gates](../tooling/build-test-gates.md).
