# Isopixel

Isopixel is an isometric game engine for C# on [BRUTAL](https://github.com/ahwootech/BRUTAL) (.NET 10, Vulkan 1.3).

It is not a game. It is the base for isometric games of any kind: character action and shooters, real-time strategy,
turn-based tactics, colony and management sims. The town you see when you run it is a test sample that proves engine
features, not a product.

## Status

The prototype phase (2026-12-10..11, milestones M0 to M7.7) built the engine's first subsystems against one test scene:

- Vulkan renderer: instanced sprites in one draw call (100k on screen at 120 FPS), skinned glTF meshes, a pixel-perfect
  2:1 camera, an ImGui debug overlay;
- chunked multi-level world: streamed and pooled chunks, edge walls, doors, windows, stairs, JSON tile definitions;
- deterministic fixed-tick simulation: a generational entity store, collision, animation, stairs;
- lighting: a sun curve plus flood-filled point lights;
- character visibility: room cutaway, per-building levels, line of sight, view cone and seen memory;
- items and an inventory (as a module).

Milestone E0 (2026-12-12) split the engine from the sample: engine assemblies `Isopixel.*`, optional modules
`Isopixel.Modules.*`, an app host (`Isopixel.Runtime`, a game is one `IGame` class) and the character sample under
`samples/`. Milestone E1 (2026-12-17) made content data: entity definitions, tile shapes and tags, a sprite manifest, schema
versions and input actions. The engine still assumes one viewer: E2 removes it. See
[docs/roadmap.md](docs/roadmap.md).

## Documentation

The knowledge base starts at [docs/README.md](docs/README.md): one article per part of the engine, with what it is, how it
is built and why.

| Document | What |
| --- | --- |
| [docs/overview/](docs/overview/) | Vision, architecture, principles, glossary. |
| [docs/engine/](docs/engine/) | Core, world, simulation, persistence, render, runtime. |
| [docs/modules/](docs/modules/) | Camera, fog of war, building interiors, character visibility, items. |
| [docs/samples/](docs/samples/) and [docs/tooling/](docs/tooling/) | The sample; build, tests, gates and the probe client. |
| [docs/adr/](docs/adr/) | Architecture decisions. |
| [docs/roadmap.md](docs/roadmap.md) | Engine milestones, open items, their gates. |

## Setup (macOS, Apple silicon)

```sh
# .NET SDK pinned in global.json, per-user install (no sudo)
curl -fsSL https://dot.net/v1/dotnet-install.sh | bash -s -- --channel 10.0 --install-dir "$HOME/.dotnet"
# Vulkan loader, MoltenVK, validation layers, vulkaninfo
brew install vulkan-loader molten-vk vulkan-validationlayers vulkan-tools glslang
# Repo hooks (rejects long dashes in commit messages)
git config core.hooksPath .githooks
```

Optional, in `~/.zshrc`: `export DOTNET_ROOT="$HOME/.dotnet"; export PATH="$DOTNET_ROOT:$PATH"`. The scripts find `~/.dotnet` without it.

## Build, test, run

```sh
./build.sh                         # text rules, restore, build (warnings as errors), format check, tests
eng/run.sh                         # Debug sample client, validation on
eng/run.sh --menu                  # start menu: Player (demo town or your builder map) or Builder
eng/make-shortcut.sh               # macOS: Isopixel.app on the desktop, builds Release and opens the start menu
CONFIG=Release eng/run.sh --no-validation
eng/run.sh --smoke-frames 600 --smoke-resize --validation   # prints a timing and allocation report
CONFIG=Release eng/run.sh --smoke-frames 900 --stress 100000 --stack 32 --zoom 1   # 100k sprites on screen
eng/run.sh --tour                  # scripted walk-through with motion metrics
eng/capture-scenarios.sh           # frame captures and occlusion audit of the named viewpoints
eng/regression.sh [--quick]        # regression gate against eng/baseline: PASS or the first difference
```

Host flags (`--smoke-frames`, `--validation`, `--no-splash`, `--capture`, ...) are parsed by `HostOptions` in
`Isopixel.Runtime`; the rest (`--town`, `--tour`, `--scenario`, `--walk`, ...) by the sample's `SampleOptions`.

