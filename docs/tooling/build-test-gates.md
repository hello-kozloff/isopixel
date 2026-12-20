# Build, test and quality gates

How the repository is built and what stops a bad change: MSBuild settings, `build.sh`, architecture and source rules,
allocation tests, smoke runs, scenario captures, the scripted tour and `eng/regression.sh` with its baseline.

## 1. What it is

Two commands and a set of rules that run inside them:

- `./build.sh [Debug|Release]` (default Release): text rules, restore, build, format check, tests. Fast, headless.
- `eng/regression.sh [--quick]`: `build.sh` plus runs of the real application, compared with a recorded baseline. Needs
  a display and a window.

| Layer | Where it runs | What fails it |
|---|---|---|
| Text rules | `build.sh`, commit hook | a long dash character |
| Compiler and analyzers | build | any warning, including banned APIs and BRUTAL analyzers |
| Format check | `build.sh` | `dotnet format whitespace` would change a file |
| Architecture and source rules | tests | a forbidden reference, a resurrected concept, content found by folder scan |
| Unit and headless tests | tests | behaviour, including allocation budgets |
| Tour | regression | movement or camera numbers differ |
| Scenario captures | regression | audit numbers or frame hashes differ |
| Smoke runs | regression | Vulkan validation messages or steady state allocations differ |

There is currently no continuous integration: everything runs locally.

## 2. Why it exists

- The engine promises things a compiler does not check by default: a deterministic simulation, headless core
  assemblies, a one way dependency graph, a frame loop without garbage, clean Vulkan usage.
- Rendering and visibility bugs are visual. Unit tests do not notice that a wall now hides the player in one
  viewpoint, or that the camera stutters on stairs.
- Large restructurings (splitting engine, modules and sample; moving content into data files) were done with the rule
  "behaviour must not change at all", which only a byte comparison can prove.
- The BRUTAL packages are a third party dependency with native binaries and licence obligations.

## 3. Abstractions

### Build contracts

| Piece | Contract |
|---|---|
| `Directory.Build.props` | compiler and restore policy of every project |
| `Directory.Build.targets` | per project extras: analyzers, test visibility, determinism bans, licence notices |
| `Directory.Packages.props` | the only place that states package versions |
| `IsopixelDeterministic` | MSBuild property a project sets to get the banned API list |
| `global.json`, `Isopixel.slnx` | SDK 10.0.405 (`rollForward latestFeature`), Microsoft.Testing.Platform runner; folders `src`, `samples`, `tools`, `tests` |

### Runtime contracts the gates rely on

The application cooperates with the gate. These are part of its public behaviour:

- `--tour` and `--scenario` are hermetic: no live input, fixed 1/120 s step, streaming without a time budget, no splash.
- `--smoke-frames N` runs N frames and prints a report; the exit code is 1 if validation reported errors.
- `--capture PATH` writes the frame and the game prints an `audit` line.
- The tour prints lines starting with `tour:` and `motion:`.

These flags are described in [Sample.Character](../samples/sample-character.md) and
[runtime](../engine/runtime/README.md).

## 4. How it works

### 4.1 build.sh

1. Change to the repository root and source `eng/dotnet-env.sh` (`dotnet` from PATH, else `~/.dotnet`; telemetry off).
2. `eng/check-text.sh`.
3. `dotnet restore`, with `--locked-mode` when `CI=true`.
4. `dotnet build Isopixel.slnx --no-restore`.
5. `dotnet format whitespace --verify-no-changes`.
6. `dotnet test --solution ... --no-build`.

Shaders are compiled during the build of `Isopixel.Render` by `glslangValidator` (target Vulkan 1.2), so it must be on
PATH or given as `-p:GlslangValidator=...`. See [sprites and shaders](../engine/render/sprites-and-shaders.md).

### 4.2 Compiler policy

`Directory.Build.props` sets: `net10.0`, latest C#, nullable and implicit usings, unsafe allowed,
`TreatWarningsAsErrors` (MSBuild warnings too), `AnalysisLevel` `latest-recommended`, code style enforced in build,
documentation files generated with CS1591 suppressed (required for the unused usings rule IDE0005 to work),
`Deterministic` builds, lock files, `InvariantGlobalization`, English satellite resources only.

`.editorconfig` follows BRUTAL conventions: LF, UTF-8, file scoped namespaces, `var` preferred, private fields
`_camelCase`, CA1707 off so constants are `UPPER_CASE`. `.gitattributes` forces LF and marks PNG as binary.

