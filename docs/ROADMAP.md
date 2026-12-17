# Roadmap

Engine milestones after the prototype phase (M0 to M7.7, see [history](history/prototype/README.md)). They replace the
prototype's game roadmap (M8 NPCs, M9 persistence, M10 multiplayer). The order follows the genre table in
[VISION.md](VISION.md): foundations every genre needs come first.

## Process

- One milestone at a time. Each ends with a report in `docs/milestones/E<n>.md`: what works, what was measured, what was
  deferred, the risks, and the questions for the next milestone. Work stops there until the owner says go.
- Large milestones start from a self-contained plan in `docs/plans/`.
- **Gate rule**: an engine feature is done only when a sample uses it and headless tests cover its rules. Genre logic goes
  to a module or a sample, never to the core ([ADR 0006](adr/0006-engine-not-game.md)).
- Regression gates that every milestone keeps: `./build.sh` green, 0 B steady allocations in the smoke runs, validation
  layers clean, `Sample.Character` behaving the same unless the milestone changes it on purpose.

## Milestones

### E0: engine and sample split

Done 2026-12-12: [report](milestones/E0.md), [ADR 0008](adr/0008-engine-modules-samples-layout.md),
[ADR 0009](adr/0009-app-host-and-splash.md). Every gate stayed byte-identical.

- Rename `Game.*` to `Isopixel.*` (assemblies, namespaces, tests, CI, scripts, README).
- Move the demo to `samples/Sample.Character`: `DemoTown`, `TerrainGenerator`, `ViewScenarios`, `ItemScatter`, the
  wanderer AI, `ClientApp` glue, `PlayerInput`, `InventoryControls`, `DayClock`, `TestScene`, `MotionTrace`.
- Add `Isopixel.Runtime` with a first app host API: the sample registers content, systems, input and tools instead of
  wiring everything by hand.
- Move the character-centric code to modules: CharacterVisibility, BuildingInteriors, FogOfWar, Items, CharacterCamera.
- Extend the architecture tests: engine cannot reference modules or samples.
- Gate: `--tour` motion metrics and the occlusion audit of every viewpoint are unchanged, all tests green, 0 B steady.

### E1: data-driven content

Done 2026-12-17: [report](milestones/E1.md), [ADR 0010](adr/0010-content-definitions.md),
[ADR 0011](adr/0011-input-actions.md). Every gate stayed byte-identical against [vis-baseline](milestones/vis-baseline/README.md).

- Entity definitions and components replace the closed `EntityKind`; per-definition speeds, models and animation sets.
- Tile tags and properties replace the closed `TileKind` (door, window, stairs, water become tags), plus a movement cost.
- A sprite manifest replaces "every PNG in a folder". Textured models moved to E7 (a render feature: `GlbReader` ignores
  textures and materials, `ModelRenderer` needs a texture binding and a new shader path).
- Schema versions in every definition file, with load-time validation errors that name the file and entry.
- Input actions: games bind named actions; no GLFW key codes outside `Isopixel.Runtime`.

### E2: views without a player

- Visibility, occluders and sight take N viewers and factions; fog of war per faction.
- Render views carry any number of see-through holes and points of interest (storage buffer instead of push constants).
- Camera modes: follow (today), free strategy camera with edge scroll, bounds and smooth zoom; a rotation decision (four
  90 degree views or none) recorded in an ADR.

### E3: navigation

- Grid A* over edge walls, doors, windows, stairs and levels, using tile costs from E1.
- Hierarchical search for long paths and path caching; incremental updates when the world is edited.
- Flow fields for groups, local avoidance between units.
- Deterministic and allocation-free in steady state.

### E4: interaction

- Picking: screen to cell, wall edge and entity, aware of levels and the cutaway.
- Box and click selection, selection groups.
- Orders: a per-entity order queue (move, attack, use, build) defined by games.
- A deterministic command stream: every input that changes the simulation is a recorded command (replays, lockstep, undo
  in tools).

### E5: time models

- The real-time fixed tick stays the base.
- A turn and action scheduler on top: initiative, action points, end of turn, for turn-based games.
- Pause, slow motion and speed control for real-time games.

### E6: persistence

- Save and load the world (edited chunks), entities and module state through `Isopixel.Persistence`.
- Versioned format with migrations; content referenced by the stable ids from E1.
- Tests: round-trip, migration from older versions, determinism after load.

### E7: game UI and audio

- An in-game UI layer separate from the ImGui debug layer (choice of approach in an ADR).
- User input bindings over the game's `input.json`, a rebinding UI, gamepads.
- Textured models (moved from E1): glTF textures and materials in `GlbReader`, a texture binding in `ModelRenderer`.
- Audio through a BRUTAL package (`Brutal.OpenAl`, `Brutal.Sdl.Mixer` or `Brutal.Fmod` exist upstream), chosen in an
  ADR: positional sounds on the iso grid, music, mixing.

### E8: tools and content pipeline

- An ImGui map editor beyond the tile brush: walls, rooms, buildings, entities, lights, save to files.
- Hot reload of definitions and sprites while the game runs.
- Asset packing for shipped games.

### E9: scale

- Thousands of active units: sim and chunk meshing on the BRUTAL `JobScheduler` while keeping determinism.
- Large maps: streaming of saved chunks, memory budgets.
- Measured with a stress sample.

### E10: networking (optional)

- Lockstep multiplayer over the E4 command stream (BRUTAL has `Brutal.RakNet` bindings).

## Genre samples

Each sample proves that the engine carries one genre without genre code in the core.

| Sample | Proves | After |
| --- | --- | --- |
| `Sample.Character` | character action: follow camera, cutaway, line of sight, items | E0 |
| `Sample.RTS` | free camera, selection, many units, crowd paths, fog per faction | E2 to E4 |
| `Sample.Tactics` | grid paths, turns, action points, line of sight per unit | E3 to E5 |
| `Sample.Colony` | building, many agents, saves, large maps | E6 and E9 |

## E0 questions, answered

The owner delegated them on 2026-12-11 ("the way an engine architect at a large studio would"):

- Namespace root: `Isopixel`.
- Modules are separate assemblies (`Isopixel.Modules.X`, plus `Isopixel.Modules.X.Render` for GPU or ImGui code), in an
  acyclic graph pinned by the architecture tests ([ADR 0008](adr/0008-engine-modules-samples-layout.md)).
- Samples live in this repository under `samples/`, so the engine API and the sample change in one commit and the gates run
  on the sample.
- The BRUTAL logo splash belongs to `Isopixel.Runtime` and shows in every game; only `HostOptions.NoSplash` (development,
  automation) skips it ([ADR 0009](adr/0009-app-host-and-splash.md)).

Questions for E1 are in the [E0 report](milestones/E0.md); the owner accepted the strict defaults on 2026-12-17 (ADR 0010,
ADR 0011). Questions for E2 are in the [E1 report](milestones/E1.md).
