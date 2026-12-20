# Architecture

The assemblies, how they may depend on each other, the contracts between engine and modules, and what happens in a
frame. Start here, then open the article of the part you need.

## Three kinds of projects

| Kind | Projects | May reference |
| --- | --- | --- |
| engine | `Isopixel.Core`, `.World`, `.Sim`, `.Persistence`, `.Render`, `.Runtime` under `src/` | engine projects below it |
| module | `Isopixel.Modules.*` under `src/` | the engine and the modules before it in the module graph |
| sample | everything under `samples/` | engine, modules, its own projects |

`tools/Isopixel.Probe` is a developer tool that references no engine project: it only speaks the probe's wire protocol.

Why assemblies and not folders or namespaces: "the engine never references a module" becomes a compiler fact instead of a
review convention ([ADR 0008](../adr/0008-engine-modules-samples-layout.md)).

## Assemblies

| Assembly | Kind | Role | Article |
| --- | --- | --- | --- |
| `Isopixel.Core` | engine | Iso projection and camera, frame pacing, PNG and glb readers, atlas packing, content errors, hashing, statistics | [core](../engine/core.md) |
| `Isopixel.World` | engine | Chunks, world map, tile registry, lighting, world-side contracts | [world](../engine/world.md) |
| `Isopixel.Sim` | engine | Entity store, definitions, fixed tick, behaviours, animation | [sim](../engine/sim.md) |
| `Isopixel.Persistence` | engine | Saving edited world chunks to a map file | [persistence](../engine/persistence.md) |
| `Isopixel.Render` | engine | Vulkan context, sprite and model renderers, chunk mesh cache, cut and sight contracts | [render](../engine/render/README.md) |
| `Isopixel.Runtime` | engine | App host, frame loop, streaming, input, editor, debug overlay, probe | [runtime](../engine/runtime/README.md) |
| `Isopixel.Modules.CharacterCamera` | module | Follow camera | [character camera](../modules/character-camera.md) |
| `Isopixel.Modules.FogOfWar` (+ `.Render`) | module | Seen memory and the sight mask | [fog of war](../modules/fog-of-war.md) |
| `Isopixel.Modules.BuildingInteriors` (+ `.Render`) | module | Structure map, room cutaway, per-building levels | [building interiors](../modules/building-interiors.md) |
| `Isopixel.Modules.CharacterVisibility` (+ `.Render`) | module | Line of sight, view cone, per-frame visibility system | [character visibility](../modules/character-visibility/README.md) |
| `Isopixel.Modules.Items` (+ `.Render`) | module | Item definitions, inventory, items on the ground | [items](../modules/items.md) |
| `Sample.Character.Sim`, `Sample.Character` | sample | Demo content and rules, the executable | [sample](../samples/sample-character.md) |
| `Isopixel.Probe` | tool | Command line and MCP client of the probe | [probe client](../tooling/probe-client.md) |

A module that has both headless logic and GPU or ImGui code is split in two assemblies, `X` and `X.Render`, which
share the namespace `Isopixel.Modules.X`. A game adds one `using` per module; the split is an assembly concern, so that
the headless half can be deterministic and testable without a GPU.

## Module graph

Arrows mean "may reference". This is the upper bound checked by the tests; a project lists only what it needs.

```mermaid
graph TD
    CV[CharacterVisibility] --> FOW[FogOfWar]
    CV --> BI[BuildingInteriors]
    BIR[BuildingInteriors.Render] --> BI
    FOWR[FogOfWar.Render] --> FOW
    FOWR --> BI
    FOWR --> CV
    CVR[CharacterVisibility.Render] --> CV
    CVR --> BI
    CVR --> BIR
    CVR --> FOW
    CVR --> FOWR
    IR[Items.Render] --> I[Items]
    CC[CharacterCamera]
```

Two allowed edges are unused today: `CharacterVisibility.Render` does not reference `BuildingInteriors.Render`, and
`Items.Render` references `Items` but reads the item columns of the entity store.

Modules set `DisableTransitiveProjectReferences`. Without it the SDK passes references through, a module compiles against
projects it never names, and its csproj stops describing its real dependencies.

## Rules enforced by `ArchitectureTests`

