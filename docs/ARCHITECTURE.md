# Architecture

Status 2026-12-11: the code is still laid out as the prototype left it (assemblies `Game.*`, one sample wired into the
client). This document describes that state accurately, marks every part as engine, module or sample, lists the places
where the engine still assumes one player, and sets the target layout that milestone E0 moves to.

## Assemblies today

| Assembly | Role | References |
| --- | --- | --- |
| `Isopixel.Core` | Iso projection, cameras, frame pacing, PNG and glb readers, atlas packing, hashing, rolling statistics | BRUTAL Core/Numerics |
| `Isopixel.World` | Chunks and the world map, tile registry, lighting, structure (buildings, rooms), visibility rules, terrain generator | Core |
| `Isopixel.Sim` | Entity store, fixed-tick simulation, animation sets, items and inventory, waypoint walker | Core, World |
| `Isopixel.Persistence` | Empty placeholder | Core, World, Sim |
| `Isopixel.Render` | Vulkan context, swapchain, frame loop, sprite and model renderers, chunk mesh cache, visibility driver | Core, World, Sim, BRUTAL Vulkan/ImGui |
| `Sample.Character` | The executable: GLFW window, input, ImGui tools, streaming, the sample's composition root | all |
| `Isopixel.Tests` | 245 headless tests (no GPU) | all but the sample |

Rules enforced by `tests/Isopixel.Tests/ArchitectureTests.cs`:

- references only point down the table;
- headless assemblies (Core, World, Sim, Persistence) reference no Vulkan, GLFW or ImGui;
- Core, World and Sim are deterministic: `eng/BannedSymbols.Deterministic.txt` bans wall-clock time, `Stopwatch`,
  `System.Random`, `Guid`, `Parallel` and LINQ at compile time.

## Frame and tick

One thread runs the frame loop in `src/Isopixel.Runtime/GameHost.cs`, which calls the game (`IGame`, here
`samples/Sample.Character/Sample.Character/CharacterGame.cs`) for update, scene and tools:

1. Poll input. `FramePacer` snaps the measured frame period to whole refresh intervals so jitter does not reach the sim.
2. `SimulationDriver` accumulates time and runs `EntitySimulation` at a fixed 60 Hz (`EntitySimulation.TICK_RATE`) on
   intent (move, aim, run). Rendering interpolates between the last two ticks with `Alpha`.
3. The camera (`IsoCamera`, `CameraRig` when following) updates and snaps its origin to whole device pixels.
4. `WorldStreamer` loads and unloads chunks around the view: pooled chunks and meshes, nearest first, at most
   `GENERATE_BUDGET_MS` (1 ms) of generation per frame.
5. `VisibilitySystem` updates structure, vision, cutaway, view cut, sight buffer and entity fades.
6. `ChunkMeshCache.Collect` copies cached per-chunk sprite instances (64-byte `SpriteInstance`, light baked per cell)
   into the frame's storage buffer; entity, model and item builders append theirs.
7. `FrameRenderer` records the scene pass (dynamic rendering, reverse-Z D32 depth, one instanced draw for sprites, one
   for skinned models) and the ImGui overlay pass (a classic render pass, [ADR 0001](adr/0001-imgui-overlay-render-pass.md)),
   with two frames in flight.

Steady state allocates 0 bytes per frame and per tick (measured by smoke runs and allocation tests).

## Content formats today

| File | Parsed by | Shape | Notes |
| --- | --- | --- | --- |
| `assets/defs/tiles.json` | `TileRegistry` | `{tiles:[{id?, name, sprite, kind?: floor / wall / stairs, solid?, water?, transparent?, ...}]}` | Stable ids (missing id = previous + 1, 0 = empty). Closed `TileKind`. |
| `assets/defs/items.json` | `ItemRegistry` | `{items:[{id?, name, sprite?, stack?}]}` | Same id rules. Items module. |
| `assets/defs/animations.json` | `AnimationSet` | `{clips:[{name, fps, frames, modelClip?, refSpeed?}]}` | Clips by name; the sim hard-codes three names. |
| `assets/test/*.png` | `TextureArray`, `SpriteAtlas` | sRGB PNGs packed into array layers | Every PNG in the folder becomes a sprite; no manifest. |
| `assets/models/*.glb` | `GlbReader` | one skinned mesh, vertex colours, clips | One model for all entities. |

None of the JSON files carries a schema version yet (E1).

## Engine, module or sample

Classification of today's code. **Engine**: any isometric game needs it. **Module**: reusable, but tied to a genre or
play style, so a game opts in. **Sample**: the demo town and its glue.

