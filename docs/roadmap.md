# Roadmap

Engine milestones, what is done, what comes next and the questions still open. The order follows the genre table in
[vision](overview/vision.md): foundations every genre needs come first.

## Process

- One milestone at a time. Work stops at its end until the owner says go.
- Large milestones start from a self-contained plan file.
- A milestone closes with a report: what works, what was measured, what was deferred, the risks and the questions for
  the next one. Plans and reports are working documents: when the milestone closes, their lasting knowledge moves into the
  module articles and this file, and the documents are removed (git history keeps them).
- **Gate rule:** an engine feature is done only when a sample uses it and headless tests cover its rules. Genre logic goes
  to a module or a sample, never to the core ([ADR 0006](adr/0006-engine-not-game.md)).
- **Regression gates** every milestone keeps: `./build.sh` green, 0 B steady allocations in the smoke runs, validation
  layers clean, `Sample.Character` behaving the same unless the milestone changes it on purpose
  ([build, test and gates](tooling/build-test-gates.md)).

## Done

### Prototype phase (M0 to M7.7), 2026-12-10 and 11

The first subsystems, built against one test scene while the project was still framed as a survival game. The framing
is obsolete ([ADR 0006](adr/0006-engine-not-game.md)); the findings are carried in the module articles.

| Milestone | What it produced |
| --- | --- |
| M0 | Vulkan through MoltenVK with BRUTAL, swapchain, ImGui overlay, validation clean |
| M1 | Instanced sprite renderer (100k sprites at 120 FPS), texture-array atlas, own ImGui platform glue, logo splash |
| M2 | 32x32x8 chunks, JSON tile definitions, per-chunk mesh cache, streaming, live editing |
| M3, M3.5 | Deterministic fixed tick, generational entity store, collision, animation, follow camera, skinned glb meshes |
| M4 | Edge walls, doors, upper floors, stairs, level changes |
| M5 | First room visibility and wall fading |
| M6 | Sun curve, flood-filled point lights with wall occlusion, per-cell light |
| M7 | Stable content ids, items as entities, inventory, water and sand |
| M7.5 to M7.7 | Structure map, cutaway, per-building levels, line of sight, seen memory, 60 Hz sim, camera feel, audits |

### E0: engine and sample split, 2026-12-12

`Game.*` became `Isopixel.*`; the demo moved to `samples/`; `Isopixel.Runtime` and the app host appeared; character
code moved to modules; architecture tests were extended. Every gate stayed byte-identical.
Decisions: [ADR 0008](adr/0008-engine-modules-samples-layout.md), [ADR 0009](adr/0009-app-host-and-splash.md).

### E1: data-driven content, 2026-12-17

Entity definitions and registered columns replaced the closed entity enum; tile shapes, tags and movement cost replaced
the closed tile enum; a sprite manifest replaced folder scans; every definition file got a schema version with precise
load errors; games bind named input actions. Every gate stayed byte-identical; tests grew from 272 to 329.
Decisions: [ADR 0010](adr/0010-content-definitions.md), [ADR 0011](adr/0011-input-actions.md).

### Outside milestones, 2026-12-17 to 20

| Work | Article |
| --- | --- |
| Builder mode, map files, undo, palette icons, play test of a map | [sample](samples/sample-character.md), [editor and menu](engine/runtime/editor-and-menu.md), [persistence](engine/persistence.md) |
| Engine probe with CLI and MCP server ([ADR 0012](adr/0012-engine-probe.md)) | [probe](engine/runtime/probe.md), [client](tooling/probe-client.md) |
| Automatic wall corner joins, thinner walls, corner posts cut with their walls, roofless buildings cut | [wall cut](engine/render/chunk-meshing-and-wall-cut.md) |
| Quit confirmation, start menu, macOS desktop shortcut | [runtime](engine/runtime/README.md), [editor and menu](engine/runtime/editor-and-menu.md) |

## Open items

- The full key check by hand in `eng/run.sh --town` after E1 input actions was never recorded: walk, run, aim, F, O, T,
  G/H, comma/period, 1..9, Q/E, brackets, right-click paint, Shift erase, L, scroll zoom, drag pan, Escape.
- `eng/regression.sh --quick` fails on `main` at the `audit` comparison (the `probes=` value of several scenarios differs
  from the recorded baseline). Observed 2026-12-20; either find the change that moved it or re-record the baseline on
  purpose.
- Distribution: nothing bundles the Vulkan loader, MoltenVK and the ICD. `eng/run.sh` relies on Homebrew, and a macOS
  build that leaves the development machine needs them inside an `.app` (deferred since M0, 2026-12-10).
- Licence audit: the Microsoft.Extensions packages are MIT by licence expression but ship no `LICENSE` file, so
  `eng/ThirdPartyNotices.targets` copies only their third party notices. Not audited (M0).
- UI text: no font or DPI scaling is configured for ImGui; M1 observed 1x text on a 2x display (readable, small).
- The feel of fades, cuts and aiming has never been checked at the keyboard as a whole (M7.5 to M7.7 relied on captures,
  scripted walks and the tour).

## Found while documenting (2026-12-20)

Read from the code, not reproduced or fixed. Confirm before acting.

