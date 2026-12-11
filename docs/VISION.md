# Vision

Isopixel is an isometric game engine for C# on BRUTAL. This document says what it is for, which games it must carry, and
the rules every subsystem follows. Decision record: [ADR 0006](adr/0006-engine-not-game.md).

## What Isopixel is

- **An engine, not a game.** Its product is the capability to build isometric games. Every game, including the bundled
  test scene, is a client of the engine and lives outside its core.
- **Isometric first.** A 2:1 projection with a pixel-perfect camera, a chunked multi-level grid world with edge walls,
  sprites for tiles and walls, skinned 3D meshes for characters and objects, all in one depth-sorted scene.
- **Code first.** Games are C# projects that reference the engine and register their content, systems and input. Tools
  are ImGui windows inside the running game, not a separate editor application.
- **A distribution over BRUTAL.** BRUTAL is the kernel (interop, Vulkan bindings, maths, memory, jobs, logging); Isopixel
  is the engine built on top, the way a Linux distribution is built on the kernel. See
  [ADR 0007](adr/0007-brutal-distribution-and-selective-forks.md).

## What it is not

- Not a general 3D engine: no free 3D camera, no physically based rendering pipeline, no open-world 3D terrain.
- Not an editor-first engine: no scene graph editor or asset browser application.
- Not tied to one genre: survival, character visibility, inventory or any other genre rule is a module a game opts
  into, not a property of the engine.

## Target genres

The engine must carry four families of isometric games. The table lists what each needs from the engine and the state of
that capability today (2026-12-11). R: required, o: useful, blank: not needed.

| Capability | Character action / shooter | RTS | Turn-based tactics | Colony / sim | State |
| --- | --- | --- | --- | --- | --- |
| 2:1 projection, pixel-perfect zoom and pan | R | R | R | R | exists |
| Chunked, streamed, multi-level world with edge walls, doors, windows, stairs | R | R | R | R | exists |
| Sprites and skinned meshes in one depth-sorted scene | R | R | R | R | exists (one model kind) |
| Sun and point lighting | R | o | o | R | exists |
| Building cutaway and per-building levels | R | o | R | R | exists, centred on one character |
| Line of sight and fog of war | R | R | R | o | partial: one viewer, no factions |
| Follow camera (look-ahead, aim) | R |  | o |  | exists |
| Free camera (edge scroll, bounds, rotation) | o | R | R | R | partial: pan and zoom only |
| Data-defined entities (definitions, components) | R | R | R | R | missing: closed `EntityKind` |
| Input action mapping | R | R | R | R | missing: keys hard-coded |
| Pathfinding (walls, doors, stairs, levels) | R | R | R | R | missing |
| Crowd movement (flow fields, avoidance) | o | R |  | R | missing |
| Picking and box selection | o | R | R | R | missing |
| Orders and a deterministic command stream | o | R | R | R | missing |
| Turn and action scheduler, pause and speed | o | o | R | R | missing (fixed real-time tick only) |
| Saves (world, entities, versioned) | R | R | R | R | missing |
| In-game UI (not the ImGui debug layer) | R | R | R | R | missing |
| Audio | R | R | R | R | missing |
| Items and inventory | R |  | o | R | exists as a module |
| Thousands of active units, multithreaded sim | o | R |  | R | partial: 100k sprites, single-threaded sim |
| In-game map and content tools, hot reload | R | R | R | R | partial: tile brush, visibility panel |
| Lockstep networking | o | R | o |  | missing |

The order of the [roadmap](ROADMAP.md) follows this table: foundations shared by all four genres first.

## Principles

These already hold in the code and stay binding for every new subsystem.

1. **Genre rules live in modules or games, never in the core.** The core knows cells, entities, components and views;
   it does not know a player, a survivor or a faction's goals. A feature reaches the core only when at least two genres
   need it.
2. **Deterministic simulation.** World and simulation code run on a fixed tick, take intent as input and never read
   wall-clock time, `System.Random`, `Parallel` or LINQ (enforced at compile time by
   `eng/BannedSymbols.Deterministic.txt`). Replays, lockstep and turn-based play depend on this.
3. **Presentation never mutates the simulation.** The renderer reads world and entity state; smoothing, fades and
   interpolation are render-side only.
4. **Zero steady allocations in hot paths.** Frames, ticks and streaming allocate nothing after warm-up; tests and smoke
   runs measure it.
5. **Data-driven content.** Tiles, items, animations and (from E1) entities are defined in versioned JSON with stable ids,
   art in PNG and glb. A game adds content without touching engine code.
6. **Headless tests for every rule.** Everything except the GPU path is testable without a window; the GPU path is
   checked by smoke runs, frame captures and validation layers.
7. **Measured gates.** A milestone is done when its report shows what works, what was measured, what was deferred and the
   risks, and a sample uses the new feature.
8. **Small, verifiable steps.** Each milestone stops for review before the next one starts.

## Relation to BRUTAL

BRUTAL's own contributing guide describes this split: "BRUTAL is a framework, not a game engine. [...] Think of the
relationship between the Linux kernel and a distribution like Ubuntu. BRUTAL is the foundation, and developers build their
own systems on top of it." Upstream declines engine-style features (scene graphs, editors, high-level renderers,
gameplay systems), so they belong in Isopixel. Patches to BRUTAL itself go into a selective fork and, where they are
general, are offered upstream.