`Directory.Build.targets` adds:

- a direct `Ahwoo.BRUTAL.Core` reference in every project. Its Roslyn analyzers (`BRUTALCORE*`) flow only through a
  direct reference because other BRUTAL packages depend on it with `exclude="Build,Analyzers"`;
- `InternalsVisibleTo` the two test projects;
- for `IsopixelDeterministic` projects, `Microsoft.CodeAnalysis.BannedApiAnalyzers` with
  `eng/BannedSymbols.Deterministic.txt`;
- for executables that are not tests, `eng/ThirdPartyNotices.targets`.

### 4.3 Packages and lock files

Central package management with transitive pinning: every version is in `Directory.Packages.props`, BRUTAL packages
and their native packages included, so a transitive bump cannot change binaries silently. Each project has a
`packages.lock.json`. After changing references regenerate them with `dotnet restore --force-evaluate`; lock files list
project names, so renaming a project changes them too.

### 4.4 Licence notices

The BRUTAL License (sections 2.3 and 4.0) requires notices to ship with a product. `ThirdPartyNotices.targets` copies
`LICENSES/`, `LICENSE*` and `THIRD-PARTY-NOTICES*` of each contributing package to `licenses/<package id>/` next to the
executable and writes `NOTICE.txt`. A new sample gets this without a line in its project file. See
[ADR 0007](../adr/0007-brutal-distribution-and-selective-forks.md).

### 4.5 Text rules and git hook

`eng/check-text.sh` runs `git grep` over tracked and untracked text files for the characters U+2014 and U+2013 (lock
files excluded). `.githooks/commit-msg` rejects the same characters in commit messages; enable it once with
`git config core.hooksPath .githooks`.

### 4.6 Banned symbols

Projects marked deterministic (Core, World, Sim, the headless halves of the modules, `Sample.Character.Sim`) may not
use:

| Banned | Instead |
|---|---|
| `System.Random`, `Guid.NewGuid` | `Hashing` functions seeded from the world |
| `DateTime` and `DateTimeOffset` clocks, `Environment.TickCount`, `Stopwatch` | simulation ticks |
| `Threading.Tasks.Parallel` | the engine's job model, so order stays defined |
| `System.Linq.Enumerable` | loops (hidden allocations) |

A violation is diagnostic RS0030 and fails the build. It was verified when introduced that `Random`, `DateTime.Now` and
`Enumerable` do fail.

### 4.7 Architecture tests

`tests/Isopixel.Tests/ArchitectureTests.cs` reads the project files themselves, so a rule holds even before any code
uses a forbidden reference. It classifies every project under `src`, `samples`, `tests` and `tools` as engine, module,
sample, tests or tool.

| Test | Rule |
|---|---|
| `EveryProjectIsClassifiedAndHasAReferenceRule` | a new project fails until it gets a row in the allowed table |
| `ProjectReferencesStayWithinTheirRule` | references are a subset of that row |
| `EngineReferencesNoModuleOrSampleAndModulesReferenceNoSample` | dependency direction |
| `ModuleGraphIsAcyclic` | Kahn's algorithm over module references |
| `HeadlessProjectsReferenceNoPresentationPackageAndAreDeterministic` | no Vulkan, GLFW, ImGui and similar; flag set (Persistence is headless but exempt from the bans) |
| `EngineTestsReferenceNoSample` | engine tests stand alone |
| `OnlyRenderAndRuntimeUsePresentationPackagesAmongEngineProjects` | presentation is confined |
| `RuntimeOwnsTheSplashAndOnlyNoSplashSkipsIt` | the logo asset exists and `HostOptions.NoSplash` is the only public member that mentions the splash |

The probe client in `tools/` may reference no engine project. The layout rationale is in
[ADR 0008](../adr/0008-engine-modules-samples-layout.md) and [ADR 0006](../adr/0006-engine-not-game.md).

### 4.8 Source rules and other guard tests

| Test | Rule |
|---|---|
| `SourceRulesTests.ClosedKindEnumsStayRemoved` | no `EntityKind` or `TileKind` anywhere: kinds come from definition files |
| `SourceRulesTests.OnlyRuntimeAndRenderUseGlfw` | raw input stays behind input actions |
| `SourceRulesTests.ContentIsNotFoundByScanningFolders` | no `Directory.GetFiles` or `EnumerateFiles` in `src` and `samples`; content comes from manifests |
| `ContentSchemaTests` | every shipped definition file has schema 1 and parses; a new file needs a parser |
| `ShaderConstantsTests` | constants in `constants.glsl` equal the C# ones used by CPU replicas; includes declare their extension |
| `SpriteManifestTests` | atlas order unchanged |

