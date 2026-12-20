# Vision

What Isopixel is for, which games it has to carry, and what it deliberately is not. Decision record:
[ADR 0006](../adr/0006-engine-not-game.md).

## What Isopixel is

- **An engine, not a game.** Its product is the capability to build isometric games. Every game, including the bundled
  test scene, is a client of the engine and lives outside its core.
- **Isometric first.** A 2:1 projection with a pixel-perfect camera, a chunked multi-level grid world with edge walls,
  sprites for tiles and walls, skinned 3D meshes for characters and objects, all in one depth-sorted scene.
- **Code first.** Games are C# projects that reference the engine and register their content, behaviours and input. Tools
  are ImGui windows inside the running game, not a separate editor application.
- **A distribution over BRUTAL.** [BRUTAL](https://github.com/ahwootech/BRUTAL) is the kernel (interop, Vulkan bindings,
  maths, memory, jobs, logging); Isopixel is the engine built on top, the way a Linux distribution is built on the
  kernel. See [ADR 0007](../adr/0007-brutal-distribution-and-selective-forks.md).

## What it is not

- Not a general 3D engine: no free 3D camera, no physically based rendering pipeline, no open-world 3D terrain.
- Not an editor-first engine: no scene graph editor or asset browser application.
- Not tied to one genre: character visibility, inventory or any other genre rule is a module a game opts into, not a
  property of the engine.

## Why this framing

The prototype phase (2026-12-10 and 11) was planned as a Project Zomboid-like survival game. That framing leaked into the
code: a closed entity enum `{Player, Wanderer, Item}`, a visibility pipeline and shaders built around one player, and a
571-line client that *was* the demo. An engine built that way cannot carry a strategy or a colony game without being
rewritten. The 2026-12-11 decision put genre code outside the core and made the compiler check it
([architecture](architecture.md)).

The relationship to BRUTAL follows BRUTAL's own contributing guide, which calls BRUTAL a framework and not a game engine,
and declines engine-style features (scene graphs, editors, high-level renderers, gameplay systems). Those belong here.
Patches to BRUTAL itself go into a selective fork and, where they are general, are offered upstream.

## Target genres

The engine must carry four families of isometric games. R: required, o: useful, blank: not needed. State as of
2026-12-20.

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
| Data-defined entities | R | R | R | R | exists (E1) |
| Input action mapping | R | R | R | R | exists (E1) |
| Pathfinding (walls, doors, stairs, levels) | R | R | R | R | missing |
| Crowd movement (flow fields, avoidance) | o | R |  | R | missing |
| Picking and box selection | o | R | R | R | missing (the editor picks cells and edges only) |
| Orders and a deterministic command stream | o | R | R | R | missing |
| Turn and action scheduler, pause and speed | o | o | R | R | missing (fixed real-time tick only) |
| Saves (world, entities, versioned) | R | R | R | R | partial: edited world chunks only |
| In-game UI (not the ImGui debug layer) | R | R | R | R | missing |
| Audio | R | R | R | R | missing |
| Items and inventory | R |  | o | R | exists as a module |
| Thousands of active units, multithreaded sim | o | R |  | R | partial: 100k sprites, single-threaded sim |
| In-game map and content tools, hot reload | R | R | R | R | partial: builder, world editor, visibility panel |
| Lockstep networking | o | R | o |  | missing |

The order of the [roadmap](../roadmap.md) follows this table: foundations shared by all four genres come first.
