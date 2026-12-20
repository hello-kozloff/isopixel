# Character visibility

`Isopixel.Modules.CharacterVisibility` answers what one character can see and keeps that character visible on screen.
It computes line of sight, owns the fixed per-frame order in which the interior cuts, fog of war and entity fades run,
opens a small see-through hole for what the cuts leave, and can measure the result.

## What it is

| Part | Assembly | Role |
| --- | --- | --- |
| `VisionField` | CharacterVisibility (headless) | line of sight, view cone, perception circle |
| `VisibilityTuning` | CharacterVisibility | every live setting of the visibility and camera features |
| `VisibilitySystem` | CharacterVisibility.Render | the pipeline: owns all stages and runs them in order |
| `EntityFade` | CharacterVisibility.Render | opacity per entity |
| `PlayerOccluder` | CharacterVisibility.Render | the see-through hole around one character |
| `OcclusionAudit`, `Silhouette` | CharacterVisibility.Render | CPU measurement of how much of a person is visible |
| `VisibilityPanel` | CharacterVisibility.Render, `Tools/` | ImGui tuning panel |

The structure analysis and the cuts live in [building interiors](../building-interiors.md), the seen memory and the
sight mask in [fog of war](../fog-of-war.md), the follow camera in [character camera](../character-camera.md).

## Why it exists

A character-centred isometric view has two opposite needs: show the character and the space around them however many
walls stand in the way, and hide what the character has no way of knowing. Without the module the camera's view is
the character's view: enemies behind walls are drawn, rooms are either sealed or open, and a building to the
south-east simply covers the player.

Before the 2026-12-10 rewrite (M7.5) the engine had a 160 px x-ray circle around the player, dithered front walls, a
global level cut and no line of sight. The stated goal of the rewrite was behaviour like Project Zomboid that can be
measured and tested: walls cut by room, a covering building collapsed, levels per building, a small x-ray only for
small things, line of sight with cone and memory, windows. See [the reference set](pz-references.md).

It is a module, not engine core, because genre rules are opt-in ([ADR 0006](../../adr/0006-engine-not-game.md)): an RTS
or a tactics game needs a different notion of visibility. The engine only knows neutral contracts
([ADR 0008](../../adr/0008-engine-modules-samples-layout.md)).

## Abstractions

### Module graph

```mermaid
graph LR
  CV[CharacterVisibility] --> FOW[FogOfWar]
  CV --> BI[BuildingInteriors]
  CVR[CharacterVisibility.Render] --> CV
  CVR --> BI
  CVR --> FOW
  CVR --> FOWR[FogOfWar.Render]
  CVR --> BIR[BuildingInteriors.Render]
  FOWR --> FOW
  FOWR --> CV
  FOWR --> BI
  BIR --> BI
```

This is the allowed upper bound, checked by `tests/Isopixel.Tests/ArchitectureTests.cs` (the
`CharacterVisibility.Render` project does not need `BuildingInteriors.Render` today). Headless assemblies are
deterministic and reference no Vulkan, GLFW or ImGui package. Both halves of a module share one namespace.

### Public types

| Type | Contract | Implements / consumed by |
| --- | --- | --- |
| `VisionField` | `Update(world, x, y, level, facing, forwardX, forwardY, seen)` returns true when it recomputed; `CanSee`, `CouldSee`, `Disable` | implements `IVisibilityQuery`; used by `Cutaway`, `ViewCut`, `SightWindow`, `EntityFade` |
| `VisibilityTuning` | plain mutable settings with defaults and `Reset*` methods; no file format | `VisibilitySystem`, `VisibilityPanel`, the game's camera and hole code |
| `VisibilitySystem` | `Update(world, store, player, tuning, dt)` returns the `ViewCut` to draw with; `Disable(...)`; exposes each stage | the game |
| `EntityFade` | `Values` (alpha per store slot), static `Sees`, `Update`, `ShowAll` | entity, model and item builders take `Values` as opacities |
| `PlayerOccluder` | `At(x, y, z, level)` returns a `SeeThroughHole` | the game puts it into `SceneView.Hole` |
| `OcclusionAudit` | `VisibleFraction`, `Covers`, `CountCut` | captures and tests, never the frame path |
| `VisibilityPanel` | `Draw(camera, framebuffer, contentScale, system)` | the game's tool UI |

### Settings (defaults)