1. Every project is classified (engine, module, sample, tests, tool) and has a reference rule.
2. Engine projects reference only engine projects.
3. No engine project references a module or a sample; no module references a sample.
4. Module references follow the graph above, and the graph is acyclic.
5. Headless projects (Core, World, Sim, Persistence, headless modules, `Sample.Character.Sim`) reference no Vulkan,
   GLFW or ImGui package and are deterministic (Persistence is exempt from the bans).
6. `Isopixel.Tests` references no sample.
7. Among engine projects only Render and Runtime use presentation packages.
8. The BRUTAL logo ships with the runtime, and `HostOptions.NoSplash` is the only public member that skips the splash.

## Contracts: how the engine talks to modules

Where the engine would have needed a module type, the engine owns a small neutral contract and the module implements it.
This is dependency inversion with the same maths as before the split.

| Contract | Assembly | Implemented or used by |
| --- | --- | --- |
| `IVisibilityQuery` | World | `VisionField`; read by `Cutaway` and `ViewCut` |
| `WallCut`, `WallCutState` | World | `Cutaway`, `IWallCut` |
| `WallOpening`, `TileDef.Opening` | World | `ChunkMeshCache`, for the opening outlines of cut walls |
| `IEntityBehaviour` | Sim | the sample's `WandererBehaviour` |
| registered columns (`EntityStore.AddColumn<T>`) | Sim | `ItemColumns`, `WandererBehaviour` |
| `SeeThroughHole`, `SightMask`, opacity spans | Render | `PlayerOccluder`, `SightWindow`, `EntityFade` |
| `ILevelCut`, `IWallCut` | Render | `ViewCutLevels`, `CutawayWalls` (structs, so the JIT specialises the mesher) |
| `IGame`, `GameContext`, `HostOptions` | Runtime | the sample's games |
| `InputMap`, `InputBindings`, `ContentLoader` | Runtime | sample input, camera, editor |

## Frame and tick

One thread runs the loop in `GameHost`, which calls the game through `IGame`.

```mermaid
sequenceDiagram
    participant H as GameHost
    participant G as IGame
    participant S as EntitySimulation
    participant R as FrameRenderer
    H->>H: poll events, pump probe, BeginFrame, pace delta, read input
    H->>G: Update(frame)
    G->>S: 0..n fixed 60 Hz ticks from intent
    H->>H: stream chunks of the registered world
    H->>G: BuildScene(frame, output)
    G->>G: visibility, cached chunk sprites, entities, items, models
    H->>H: ImGui: overlay, then G.DrawTools
    H->>R: EndFrame: scene pass, overlay pass, present
    H->>H: statistics, captures, smoke driver
```

- The frame delta is snapped to whole refresh intervals (`FramePacer`), so timing jitter does not reach the simulation.
- The simulation runs at a fixed 60 Hz; rendering interpolates between the last two ticks.
- The camera snaps its origin to whole device pixels.
- Steady state allocates 0 bytes per frame and per tick in Release.

Details: [runtime](../engine/runtime/README.md), [sim](../engine/sim.md),
[frame and Vulkan](../engine/render/frame-and-vulkan.md).

## Coupling still to remove

The engine still assumes one viewer. E2 removes it.

| Where | Assumption | Fixed in |
| --- | --- | --- |
| `VisibilitySystem.Update` | takes one player | E2 |
| `SceneView.Hole`, `SeeThroughHole` | one see-through hole with one body box | E2 |
| sprite shaders and `constants.glsl` | push constants hold one hole and one sight window; player body sizes | E2 |
| `VisionField`, `ViewCut`, `Cutaway`, `StructureMap`, `SeenMemory` | one viewer or point of interest, one memory, no factions | E2 |
| `VisibilityTuning` | carries camera settings next to visibility ones | E2 |
| `WorldStats`, `DebugOverlay` | visibility fields and the sample's key help inside the host | E8 |

## Where the layout goes next

- **Views** (E2): a render view takes any number of viewers, factions and points of interest.
- **Systems** (E5): behaviours are bound by name today; systems that run in a declared order inside the deterministic
  tick arrive with the turn scheduler.
- More samples (`Sample.Tactics`, `Sample.RTS`, `Sample.Colony`), each an `IGame`.
- `vendor/brutal/` for selective BRUTAL forks, only when needed ([ADR 0007](../adr/0007-brutal-distribution-and-selective-forks.md)).