Sample controls: WASD/arrows move the character, F toggles camera follow, mouse drag pans, the wheel zooms in whole steps,
right click edits tiles, Escape asks before quitting (Enter confirms, Escape again cancels). Smoke runs skip the BRUTAL logo splash.

`eng/run.sh` sets `DYLD_FALLBACK_LIBRARY_PATH` on macOS: Homebrew's validation layer manifest names its dylib
without a path, so dyld must search `/opt/homebrew/lib`. Without it the client still runs, with validation off.

`glslangValidator` (Homebrew `glslang`, apt `glslang-tools`) compiles `src/Isopixel.Render/Shaders/*` to SPIR-V during the build.
Placeholder art comes from `python3 eng/gen-test-sprites.py` and `python3 eng/gen-test-model.py` (stdlib only).

## Builder

`eng/run.sh --builder` starts the sample in god mode: flat grass, no player, no NPCs, a free camera (WASD, right or middle drag
to pan, wheel to zoom) and the runtime's `WorldEditor` with a palette window. Left mouse places the brush (a wall goes on the
cell edge nearest the cursor), Shift + left mouse erases; the cell or wall edge under the cursor is outlined (red while erasing).
Cmd+Z or Ctrl+Z undoes a stroke, with Shift as well redoes (also the Undo and Redo buttons). `[` and `]` or the slider pick the
level (0..7), L toggles a lamp. "Show levels above" off hides everything above the edit level, for building interiors. The
palette groups come from `assets/defs/palette.json` (a tile in no group shows under "Other"); the builder's mouse bindings are
in `assets/builder-input.json`.

The map lives in `maps/builder.ipxmap` (or `--map PATH`): loaded at start, saved with F5, the Save button, and on quit when
there are unsaved edits. `eng/run.sh --map maps/builder.ipxmap` walks the same map with the character. The format
(`Isopixel.Persistence.WorldSave`) stores edited chunks whole, with tiles by name, so reordering `tiles.json` keeps maps working.

## Probe (debugging a running game)

`eng/run.sh --town --probe` (or `eng/probe.sh launch --town`) opens a debug port on 127.0.0.1:47811. `eng/probe.sh help`
lists the commands: stats and profiles, screenshots with or without the overlay, pause and step, injected input, camera,
world cells and regions, entities, reflection over exposed objects (`inspect`, `set`, `invoke`), the console log.
Claude Code reaches the same through the MCP server in `.mcp.json` (`isopixel_*` tools). See
[docs/engine/runtime/probe.md](docs/engine/runtime/probe.md) and [ADR 0012](docs/adr/0012-engine-probe.md).

## Layout

| Path | What |
| --- | --- |
| `src/Isopixel.Core` | Iso projection and cameras, frame pacing, PNG and glb readers, atlas packing, hashing. No rendering, no I/O policy. |
| `src/Isopixel.World` | Chunked multi-level world, tile registry, lighting, the visibility query contract. |
| `src/Isopixel.Sim` | Entity store with registered columns, entity definitions, fixed-tick simulation (movement, collision, stairs, animation), behaviours bound by name. |
| `src/Isopixel.Persistence` | Map files: snapshots of edited world chunks (`WorldSave`). |
| `src/Isopixel.Render` | Vulkan renderer. Reads world and entity state, never mutates it. Contracts for cuts, holes, sight and fades. |
| `src/Isopixel.Runtime` | App host: `GameHost.Run(IGame, HostOptions)` owns the window, Vulkan, ImGui platform, BRUTAL logo splash (`assets/brand/`), frame loop, world streaming, debug overlay, captures and the smoke report. |
| `src/Isopixel.Modules.*` | Optional modules, one assembly each (a `.Render` twin for GPU or ImGui code): CharacterCamera, FogOfWar, BuildingInteriors, CharacterVisibility, Items. The engine never references them. |
| `samples/Sample.Character/Sample.Character` | The sample executable: `CharacterGame : IGame` (input, camera, simulation, scene) and its flags. |
| `tests/Isopixel.Tests` | Headless engine and module tests (no GPU), architecture rules. |
| `tests/Sample.Character.Tests` | Headless tests that need sample content (demo town, scenarios, terrain). Together with the engine tests: 349 (272 at the start of E1). |
| `samples/Sample.Character/Sample.Character.Sim` | The sample's deterministic rules and content generation: terrain, demo town, view scenarios, item scatter. |
| `samples/Sample.Character/assets/` | Sample content: `defs/` (tiles, entities, items, animations), `sprites.json` (sprite and model manifest), `input.json` (input bindings), `test/` (placeholder PNGs), `models/` (glb). |
| `tools/Isopixel.Probe` | Client of the engine probe: command line and MCP server (`eng/probe.sh`). References no engine project. |
| `eng/` | Build, run, capture and asset generation scripts. |