| Setting | Default | Source constant |
| --- | --- | --- |
| Sight range | 12 cells (max 20) | `VisionField.RANGE`, `RADIUS` |
| View cone | 110 degrees | `VisionField.CONE_DEGREES` |
| Perception circle | 1.5 cells | `VisionField.PERCEPTION` |
| Entity fade / sight fade / level fade | 0.3 / 0.25 / 0.2 s | `VisibilityTuning` |
| Collapse hold | 0.3 s | `ViewCut.DEFAULT_HOLD_SECONDS` |
| Cut stub / corner radius | 10 / 8 art px | `Cutaway.STUB`, `CORNER_RADIUS` |
| Hole radius / core opacity | 112 art px / 0 | `SeeThroughHole` |
| Wall thickness | 1.6 art px | `VisibilityTuning.WALL_THICKNESS` |
| Switches | line of sight, level cut, cutaway, hole, camera lock on; cursor hole off | `VisibilityTuning` |

## How it works

### One frame

`VisibilitySystem.Update` reads the player's position, level and 8-way facing from the entity store and runs:

```mermaid
flowchart TD
  A[1 StructureMap.Update] --> B[2 VisionField.Update, marks SeenMemory]
  B --> S[6 SightWindow.Update, if vision recomputed]
  S --> E{event?}
  E -- yes --> C[3 Room and Cutaway.PickRooms]
  C --> D[4 ViewCut.Update with the cut rooms]
  E -- no --> H[7 ViewCut.Step: holds and storey fade]
  D --> H
  H -- event or collapse change --> F[5 Cutaway.CutRooms and AddBuilding]
  H --> G
  F --> G[7 Cutaway.Step and SightWindow.Animate]
  G --> I[8 EntityFade.Update]
```

(The numbers are the stage numbers in the class comment; the drawing is in execution order.)

An **event** is: vision recomputed, structure relabelled, the player changed cell, level or facing, or the cutaway or
level cut switch changed. Standing still costs only the steps in 7 and 8. `Cutaway.PickRooms` runs before
`ViewCut.Update` on purpose, so that a room peeked into collapses its building in the same frame.

Without a live player, `Update` calls `Disable`: nothing is hidden, cut or shaded, and every entity fades back in. The
sample does the same for the free camera. `RelabelMs`, `VisionMs` and `SightMs` report the last frame's cost, -1 when a
stage did not run.

The constructor runs every stage twice on a scratch world with a private instance, so no first call compiles inside a
frame. No allocation happens after construction.

### Composing with the renderer

The system only decides. The game then draws, as `Sample.Character` does in `BuildScene`:

| Output | Handed to |
| --- | --- |
| returned `ViewCut` as `ViewCutLevels`, `Cutaway` as `CutawayWalls` | `ChunkMeshCache.Collect` |
| `Fade.Values` | entity sprite, model and item builders (with the view level left at the top, so cuts act through opacity) |
| `PlayerOccluder.At(...)` with tuned radius and core alpha | `SceneView.Hole` |
| view level, `WallThickness`, aim cursor | `SceneView.DimBelow`, `WallThickness`, `Cursor` |
| `Sight.Mask` | `SceneOutput.SetSight` |

See [sample character](../../samples/sample-character.md).

### VisionField: rays

The field is a 41x41 square (`SIDE` = 2 x `RADIUS` + 1) around the player's cell on the player's level. Positions are
quantised to **half cells** and rays use integer quarter-cell units, so the walk has no floating point and the origin
(the centre of the half cell) never lies on a cell boundary.

1. One ray goes from the origin to the centre of every border cell of the square (160 rays).
2. The ray walks the grid. Crossing an edge with a sight-blocking wall stops it. Passing exactly through a corner is
   blocked only if both ways around the corner are blocked.
3. Each cell entered within `RangeCells` is marked `COULD_SEE`. A solid floor block is seen and then stops the ray.
4. A `COULD_SEE` cell also gets `CAN_SEE` when it is inside the perception circle, or inside the view cone around the
   facing (no square roots: the dot product squared against cos squared, with a separate case above 180 degrees).
5. `CAN_SEE` cells are marked in `SeenMemory`.

A wall blocks sight when its tile is a wall that is solid and not `transparent`. So doors, posts, open gaps and
windows pass sight; windows still block movement. A solid floor-shaped tile blocks as a block.

Blockers are cached as one byte per cell (west edge, north edge, block) for the 3x3 chunks around the player's chunk,
read straight from chunk arrays. All 9 slots are compared every update, empty ones included: before M7.7 a chunk that
streamed in after the cache was filled was never noticed, its walls did not block, and the cells behind them were
remembered for good.

`Update` returns false, doing nothing, unless the half cell, the level, the facing, the cone, range or perception
setting, or one of the cached chunks changed.

Facing comes from the simulation: the player aims at the cursor while Space is held, and a 45 degree turn only counts
after 83 ms so that releasing a diagonal's two keys does not leave the cone turned ([sim](../../engine/sim.md)).

### EntityFade

One float per entity store slot. The target is 1 for the player; for others it is `Sees`:

- the view cut must draw its cell and level;
- on the player's level the cell must be in sight;
- **below** the player's level the cell of its column on the player's level must be in sight (seen through the open
  air above, the same rule the shader uses for lower levels);