### 4.9 Allocation tests

The frame loop must not allocate in steady state. Tests measure it with `Allocations.Fewest(body, attempts = 5)`: a
warm up call, then the smallest `GC.GetAllocatedBytesForCurrentThread` delta of several attempts. A single attempt is
noisy because a collection caused by parallel tests can move the counter by about 8 KB (the allocation context). Both
test projects turn `TieredCompilation` off, since re-jitting at a higher tier allocates on the test thread.

### 4.10 regression.sh

```mermaid
flowchart TD
  S["1. build.sh: at least MIN_TESTS tests, 0 failed"] --> T["2. tour twice, Release: tour and motion lines equal the baseline"]
  T --> C["3. seven scenario captures: audit lines, then PNG SHA-256"]
  C -->|--quick| P["PASS"]
  C --> K["4. four smoke runs: validation clean, allocations equal"]
  K --> P
```

It stops at the first failure, prints the difference and keeps all logs in a temporary directory. Environment:
`BASELINE` (directory to compare with), `MIN_TESTS` (default 272). It needs the display awake (vsync) and must never
run twice at once.

`eng/run.sh` is the launcher it uses: `CONFIG` (default Debug), on macOS `DYLD_FALLBACK_LIBRARY_PATH` (Homebrew's layer
manifests name libraries without a path), build of the sample, then the binary with the given arguments.

### 4.11 Smoke runs

| Log | Configuration and arguments | Exercises |
|---|---|---|
| `smoke-relTownWalk` | Release, 900 frames, `--town --walk --validation` | walking through the town with visibility active |
| `smoke-rel` | Release, 600 frames, `--smoke-resize --validation` | swapchain recreation (resize at half time to 1280 x 720) |
| `smoke-relFly` | Release, 900 frames, `--fly --no-validation` | chunk streaming at speed, timings without layers |
| `smoke-debug` | Debug, 600 frames, `--smoke-resize --validation` | validation only; allocations not compared |

Each run must report `errors 0, warnings 0` on its validation line. Steady state allocations exclude a 2 s warm up
(tier up compilation allocates, about 14 KB over 60 frames in early measurements), audit frames and probe captures.
Bytes and the number of allocating frames are compared; which frames and the window length vary with timing and are
stripped.

### 4.12 Scenario captures and tour

`eng/capture-scenarios.sh OUTDIR` runs `--scenario NAME --capture` for the seven
[view scenarios](../samples/sample-character.md) and keeps the `audit` lines. The gate compares those lines first
(they say what changed: visible share, cut and hidden sprites, sprite count), then the SHA-256 of each PNG (which
catches anything else). The tour is run twice to prove that it is reproducible at all before trusting the comparison.

### 4.13 The baseline

The recorded baseline belongs in `eng/baseline/`:

| File | Used by the gate | Content |
|---|---|---|
| `README.md` | no | when, where and why it was recorded, and the rule |
| `build.log` | no | output of `build.sh` |
| `tour.log` | `tour:` and `motion:` lines | a tour run |
| `scenarios.log` | `audit` lines | the capture run |
| `captures.sha256` | yes | hash per scenario PNG |
| `smoke-rel.log`, `smoke-relFly.log`, `smoke-relTownWalk.log` | allocation line | smoke reports |
| `smoke-debug.log` | no comparison | Debug report, for reference |

The rule: tour and audit lines are identical, hashes are identical unless a step changes atlas or draw order on purpose
and says so (then the new baseline goes in its own commit), allocations equal, validation clean. When the gate fails,
find the cause; never record a new baseline to make it pass.

**Recording of 2026-12-17** (Apple M1 Pro, MoltenVK 1.4.2, .NET 10.0.405, vsync 120 Hz), made after the visibility
fixes (rounded cutaway ends, wall caps, outlined openings, textured sprites, wall thickness) changed audit lines and
hashes on purpose:

- 272 tests; tour: waypoint 22 reached, 0 skipped, 6253 frames; camera jerk p50 1.00, p99 1.41, max 2.24 device px,
  9 reversals; player on screen jerk 0.00; off centre at most 40 px.

