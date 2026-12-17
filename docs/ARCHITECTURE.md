# Architecture

Status 2026-12-12, after milestone E0: the engine, its optional modules and the character sample are separate assemblies,
and a game is one `IGame` class run by `Isopixel.Runtime`. Decisions: [ADR 0008](adr/0008-engine-modules-samples-layout.md)
(layout, module graph, contracts, tests) and [ADR 0009](adr/0009-app-host-and-splash.md) (app host, splash).

## Assemblies

| Assembly | Kind | Role | References |
| --- | --- | --- | --- |
| `Isopixel.Core` | engine | Iso projection, cameras, frame pacing, PNG and glb readers, atlas packing, hashing, rolling statistics | BRUTAL Core/Numerics |
| `Isopixel.World` | engine | Chunks and the world map, tile registry, lighting, `IVisibilityQuery`, `WallCut` | Core |
| `Isopixel.Sim` | engine | Entity store with registered columns, entity definitions, fixed-tick simulation, `IEntityBehaviour`, animation sets, waypoint walker | Core, World |
| `Isopixel.Persistence` | engine | Empty placeholder (E6) | Core, World, Sim |
| `Isopixel.Render` | engine | Vulkan context, swapchain, sprite and model renderers, chunk mesh cache, cut, hole and sight contracts | Core, World, Sim, BRUTAL Vulkan/ImGui/GLFW |
| `Isopixel.Runtime` | engine | App host: window, splash, frame loop, streaming, overlay, statistics, captures, smoke report, the probe (`--probe`, ADR 0012) | Core, World, Sim, Render |
| `Isopixel.Modules.CharacterCamera` | module | `CameraRig` (follow camera) | Core |
| `Isopixel.Modules.FogOfWar` | module | `SeenMemory` | World |
| `Isopixel.Modules.BuildingInteriors` | module | `StructureMap`, `Cutaway`, `ViewCut` | World |
| `Isopixel.Modules.CharacterVisibility` | module | `VisionField`, `VisibilityTuning` | World, FogOfWar, BuildingInteriors |
| `Isopixel.Modules.Items` | module | `Inventory`, `ItemRegistry`, `ItemActions` | Core, Sim |
| `Isopixel.Modules.BuildingInteriors.Render` | module | `ViewCutLevels`, `CutawayWalls` (cut adapters for `ChunkMeshCache`) | World, Render, BuildingInteriors |
| `Isopixel.Modules.FogOfWar.Render` | module | `SightWindow` (the sight mask) | Render, FogOfWar, BuildingInteriors, CharacterVisibility |
| `Isopixel.Modules.CharacterVisibility.Render` | module | `VisibilitySystem`, `EntityFade`, `PlayerOccluder`, `OcclusionAudit`, `Tools/VisibilityPanel` | Core, World, Sim, Render, CharacterVisibility, BuildingInteriors, FogOfWar, FogOfWar.Render |
| `Isopixel.Modules.Items.Render` | module | `ItemSpriteBuilder` | Core, Sim, Render |
| `Sample.Character.Sim` | sample | Deterministic sample rules and content: `TerrainGenerator`, `DemoTown`, `ViewScenarios`, `ItemScatter`, `WandererBehaviour` | Core, World, Sim, Items |
| `Sample.Character` | sample | The executable: `CharacterGame : IGame`, `SampleOptions`, input, day clock, scripted walks | engine, modules, Sample.Character.Sim |
| `Isopixel.Tests` | tests | Headless engine and module tests (155, no GPU) | engine, modules |
| `Sample.Character.Tests` | tests | Headless tests that need sample content | engine, modules, Sample.Character.Sim |
| `Isopixel.Probe` | tool | Probe client: command line and MCP server over stdio (`tools/`, `eng/probe.sh`) | none (wire protocol only) |

The "References" column is each project's real list (the minimum it compiles with); the upper bound per project is the
table in `tests/Isopixel.Tests/ArchitectureTests.cs`. Modules set `DisableTransitiveProjectReferences`, so a module only
sees what it names. A `.Render` module shares its module's namespace (`Isopixel.Modules.<Name>`).

### Module graph

The allowed edges (upper bound). Two are unused today: `CharacterVisibility.Render` needs no `BuildingInteriors.Render`,
and `Items.Render` needs no `Items` (it reads the item columns of `EntityStore`).

    CharacterCamera            -> (engine)
    FogOfWar                   -> (engine)
    BuildingInteriors          -> (engine)                  uses IVisibilityQuery, not VisionField
    CharacterVisibility        -> FogOfWar, BuildingInteriors
    Items                      -> (engine)
    BuildingInteriors.Render   -> BuildingInteriors
    FogOfWar.Render            -> FogOfWar, BuildingInteriors, CharacterVisibility
    CharacterVisibility.Render -> CharacterVisibility, BuildingInteriors, BuildingInteriors.Render, FogOfWar, FogOfWar.Render
    Items.Render               -> Items