- **above** the player's level nothing more: the view cut decides;
- with no vision field (free camera) everything is seen.

Alpha moves toward the target over 0.3 s and ends exactly on it. Dead slots drop to 0, so a new entity fades in. The
renderers dither partial alpha, keeping hard pixel edges.

### PlayerOccluder: the see-through hole

The cuts handle buildings. What is left (stairs, blocks, trees, walls not in front of a cut room) is handled by a
round hole in the sprite shader, centred 20 art px above the character's feet. `PlayerOccluder.At` builds the
`SeeThroughHole` with the depth key the character is drawn with. A sprite opens only if all of these hold:

- it is nearer than the character (ramped over one diagonal);
- it is taller than 48 px, or at least half a level nearer in depth (a higher level);
- it is not cut to a stub;
- its cell is on the character's level or above, at most one cell north or west and at most 3 diagonals south-east;
- its **drawn shape** can overlap the body box (24 x 74 px): a wall is tested as the parallelogram of its slab, so the
  side wall next to the player stays solid.

Inside the radius the sprite turns to `CoreAlpha`, blending back to opaque in the outer quarter. While aiming, an
optional second hole follows the cursor over any tall uncut sprite (off by default since a playtest: it made houses
see-through). The rules are written twice, in `SeeThroughHole` and in the shaders; see
[sprites and shaders](../../engine/render/sprites-and-shaders.md). `PlayerOccluder` itself only aliases the constants;
it is the module-side factory left after the hole became an engine contract in E0.

### OcclusionAudit

`VisibleFraction(sprites, masks, silhouette, hole)` takes each opaque pixel of a person's outline and asks whether any
nearer sprite covers it after the shader's rules: the 1-bit alpha mask (mirrored sprites included), the wall cut
(removed pixels and opening outlines), the hole, the tint alpha and the 4x4 Bayer dither on art pixels. It is the
number behind "the player is visible". The sample's `--capture` prints it as an `audit` line together with probe people
standing around the player, the cut, hidden and upper sprite counts and collapsed buildings.

A screenshot check by eye does not scale to thousands of positions and cannot gate a change; counting cut sprites
alone would reward "hide everything", so the audit reports visibility and the amount hidden together.

### VisibilityPanel

An ImGui window "Visibility" with sections Sight, See-through, Buildings, Camera and Overlays, bound to
`VisibilityTuning`, with per-section reset and "Reset all". The one overlay outlines the cells of the player's room.
It edits a copy and assigns it back, so it does not allocate while shown. `Diamond` and `ToWindow` are public helpers
for drawing cell outlines. The same objects are reachable at run time through the [probe](../../engine/runtime/probe.md)
as `tuning` and `visibility`.

## Why this approach

**One class owns the order.** Before M7.7 the sample's simulation driver held eight visibility objects, their dirty
flags and two disable paths. The order matters (peek before collapse, collapse before edge targeting), so it now lives
in one documented place that a game calls once. The cost: the pipeline is built around one player.

**Rays to the border, not a flood or shadowcasting.** The plan asked for integer rays with a blocker test on every
crossed edge; walls live on edges, and the corner rule is explicit. A later hand check marked every cell of the disc
in an open field and found no leaks from a walled room. No source records a comparison with other algorithms.

**Event driven on half cells.** Recomputing each frame is wasted work: standing still costs one recompute. Project
Zomboid recomputes on the same events. Cost: the result steps in half cells, which the shade fade hides.

**Cone and circle.** The values started at Project Zomboid B42's 144 degrees and 3.5 cells with the sight radius 20.
They are now 110 degrees, 1.5 cells and a range of 12, all sliders (changed 2026-12-12; no reason was recorded).

**Entities below by column, above by cut.** A user decision in M7.7: before it, every NPC on the ground floor was drawn
from upstairs, including those behind walls.

**Peeking collapses the building.** A user decision in M7.7: cutting the room behind a window while the house kept its
storeys left a facade floating above stubs.

**A hole in addition to the cuts.** The old single 160 px circle made everything in front see-through. It shrank to
1.75 cells and was restricted to sprites that can actually cover the character.

**Tuning as a live object, no config file.** The M7.5 plan chose live ImGui tuning without JSON at that stage.

**Fade by dithering, not blending.** Sprites keep depth writes and hard edges, with no sorting and no second pass
(decided in M5, kept since).

## Invariants, limits and known debts

- One viewer. `Update` takes one `EntityId`, the shader holds one hole with one body box and one sight window.
  Multiple viewers, factions and data-driven holes are roadmap E2 ([roadmap](../../roadmap.md)). Open questions from
  the E1 review: factions as a registered entity column, and holes in a storage buffer instead of push constants.