| Area | Possible defect |
| --- | --- |
| Builder | a number key can select an undefined tile id if ids 1 to 9 have a gap, and the next lookup throws |
| Probe | after leaving a play test it still points at the old simulation |
| Probe | a call that times out while queued still runs; a non-numeric `timeoutMs` closes the connection without a reply |
| Items | picking up an `item_stack` spawned with item id 0 (for example through the probe) throws |
| Simulation | an already blocked entity skips collision checks until it is free; there is no swept collision |
| Persistence | a damaged map file can raise a raw .NET exception instead of `ContentException` |
| World, render | an edit in a neighbouring chunk may leave stale lamp light |
| Models | `GlbReader` ignores transforms on non-joint ancestors; a second clip change during a cross-fade starts from the older pose |

Comments that no longer match the code: `WallCut` (says percent of a storey, values are art pixels), `ChunkMeshCache`
(door rule, the code uses the `door` tag), `Chunk.Modified` ("until persistence exists"), `VisibilitySystem` (wall
heights "advance over time", they are applied at once), `ItemScatter` (tries levels 0 and 1 only). ADR records that
differ from today's code: 0004 (`SpriteInstance` is 64 bytes, not 48), 0008 (`BindBehaviour`, not `SetBehaviour`).

## Next

### E2: views without a player

- Visibility, occluders and sight take N viewers and factions; fog of war per faction.
- Render views carry any number of see-through holes and points of interest (storage buffer instead of push constants).
- Camera modes: follow (today), free strategy camera with edge scroll, bounds and smooth zoom; a rotation decision (four
  90 degree views or none) recorded in an ADR.

Questions to settle before starting, with recommendations where one was made:

1. **Viewers and factions:** should the visibility modules take a list of viewers each with a faction id, and is a
   faction a registered column or part of the entity definition? Recommended: a column, defaulted from the definition.
2. **See-through holes:** move holes and points of interest to a storage buffer with a fixed capacity per frame (for
   example 64), with a box per hole instead of one character's body box?
3. **Camera modes:** one camera mode contract in the runtime (follow, free strategy) with `CharacterCamera` as one
   implementation, and camera settings leaving `VisibilityTuning`?
4. **Rotation:** four 90 degree views (every sprite drawn four times, walls per view) or none? Recommended: none for
   now, decided explicitly in an ADR.

Also from E0: the generic `ChunkMeshCache.Collect<TLevel, TWall>` may be slightly slower than the shape it replaced
(noisy A/B); microbenchmark it before E2 adds more cuts ([wall cut](engine/render/chunk-meshing-and-wall-cut.md)).

### E3: navigation

Grid A* over edge walls, doors, windows, stairs and levels using tile costs; hierarchical search and path caching with
incremental updates on world edits; flow fields and local avoidance; deterministic and allocation-free.

Carried over from the prototype reports (2026-12-10..11), with the suggestion made there:

- Entities do not collide with each other and there is no spatial index; pathfinding and combat need both.
- Path following: `WaypointWalker` steering between waypoints, with the corner assist doing door alignment.
- A flight of stairs is one edge between two levels (its rails already make it enterable only at its ends).
- Windows block NPCs at first; climbing through them as a slow edge comes later.
- Path requests are queued and spread over ticks under a budget (suggested: 20 per tick at the then 20 Hz).
- NPCs have no vision of their own; noticing the followed character could be a cheap on-demand line of sight check per
  NPC against the same blocker grid.
- A useful first exercise of items and paths together: wanderers walk to loose items and pick them up.

### E4: interaction

Picking (screen to cell, wall edge, entity, aware of levels and the cutaway); box and click selection; per-entity order
queues defined by games; a deterministic command stream for every input that changes the simulation.

Doors have no open or closed state today: they always pass movement and sight. Opening and closing (blocking both when
closed) was suggested as part of interaction; pathfinding has to know about it.

### E5: time models

The fixed real-time tick stays the base; a turn and action scheduler on top; pause, slow motion and speed control.
Systems running in a declared order inside the tick replace bind-by-name behaviours.

### E6: persistence

Save and load world, entities and module state; versioned format with migrations; round-trip and determinism tests.
Today only edited chunks are saved ([persistence](engine/persistence.md)).

### E7: game UI and audio

An in-game UI layer separate from ImGui (approach in an ADR); user bindings over the game's input file, a rebinding UI,
gamepads; textured models (moved from E1); audio through a BRUTAL package chosen in an ADR.

### E8: tools and content pipeline

A map editor beyond walls and tiles (rooms, buildings, entities, lights); hot reload of definitions and sprites; asset
packing; sample content such as the demo town as data; tool registration so the host overlay stops knowing module fields.

### E9: scale

Thousands of active units with sim and meshing on the BRUTAL `JobScheduler` while keeping determinism; streaming of
saved chunks and memory budgets; a stress sample.

### E10: networking (optional)

Lockstep multiplayer over the E4 command stream (BRUTAL has `Brutal.RakNet` bindings).

## Genre samples

Each sample proves that the engine carries one genre without genre code in the core.

| Sample | Proves | After |
| --- | --- | --- |
| `Sample.Character` | character action: follow camera, cutaway, line of sight, items | exists |
| `Sample.RTS` | free camera, selection, many units, crowd paths, fog per faction | E2 to E4 |
| `Sample.Tactics` | grid paths, turns, action points, line of sight per unit | E3 to E5 |
| `Sample.Colony` | building, many agents, saves, large maps | E6 and E9 |
