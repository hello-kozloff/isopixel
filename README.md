# Isopixel

Isometric survival sandbox in C# on [BRUTAL](https://github.com/ahwootech/BRUTAL) (.NET 10, Vulkan 1.3).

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
eng/run.sh                         # Debug client, validation on
CONFIG=Release eng/run.sh --no-validation
eng/run.sh --smoke-frames 600 --smoke-resize --validation   # prints a timing and allocation report
CONFIG=Release eng/run.sh --smoke-frames 900 --stress 100000 --stack 32 --zoom 1   # 100k sprites on screen
# Controls: WASD/arrows or mouse drag pan, wheel zooms in whole steps. Smoke runs skip the BRUTAL logo splash.
```

`eng/run.sh` sets `DYLD_FALLBACK_LIBRARY_PATH` on macOS: Homebrew's validation layer manifest names its dylib
without a path, so dyld must search `/opt/homebrew/lib`. Without it the client still runs, with validation off.

`glslangValidator` (Homebrew `glslang`, apt `glslang-tools`) compiles `src/Game.Render/Shaders/*` to SPIR-V during the build.
Test sprites in `assets/test` come from `python3 eng/gen-test-sprites.py` (stdlib only).

## Layout

| Path | What |
| --- | --- |
| `src/Game.Core` | Math, ids, deterministic utilities, commands and events. No rendering, no I/O. |
| `src/Game.World` | Chunked world, tiles, rooms, light and visibility data, edit commands. |
| `src/Game.Sim` | Entities, systems, pathfinding, AI, tick loop. |
| `src/Game.Persistence` | Chunk serialization, save versioning, migrations. |
| `src/Game.Render` | Vulkan renderer. Reads world snapshots, never mutates them. |
| `src/Game.Client` | Executable: window, input, UI, glue. |
| `tests/Game.Tests` | Headless tests (no GPU). |

Dependencies point one way: Core, World, Sim, Persistence; Render reads Core, World, Sim; Client uses all.
`tests/Game.Tests/ArchitectureTests.cs` enforces it. Core, World and Sim ban wall-clock time, `System.Random`,
`Parallel` and LINQ at compile time (`eng/BannedSymbols.Deterministic.txt`).

## Conventions

- Conventional Commits, scope = assembly: `feat(render): ...`. A `BRUTAL-Ref:` trailer names the BRUTAL file an API use is based on.
- No long dashes anywhere (checked by `eng/check-text.sh` and the commit hook).
- Milestone reports live in `docs/milestones/`, decisions in `docs/adr/`.

## Licences

Built with BRUTAL, used under the BRUTAL License v1.0. The build copies BRUTAL's `NOTICE.txt` and every shipped
package's licence files into the output (`licenses/`). The BRUTAL logo before gameplay (licence 2.2) and the credits
notice (2.1) arrive with the first gameplay build.