- `VisibilityTuning` also carries camera settings; they move when camera modes arrive (E2).
- Doors have no open or closed state: they always pass sight.
- NPCs have no vision of their own.
- Entities above the player's level are shown whenever their level is drawn, with no line of sight test.
- From the code: storeys hide instantly while `EntityFade` takes 0.3 s, so an entity on a storey that just collapsed
  fades out over an already hidden floor.
- There are no fence, tree or furniture rules; the hole treats every tall sprite alike.
- The audit does not model the redrawn wall top at non-default thickness, the cursor hole, sight shading or 3D models
  (it uses a sprite silhouette for the person).
- Event driven loops need `AggressiveOptimization`: without it they stayed on tier-0 code (0.5 ms per vision recompute
  in the game against 0.017 ms in a test).
- Allocation tests take the fewest of a few attempts: a GC from another thread can move the per-thread counter.

### Measurements

Occlusion, player's visible share without the hole, before (M7.5 phase 0 baseline) and after, Release captures at
zoom 2, 3200x1800, hour 12, 2026-12-10:

| Scenario | before | after |
| --- | --- | --- |
| inside, upper | 0.891 | 1.000 |
| behind4, street | 0.000 | 1.000 |
| doorway, stairs | 1.000 | 1.000 |

Cost, Release, `--town --walk`, 1500 frames, median of 5 interleaved runs per build, M7.7 refactor before and after
(2026-12-11; machine not stated in the report, the prototype used an Apple M1 Pro):

| Metric (ms) | before | after |
| --- | --- | --- |
| visibility avg / max | 0.173 / 0.81 | 0.092 / 0.91 |
| vision recompute avg / max | 0.256 / 2.47 | 0.217 / 0.53 |
| sight window avg / max | 0.086 / 1.48 | 0.062 / 0.30 |
| CPU work avg / p99 | 0.845 / 1.388 | 0.806 / 1.305 |

Steady allocations 0 B in both. Run-to-run noise on that machine was up to 0.15 ms.

## Tests and verification

| Test file | What it pins |
| --- | --- |
| `tests/Sample.Character.Tests/World/VisionFieldTests.cs` | walls, doors, windows, corners, blocks, cone and circle, memory, recompute on events, late chunks, 0 B, determinism, entity fade, peek |
| `tests/Sample.Character.Tests/Render/VisibilitySystemTests.cs` | peek collapses and cuts, walls rise with storeys, everything off without a player, 0 B walk |
| `tests/Sample.Character.Tests/Render/RoomOcclusionAuditTests.cs` | every room cell and facing shows the player and the room |
| `tests/Isopixel.Tests/Modules/CharacterVisibility/PlayerOccluderTests.cs` | hole position, size, range, depth |
| `tests/Isopixel.Tests/Modules/CharacterVisibility/OcclusionAuditTests.cs` | the audit against walls, fades, stubs, dither |
| `tests/Isopixel.Tests/Modules/CharacterVisibility/VisibilityTests.cs` | room detection and faded entities skipped by the builder |
| `tests/Isopixel.Tests/Render/ShaderConstantsTests.cs` | shader constants equal the C# ones |

Seven fixed viewpoints (`inside`, `upper`, `behind4`, `street`, `doorway`, `stairs`, `peek`) are captured by
`eng/capture-scenarios.sh` and compared by the regression gate ([build, test, gates](../../tooling/build-test-gates.md)).
The feel of fades, cuts and aiming still needs a person at the keyboard; the reports list those hand checks as not done.

## Code map

| File | Contents |
| --- | --- |
| `src/Isopixel.Modules.CharacterVisibility/VisionField.cs` | rays, cone, blockers |
| `src/Isopixel.Modules.CharacterVisibility/VisibilityTuning.cs` | live settings and resets |
| `src/Isopixel.Modules.CharacterVisibility.Render/VisibilitySystem.cs` | the pipeline, prewarm |
| `src/Isopixel.Modules.CharacterVisibility.Render/EntityFade.cs` | per-entity opacity and the `Sees` rule |
| `src/Isopixel.Modules.CharacterVisibility.Render/PlayerOccluder.cs` | hole factory |
| `src/Isopixel.Modules.CharacterVisibility.Render/OcclusionAudit.cs` | `Silhouette`, `OcclusionAudit` |
| `src/Isopixel.Modules.CharacterVisibility.Render/Tools/VisibilityPanel.cs` | panel and room overlay |
| `samples/Sample.Character/Sample.Character/SimulationDriver.cs` | how a game drives it |

Related articles: [building interiors](../building-interiors.md), [fog of war](../fog-of-war.md),
[character camera](../character-camera.md), [PZ references](pz-references.md),
[chunk meshing and wall cut](../../engine/render/chunk-meshing-and-wall-cut.md),
[sprites and shaders](../../engine/render/sprites-and-shaders.md),
[editor and menu](../../engine/runtime/editor-and-menu.md).