| Scenario | probes | cut | hidden | upper | collapsed | sprites |
|---|---|---|---|---|---|---|
| inside | 0.208 | 53 | 429 | 1208 | 1 | 5617 |
| upper | 0.200 | 53 | 227 | 729 | 1 | 6092 |
| behind4 | 0.247 | 41 | 370 | 1482 | 1 | 5350 |
| street | 0.122 | 81 | 429 | 1401 | 2 | 5760 |
| doorway | 0.085 | 12 | 263 | 1278 | 1 | 5675 |
| stairs | 0.120 | 15 | 263 | 1553 | 0 | 6034 |
| peek | 0.205 | 15 | 263 | 1292 | 1 | 5788 |

The player is 1.000 visible with and without the hole in all seven.

| Smoke | Steady state allocations |
|---|---|
| Release with resize | 400 B in 1 frame (301 frames) |
| Release town walk | 0 B over 671 frames |
| Release fly | 56 B in 1 frame (281 frames) |
| Debug with resize | 417904 B over 370 frames (not a gate) |

**First recording, 2026-12-11** (commit 9f60045, same machine, Vulkan 1.3.357), made before the engine and sample
split: 245 tests; tour identical in shape (6253 frames; identical in 4 of 5 runs, the first disturbed by the keyboard,
which led to hermetic automation); Release allocations 400 B (resize), 0 B (town walk), 56 B (fly); Debug 312184 B.
The restructurings that followed (the engine, module and sample split, then data driven content) reproduced their
baselines byte for byte.

### 4.14 Other scripts in eng/

| Script | Purpose |
|---|---|
| `probe.sh` | builds `tools/Isopixel.Probe` when sources are newer and runs it; `probe.sh mcp` is the MCP server registered in `.mcp.json`, see [probe client](probe-client.md) |
| `make-shortcut.sh` | macOS `Isopixel.app` on the desktop that runs the menu in Release; refuses to overwrite a foreign app; logs to `~/Library/Logs/Isopixel.log` |
| `fetch-pz-refs.sh` | downloads Project Zomboid reference screenshots into a git ignored folder, see [references](../modules/character-visibility/pz-references.md) |

### 4.15 Placeholder art generators

Both use only the Python standard library and write into `samples/Sample.Character/assets/`. Generated files are
committed; the generators are run by hand.

`gen-test-sprites.py` writes the PNG files. Textures come from the Kenney "Retro Textures Fantasy" pack (CC0), vendored
with its licence in `eng/assets/`. Floors are projected onto a 64 x 32 diamond with a 2 x 2 box filter. Walls, blocks
and stairs are solids ray marched into 64 x 128 sprites (top corner at (32, 96)) with face shades for top and the two
sides. Walls come as north, west, corner and post variants; their thickness (0.05 tile) must match
`SpriteInstance.CUT_BASE_OFFSET`. Scale: 1 tile is 1 m, 32 px along a wall, and 1 m of height is 39.2 px. A door
opening is 0.84 m by 2.09 m (it was 0.44 m by 1.79 m, lower than the 1.83 m person, which a playtest noticed). Walls
repeat the side texture just under their top edge and shade the top face like the side, because a flat top band showed
as a thin line between stacked storeys. Stairs exist as one cell (6 steps) and three cell flights (12 steps, 20 cm rise).
Items and the 2D person are procedural.

`gen-test-model.py` writes `models/person.glb`: a capsule humanoid of about 1.83 m with 7 joints, rigid single joint
weights, vertex colours, a nose to show facing, and clips `idle` (2 s), `walk` (1 s, about 1.5 m/s) and `jog` (0.7 s,
about 3.5 m/s).

## 5. Why this approach

| Gate or decision | Reason | Cost or rejected alternative |
|---|---|---|
| Warnings are errors | analyzer findings (BRUTAL misuse, banned APIs, AOT) are real defects | a new SDK or analyzer version can break the build |
| Format check is whitespace only | keeps diffs clean; style rules are already enforced by the build | |
| Banned symbols as analyzer | determinism errors surface at compile time, not as a diverging replay | rejected: relying on review |
| Architecture tests read csproj | modules being assemblies makes "engine never references a module" a compiler fact; the tests keep the graph from being widened by adding a reference | a table to maintain |
| Source rules | a removed design (closed enums, raw GLFW, folder scans) cannot creep back | string matching, not semantic |
| Allocation tests | a frame loop that allocates eventually stalls in the garbage collector | minimum of several attempts, tiering off |
| Validation in smoke runs | Vulkan misuse is silent until another driver | needs a window and a GPU |
| Tour | movement and camera feel expressed as numbers, so it can be compared | route tied to the demo town |
| Audit lines plus hashes | the numbers explain a change, the hashes catch the rest | any intended art change needs a new recording |
| Byte comparison, no tolerance | a restructuring must not change behaviour at all | baseline is tied to one machine, GPU stack and art revision |
| Timings not gated | run to run noise was as large as the differences seen (about 20 percent) | performance regressions are found by reading the logs |
| Lock files and pinned natives | the same binaries on every restore | lock files to regenerate |
| Long dash rule | Inferred: a typography preference of the owner, enforced mechanically because generated text tends to contain the characters | |