### Rules (enforced by `tests/Isopixel.Tests/ArchitectureTests.cs`)

1. Every project under `src/`, `samples/` and `tests/` is classified (engine, module, sample, tests) and has a reference rule.
2. Engine projects reference only engine projects.
3. No engine project references a module or a sample; no module references a sample.
4. Module references follow the graph above, and the graph is acyclic.
5. Headless projects (Core, World, Sim, Persistence, headless modules, `Sample.Character.Sim`) reference no Vulkan, GLFW
   or ImGui package and are deterministic: `eng/BannedSymbols.Deterministic.txt` bans wall-clock time, `Stopwatch`,
   `System.Random`, `Guid`, `Parallel` and LINQ at compile time (Persistence keeps its exemption until E6).
6. `Isopixel.Tests` references no sample.
7. Among engine projects only Render and Runtime use presentation packages.
8. The BRUTAL logo ships with the runtime, and `HostOptions.NoSplash` is the only public member that skips the splash.

## Engine contracts

Where the engine used module types it owns a neutral contract and the module implements it, with the same maths:

| Contract | Assembly | Implemented or used by |
| --- | --- | --- |
| `IVisibilityQuery` (`Enabled`, `Level`, `CanSee`) | World | `VisionField`; read by `Cutaway` and `ViewCut` |
| `WallCut.FULL`, `WallCutState` (height + screen cut window) | World | `Cutaway.FULL`, `Cutaway.CutAt`, `IWallCut.CutAt` (`WallCutState.Uncut` when uncut) |
| `WallOpening`, `TileDef.Opening` (a wall's window or doorway, from the tile file) | World | `ChunkMeshCache` packs it into `SpriteInstance.Opening` for the cut's opening outlines |
| `IEntityBehaviour` (`BeforeMove`, `AfterMove`), `EntitySimulation.BindBehaviour` (by name from entity definitions) | Sim | the sample's `WandererBehaviour` |
| `SeeThroughHole`, `SceneView.Hole` | Render | `PlayerOccluder.At` |
| `SightMask`, `SpriteRenderer.SetSight`/`ClearSight` | Render | `SightWindow.Mask` |
| `ReadOnlySpan<float> opacities` in the entity, model and item builders | Render | `EntityFade.Values` |
| `ILevelCut`, `IWallCut`, `NoLevelCut`, `NoWallCut`, `ChunkMeshCache.Collect<TLevel, TWall>` | Render | `ViewCutLevels`, `CutawayWalls` (struct adapters, specialised by the JIT) |
| `IGame`, `GameHost`, `HostOptions`, `GameContext`, `GameFrame`, `SceneOutput`, `HostSetup` | Runtime | `CharacterGame` |
| `InputMap` (`Button`, `Axis1`, `Axis`), `InputBindings`, `ContentLoader` | Runtime | `PlayerInput`, `InventoryControls`, `DayClock`, `CameraController`, `WorldEditor` |
| `EntityStore.AddColumn<T>`, `EntityDefRegistry` | Sim | `ItemColumns` (Items), `WandererBehaviour` |
| `ContentException`, `JsonContent`, `SpriteManifest` | Core | every registry |

The hole is still one character's body box in the shader (`constants.glsl`), and the shader holds one hole and one sight
window: E2 turns them into data.

The wall cutaway has a screen shape (Project Zomboid B42 style): `Cutaway` gives every cut room and collapsed building a
window of screen x between its leftmost and rightmost corners, merges overlapping windows, and narrows each edge's window to
the run of cut edges along its wall line (a run ends at a standing wall, and at a corner where the line ends and no other cut
wall goes on, so merged windows still round off at a room's far corner). `ChunkMeshCache` packs the window into
`SpriteInstance.CutSpan` (16-bit offsets from the wall's anchor) and the corner radius into `SpriteInstance.Cut` bits
11..17; `sprite.frag` discards by the signed distance `cutDistance` (`SpriteInstance.CutDistance` on the CPU), so the cut
line rises from the stub through a rounded corner into a vertical edge at a room's left and right corners. The removed part
keeps a band as deep as the wall slab above the cut line (`cutCap`, `SpriteInstance.CutCap`): the slab's lit top, and its end
face along the vertical edge on the side the camera sees, so a cut wall reads as a solid slab. Where the cut removes a wall
with an opening (`TileDef.Opening`, packed into `SpriteInstance.Opening`: left and right along the edge in 1/255, bottom and
top in art pixels), `sprite.frag` draws a 1 px pale outline just outside the opening (`openingOutline`,
`SpriteInstance.OpeningOutline`), so windows and doors still show in a wall cut to its stub; the outline is left out over the
player's body box (`SeeThroughHole.InBody`) so it never strikes through the player. A cut door inside a window is cut to the
floor with no cap and keeps only its outline (one without an opening is dropped, as before). `SpriteInstance.CutPixelAt` gives
the CPU audit the same three outcomes (kept, removed, outline). A collapsed
building's window reaches one corner radius past its ends: every wall of it is down, so no rise stands there.

## Frame and tick

One thread runs the frame loop in `src/Isopixel.Runtime/GameHost.cs`, which calls the game (`IGame`, here
`samples/Sample.Character/Sample.Character/CharacterGame.cs`):

1. Host: poll input, `BeginFrame`, the BRUTAL splash for the first 2.5 s. `FramePacer` snaps the measured frame period to
   whole refresh intervals so jitter does not reach the sim (a fixed 1/120 s with `HostOptions.FixedStep`).
2. `IGame.Update`: in the sample, the day clock, camera input, scripted walks, then `SimulationDriver`, which runs
   `EntitySimulation` at a fixed 60 Hz (`EntitySimulation.TICK_RATE`) on intent (move, aim, run); rendering interpolates
   between the last two ticks with `Alpha`. The camera (`IsoCamera`, `CameraRig` when following) snaps its origin to
   whole device pixels. Editor and scripted edits come last.
3. Host: `WorldStreamer` loads and unloads chunks of the world the game registered (`GameContext.UseWorld`): pooled
   chunks and meshes, nearest first, at most `GENERATE_BUDGET_MS` (1 ms) of generation per frame, unbounded in automation
   runs. Then it starts the frame's sprite batch.
4. `IGame.BuildScene`: in the sample, `VisibilitySystem` updates structure, vision, cutaway, view cut, sight mask and
   entity fades; `ChunkMeshCache.Collect` copies cached per-chunk sprite instances (64-byte `SpriteInstance`, light baked
   per cell) into the frame's storage buffer; entity, model and item builders append theirs.
5. Host: ImGui (debug overlay, then `IGame.DrawTools`), then `FrameRenderer` records the scene pass (dynamic rendering,
   reverse-Z D32 depth, one instanced draw for sprites, one for skinned models) and the ImGui overlay pass (a classic
   render pass, [ADR 0001](adr/0001-imgui-overlay-render-pass.md)), with two frames in flight. Statistics, captures and
   the smoke driver close the frame.

Steady state allocates 0 bytes per frame and per tick in Release (measured by smoke runs and allocation tests).

## Content files (sample)

Every definition file has `"schema": 1`; unknown properties and other versions are `ContentException`s naming the file,
the entry and the property ([ADR 0010](adr/0010-content-definitions.md)).

| File | Parsed by | Shape | Notes |
| --- | --- | --- | --- |
| `samples/Sample.Character/assets/defs/tiles.json` | `TileRegistry` (World) | `{schema, tiles:[{id?, name, sprite?, shape?: floor / wall / stairs, solid?, walk?, cost?, tags?, transparent?, post?, opening?: {left, right, bottom, top}, ...}]}` | Stable ids (missing id = previous + 1, 0 = empty). Tags interned into a 64-bit mask; `door`, `window` validated. |
| `samples/Sample.Character/assets/defs/entities.json` | `EntityDefRegistry` (Sim) | `{schema, entities:[{id?, name, body, mobile?, speed, runSpeed?, jogFrom?, clips:{idle, walk, jog?}, behaviour?}]}` | Same id rules. Clip names resolved when the simulation is built; behaviours bound by name. |
| `samples/Sample.Character/assets/defs/items.json` | `ItemRegistry` (Items) | `{schema, items:[{id?, name, sprite?, stack?}]}` | Same id rules. |
| `samples/Sample.Character/assets/defs/animations.json` | `AnimationSet` (Sim) | `{schema, clips:[{name, fps, frames, modelClip?, refSpeed?}]}` | Clips by name. |
| `samples/Sample.Character/assets/sprites.json` | `SpriteManifest` (Core), `ContentLoader` (Runtime) | `{schema, sprites:[{name, file, mask?}], models:[{name, file}]}` | Atlas order is manifest order. |
| `samples/Sample.Character/assets/input.json` | `InputBindings` (Runtime) | `{schema, actions:{name: [inputs] / {axis:{up, down, left, right}} / {axis1:{prev, next}}}}` | GLFW key member names, `MouseLeft/Right/Middle` ([ADR 0011](adr/0011-input-actions.md)). |
| `samples/Sample.Character/assets/test/*.png` | `PngReader`, `SpriteAtlas` | sRGB PNGs packed into array layers | Loaded only through the manifest. |
| `samples/Sample.Character/assets/models/*.glb` | `GlbReader` | one skinned mesh, vertex colours, clips | One model for all entities; textures ignored (E7). |

Paths are relative to the sample; the build copies them to `<bin>/assets/` and games read them through
`GameContext.ContentPath` and `ContentLoader`. No source under `src/` or `samples/` scans folders for content.

## Coupling to fix

Places where engine or module code still assumes one player. E1 removed the closed kinds and hard-coded names (rows
below); E2 removes the single viewer.

| Where | Assumption | Fixed in |
| --- | --- | --- |
| `src/Isopixel.Modules.CharacterVisibility.Render/VisibilitySystem.cs` | `Update(..., EntityId player, ...)`: one viewer | E2 |
| `src/Isopixel.Render/SpriteRenderer.cs`, `SeeThroughHole.cs` | `SceneView.Hole` is one hole with one body box | E2 |
| `src/Isopixel.Render/Shaders/sprite.glsl`, `sprite.vert`, `sprite.frag`, `constants.glsl` | push constants hold one see-through hole and one sight window; player body sizes | E2 |
| `src/Isopixel.Modules.CharacterVisibility/VisionField.cs`; `ViewCut.cs`, `Cutaway.cs`, `StructureMap.cs` in `src/Isopixel.Modules.BuildingInteriors/`; `src/Isopixel.Modules.FogOfWar/SeenMemory.cs` | one viewer or point of interest, one memory, no factions | E2 |
| `src/Isopixel.Modules.CharacterVisibility/VisibilityTuning.cs` | carries camera settings next to visibility ones | E2 (camera modes) |
| `src/Isopixel.Runtime/WorldStats.cs`, `DebugOverlay.cs` | visibility fields and the sample's key help in the host's overlay | E8 (tools registration) |

Done in E1: `EntityKind` became entity definitions (`EntityStore.Def`) with per-definition speeds and clips; item and
wanderer columns became registered columns (`ItemColumns`, `WandererBehaviour`); the render builders skip definitions with
no body instead of items; the mesher reads the `door` tag; every key goes through runtime input actions and the window
is internal to the runtime.

Done in E0: the demo tile names and the terrain generator left the engine (`Sample.Character.Sim`), the wander AI left
`EntitySimulation` (`IEntityBehaviour`), the renderer no longer names `PlayerOccluder`, `SightWindow`, `EntityFade`,
`ViewCut` or `Cutaway` (contracts above), and the 571-line `ClientApp` became the runtime host plus `CharacterGame`.

## Next layout steps

- **Systems** (E5): behaviours bound by name today; systems that run in a declared order inside the deterministic tick
  arrive with the turn scheduler.
- **Views** (E2): a render view takes any number of viewers, factions and points of interest (holes, cutaway centres).
- More samples (`Sample.Tactics`, `Sample.RTS`, `Sample.Colony`) under `samples/`, each an `IGame`.
- `vendor/brutal/` for selective BRUTAL forks, only when needed (ADR 0007).

## Related decisions

- [ADR 0001](adr/0001-imgui-overlay-render-pass.md) to [ADR 0005](adr/0005-imgui-platform-glue.md): renderer and
  platform decisions from the prototype, still in force.
- [ADR 0006](adr/0006-engine-not-game.md): the product is an engine.
- [ADR 0007](adr/0007-brutal-distribution-and-selective-forks.md): BRUTAL from NuGet, selective forks.
- [ADR 0008](adr/0008-engine-modules-samples-layout.md): engine, modules and samples as separate assemblies.
- [ADR 0009](adr/0009-app-host-and-splash.md): the app host and the splash.
- [ADR 0010](adr/0010-content-definitions.md): entity definitions, registered columns, tile shapes and tags, sprite manifest, schema versions.
- [ADR 0011](adr/0011-input-actions.md): input actions owned by the runtime.
- [ADR 0012](adr/0012-engine-probe.md): the engine probe, a loopback debug port (`--probe`) with commands on the main thread; the client (CLI and MCP server) lives in `tools/`.