| Area | Engine | Module | Sample |
| --- | --- | --- | --- |
| Core | `IsoProjection`, `IsoCamera`, `FramePacer`, `PngReader`/`PngWriter`, `ImageScaling`, `ShelfPacker`, `GlbReader`, `ModelData`, `AnimationPalette`, `Hashing`, `RollingSamples`, `EntityId` | `CameraRig` (CharacterCamera) | |
| World | `Chunk`, `ChunkCoord`, `WorldMap` (+ `ITerrainGenerator`), `TileDef`, `TileRegistry`, `LightField`, `LightSource` | `StructureMap`, `Cutaway`, `ViewCut` (BuildingInteriors); `VisionField`, `VisibilityTuning` (CharacterVisibility); `SeenMemory` (FogOfWar) | `DemoTown`, `TerrainGenerator`, `ViewScenarios` |
| Sim | `EntityStore` (minus its closed `EntityKind`), the tick and movement core of `EntitySimulation`, `Facing8`, `AnimationSet`, `WaypointWalker` | `Inventory`, `ItemRegistry` (Items) | `ItemScatter`, the wanderer AI inside `EntitySimulation` |
| Render | `VulkanContext`, `Swapchain`, `SurfaceSelection`, `FrameRenderer`, `DepthTarget`, `GpuBuffer`, `TextureArray`, `SpriteAtlas`, `SpriteMasks`, `SpriteInstance`, `SpriteRenderer`, `ModelRenderer`, `ModelInstance`, `ModelInstanceBuilder`, `EntitySpriteBuilder`, `EntityPose`, `EntityLight`, `ChunkMeshCache`, `ShaderLoader`, shaders | `VisibilitySystem`, `EntityFade`, `PlayerOccluder`, `OcclusionAudit` (CharacterVisibility); `SightWindow` (FogOfWar); `ItemSpriteBuilder` (Items) | |
| Runtime | `GameHost`, `IGame`, `HostOptions`, `GameContext`, `GameFrame`, `SceneOutput`, `HostSetup`, `WorldStreamer`, `CameraController`, `ImGuiPlatform`, `DebugOverlay`, `FrameStats`, `WorldStats`, `WorldEditor` (tools) | `VisibilityPanel` (CharacterVisibility tools) | `CharacterGame`, `Program`, `SampleOptions`, `SimulationDriver` (player part), `PlayerInput`, `InventoryControls`, `DayClock`, `TestScene`, `MotionTrace` |

## Coupling to fix

Places where engine code still assumes the sample or a single player. E0 moves the sample out. E1 removes closed kinds
and hard-coded names, and E2 removes the single viewer.

| Where | Assumption | Fixed in |
| --- | --- | --- |
| `src/Isopixel.Sim/EntityStore.cs` (`EntityKind`) | closed `{Player, Wanderer, Item}` enum, fixed per-entity columns | E1 |
| `src/Isopixel.Sim/EntitySimulation.cs` | speeds chosen by kind, clip names `person_idle/walk/jog`, item rules inside `Tick` (wander AI moved to the sample's `WandererBehaviour` in E0) | E1 (definitions) |
| `src/Isopixel.Modules.CharacterVisibility.Render/VisibilitySystem.cs` | `Update(..., EntityId player, ...)`: one viewer | E2 |
| `src/Isopixel.Render/SpriteRenderer.cs` | `SceneView.Occluder` is a `PlayerOccluder` | E2 |
| `src/Isopixel.Render/Shaders/sprite.glsl`, `sprite.vert`, `sprite.frag`, `constants.glsl` | push constants hold one see-through hole and one sight window; player body sizes | E2 |
| `src/Isopixel.Modules.CharacterVisibility/VisionField.cs`; `ViewCut.cs`, `Cutaway.cs`, `StructureMap.cs` in `src/Isopixel.Modules.BuildingInteriors/`; `src/Isopixel.Modules.FogOfWar/SeenMemory.cs` | one viewer or point of interest, one memory, no factions | E2 |
| `EntitySpriteBuilder`, `ModelInstanceBuilder`, `EntityPose`, `ItemSpriteBuilder` | check `EntityKind.Item` | E1 |
| `src/Isopixel.Render/ChunkMeshCache.cs` | a door is inferred from tile flags | E1 (tile tags) |
| `src/Isopixel.World/TerrainGenerator.cs` | demo tile names | E0 (moves to the sample) |
| `samples/Sample.Character/Sample.Character/CharacterGame.cs` | the sample's composition root: one model, atlas = every PNG in `assets/test`, one player | sample (by design) |
| `PlayerInput`, `CameraController`, `InventoryControls`, `WorldEditor`, `DayClock` | GLFW keys hard-coded | E1 (input actions) |

## Target layout

```
src/
  Isopixel.Core          math, projection, cameras, ids, imaging, timing (deterministic)
  Isopixel.World         chunks, tiles, edge walls, levels, lighting, generators interface (deterministic)
  Isopixel.Sim           entities and components, tick, movement, navigation, commands, schedulers (deterministic)
  Isopixel.Persistence   saves, versioning, migrations
  Isopixel.Render        Vulkan renderer, views with N viewers and points of interest
  Isopixel.Runtime       window, input actions, frame loop, app host, ImGui tools host
  Isopixel.Modules.*     optional: CharacterVisibility, BuildingInteriors, FogOfWar, Items, CharacterCamera, ...
samples/
  Sample.Character       today's town: one walking character, cutaway, line of sight, items
  Sample.Tactics, Sample.RTS, Sample.Colony   (later, one per genre)
tests/
  Isopixel.Tests         headless engine and module tests
vendor/brutal/           selective BRUTAL forks, only when needed (ADR 0007)
```

Game-facing API (shape, to be designed in E0 and E1):

- **App host**: a game supplies a class that registers its content roots, simulation systems, render views, input actions
  and tools; `Isopixel.Runtime` owns the window, frame loop, streaming, pacing and the renderer.
- **Entities**: data definitions plus components replace `EntityKind`; systems run in a declared order inside the
  deterministic tick.
- **Views**: a render view takes any number of viewers, factions and points of interest (holes, cutaway centres),
  instead of one player.
- **Modules** depend on the engine, never the reverse; games pick the modules they need.

Architecture tests grow with the split: engine assemblies may not reference modules or samples, modules may not reference
samples, and the deterministic bans cover every simulation-side engine and module assembly.

## Related decisions

- [ADR 0001](adr/0001-imgui-overlay-render-pass.md) to [ADR 0005](adr/0005-imgui-platform-glue.md): renderer and
  platform decisions from the prototype, still in force.
- [ADR 0006](adr/0006-engine-not-game.md): the product is an engine.
- [ADR 0007](adr/0007-brutal-distribution-and-selective-forks.md): BRUTAL from NuGet, selective forks.