## 6. Invariants, limits and known debts

- **No CI.** A GitHub Actions workflow (Ubuntu and Windows on push and pull request, macOS on pull requests only
  because of billing) was removed on 2026-12-20. Windows was never verified; glslang installation there was untested.
- **Baseline is behind the art and draw code.** After 2026-12-17 wall corner sprites, corner post cutting, thinner walls,
  window size and roofless wall cutting changed the picture. A `--quick` run on 2026-12-20 passed build and tests (370),
  reproduced the tour lines of the 2026-12-17 recording exactly, but differed in `probes=` for four scenarios
  (inside, doorway, stairs, peek) and in all seven PNG hashes. Until a new recording is committed the gate cannot
  pass, and a real regression in captures can hide behind the known difference.
- `MIN_TESTS` defaults to 272, far below the current count, so it only catches large losses of tests.
- The baseline is valid for one machine and software stack. There is no tolerance based comparison.
- The gate needs an awake display. With the display asleep there is no vsync and timings are not comparable.
- Run `dotnet test` and the application with `</dev/null` when scripting them: an open stdin hung runs (prototype and E0).
  `eng/regression.sh` already does so.
- Debug builds allocate per frame (288 B more than before the engine split, partly from `IsoCamera.SnappedOrigin`
  being called three times a frame), so Debug allocations are not gated.
- Smoke walks are wall clock driven, so the number of vision recomputations varies between runs; allocations are
  gated, counts are not.
- Stale comments: the header of `eng/capture-scenarios.sh` names `Isopixel.World.ViewScenarios` (the type now lives in
  the sample).

## 7. Tests and verification

The gates are checked by being used: every phase of the engine split and of the data driven content work ran the full
regression. Parts have their own proof: the banned API list was verified to fail a build, the tour route is also walked
by a headless test (`LocomotionTests`), `ContentSchemaTests` parses every shipped file, and the rendering side of the
audit is mirrored by `RoomOcclusionAuditTests` on the CPU.

For a change, the practical order is: `./build.sh`, then `eng/regression.sh --quick`, then the full gate before
merging. A change that intends to alter the picture should explain the audit differences and record a new baseline
in its own commit.

## 8. Code map

| File | Content |
|---|---|
| `build.sh` | the build pipeline |
| `Directory.Build.props`, `Directory.Build.targets`, `Directory.Packages.props` | policy, extras, versions |
| `global.json`, `Isopixel.slnx`, `.editorconfig` | SDK, solution, style |
| `eng/regression.sh`, `eng/capture-scenarios.sh`, `eng/run.sh`, `eng/dotnet-env.sh` | gate and launchers |
| `eng/baseline/` | recorded expectations |
| `eng/check-text.sh`, `.githooks/commit-msg` | text rules |
| `eng/BannedSymbols.Deterministic.txt` | determinism bans |
| `eng/ThirdPartyNotices.targets` | licence files |
| `eng/gen-test-sprites.py`, `eng/gen-test-model.py`, `eng/assets/` | art generators and sources |
| `eng/probe.sh`, `eng/make-shortcut.sh`, `eng/fetch-pz-refs.sh` | developer helpers |
| `tests/Isopixel.Tests/ArchitectureTests.cs`, `SourceRulesTests.cs`, `Allocations.cs` | rules and allocation helper |

Related articles: [Sample.Character](../samples/sample-character.md), [probe client](probe-client.md),
[runtime](../engine/runtime/README.md), [probe](../engine/runtime/probe.md), [render](../engine/render/README.md),
[content](../engine/runtime/content.md), [ADR 0006](../adr/0006-engine-not-game.md),
[ADR 0007](../adr/0007-brutal-distribution-and-selective-forks.md),
[ADR 0008](../adr/0008-engine-modules-samples-layout.md), [ADR 0009](../adr/0009-app-host-and-splash.md).