Dependencies point one way: Core, World, Sim, Persistence; Render reads Core, World, Sim; Runtime hosts Render; modules use the engine and each other along an acyclic graph; the sample uses all.
`tests/Isopixel.Tests/ArchitectureTests.cs` enforces it. Headless projects (Core, World, Sim, the headless modules,
`Sample.Character.Sim`) ban wall-clock time, `System.Random`, `Parallel` and LINQ at compile time
(`eng/BannedSymbols.Deterministic.txt`).

Details: [architecture](docs/overview/architecture.md), [ADR 0008](docs/adr/0008-engine-modules-samples-layout.md),
[ADR 0009](docs/adr/0009-app-host-and-splash.md).

## Content

A game's content root is `assets/` next to its executable. Every definition file is JSON with `"schema": 1` at the root;
a missing or other version and any unknown property stop the load with a `ContentException` that names the file, the
entry and the property. Ids in definition files are stable (saves store them): never renumber.

| File | What |
| --- | --- |
| `defs/tiles.json` | Tiles: `shape` (floor, wall, stairs), `solid`, `walk`, `cost`, `tags` (`door`, `window`, `water`, any game tag). |
| `defs/entities.json` | Entity definitions: body, speeds, clips, the behaviour name the game binds. |
| `defs/items.json`, `defs/animations.json` | Items (Items module) and animation clips. |
| `sprites.json` | Every sprite and model; atlas order is this file's order. |
| `input.json` | Bindings of the game's input actions (GLFW key names, `MouseLeft`, `MouseRight`, `MouseMiddle`). |

Details: [content](docs/engine/runtime/content.md), [ADR 0010](docs/adr/0010-content-definitions.md),
[ADR 0011](docs/adr/0011-input-actions.md).

## Conventions

- Conventional Commits, scope = assembly: `feat(render): ...`. A `BRUTAL-Ref:` trailer names the BRUTAL file an API use is based on.
- No long dashes anywhere (checked by `eng/check-text.sh` and the commit hook).
- A change that alters how a module works updates its article under `docs/`; decisions go to `docs/adr/`. Milestone plans and
  reports are temporary: on close, what lasts moves into the articles and [docs/roadmap.md](docs/roadmap.md).
- Genre rules live in modules or samples, never in the engine core ([ADR 0006](docs/adr/0006-engine-not-game.md)).

## Licences

Isopixel is built on BRUTAL, used under the BRUTAL License v1.0. BRUTAL comes from NuGet; a BRUTAL package is forked into
`vendor/brutal/` only when it needs a patch ([ADR 0007](docs/adr/0007-brutal-distribution-and-selective-forks.md)).

Every game built with Isopixel is a "Product" under the BRUTAL licence and must:

- 2.1: show the BRUTAL copyright notice in its Credits screen or equivalent;
- 2.2: show the unaltered BRUTAL logo before gameplay starts (unless Ahwoo waives it in writing);
- 2.3: ship BRUTAL's `NOTICE.txt` alongside the game.

The build copies `NOTICE.txt` and every shipped package's licence files into every executable's output (`licenses/`).
`Isopixel.Runtime` shows the BRUTAL logo splash at start; only `HostOptions.NoSplash` (development, automation) skips it.
