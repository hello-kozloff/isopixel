# E0 plan: engine and sample split

Status: planned 2026-12-11. Branch: `e0/engine-sample-split` (from `main` at 9f60045).
This file is self-contained: a fresh session can execute E0 from it alone.

## 0. Read first

- Isopixel is an isometric **engine** on BRUTAL (.NET 10, Vulkan 1.3, macOS via MoltenVK), not a game. The town is a test
  sample. Docs: `README.md`, `docs/VISION.md`, `docs/ARCHITECTURE.md`, `docs/ROADMAP.md`, `docs/adr/0006`, `docs/adr/0007`.
- E0 is a **pure restructuring**: rename, split, invert dependencies. No new features, no behaviour change. Every phase
  ends with the regression gate (section 4) passing byte for byte against `docs/milestones/E0-baseline/`.
- Conventions: Conventional Commits with the assembly as scope (`refactor(render): ...`); **no long dashes** (U+2014,
  U+2013) in any file or commit message (`eng/check-text.sh`, commit hook). The owner commits on request only: ask at
  kickoff whether to commit after each phase (recommended: one commit per phase, never squash phases together).
- Environment: .NET SDK in `~/.dotnet` (scripts find it via `eng/dotnet-env.sh`), Vulkan and glslang from Homebrew. Run
  every `dotnet test` and every app run with `</dev/null` (an open stdin hung runs before). Smoke timings need the display
  awake (no vsync otherwise). The rtk hook rewrites `grep`/`rg` output: use `/usr/bin/grep` or `git grep` for raw lines;
  the shell is zsh, so quote globs.
- Never invent BRUTAL APIs: cite the BRUTAL source file a use is based on (`BRUTAL-Ref:` commit trailer).
- Stop at the end and write `docs/milestones/E0.md` (section 7); do not start E1.

## 1. Decisions (made with the owner, 2026-12-11)

The owner delegated the open E0 questions: "do it the way an engine architect at a large studio would". Decisions:

1. **Root namespace** `Isopixel`.
2. **Modules are separate assemblies**, so "the engine never references a module" is a compiler fact, not a convention.
   A module with both headless logic and GPU or ImGui code is split in two: `Isopixel.Modules.X` (headless,
   deterministic bans on) and `Isopixel.Modules.X.Render` (may use Vulkan, GLFW, ImGui). Modules form an explicit,
   acyclic dependency graph pinned by the architecture tests (section 2.3). Where engine code consumes module types
   today, the engine gets a small neutral contract and the module implements it (dependency inversion), with the exact
   same maths.
3. **Samples live in this repository** under `samples/`: the engine API will churn through E1 to E4 and the sample must
   change in the same commit; the gates run on the sample. A sample is split like a module: `Sample.Character.Sim`
   (deterministic rules and content generation, headless-testable) and `Sample.Character` (the executable).
4. **The BRUTAL logo splash is owned by `Isopixel.Runtime`** and on for every game (licence 2.2). The game API has no
   switch to turn it off; only developer flags parsed by the host skip it (`--no-splash`, smoke runs), and the sample's
   automation modes (`--tour`, `--scenario`) set the host's `NoSplash` through the host's parser. The logo file and the
   `NOTICE.txt` and licence copying (`eng/ThirdPartyNotices.targets`) come with the runtime, so every game gets them.
5. **Tests**: `tests/Isopixel.Tests` covers engine and modules and may not reference samples; `tests/Sample.Character.Tests`
   holds every test that needs sample content (demo town, scenarios, terrain generator). The total stays 245 plus the
   tests E0 adds (architecture rules, the behaviour hook).
6. **Sample executable** assembly is `Sample.Character` (today `Game.Client` builds `Isopixel.dll`, the engine's name).
   The window title stays "Isopixel" (no visible change).
7. **Automation runs are hermetic** (phase 0): the tour and the scenarios read no live keyboard or mouse and stream
   chunks without a wall-clock budget. Found while taking the baseline: a tour run during which the owner switched
   windows (Cmd+Shift shortcuts) took 3431 frames instead of 6253, because the tour reads live keys (Shift = run).
   Interactive play does not change.
8. ADRs written in the last phase: `0008-engine-modules-samples-layout.md` (assemblies, module graph, contracts, test
   split) and `0009-app-host-and-splash.md` (host API, splash ownership, automation flags).

## 2. Target layout

### 2.1 Projects

| Project | Path | Kind | Project references (upper bound) | Deterministic | Presentation packages |
| --- | --- | --- | --- | --- | --- |
| Isopixel.Core | src/Isopixel.Core | engine | none | yes | no |
| Isopixel.World | src/Isopixel.World | engine | Core | yes | no |
| Isopixel.Sim | src/Isopixel.Sim | engine | Core, World | yes | no |
| Isopixel.Persistence | src/Isopixel.Persistence | engine | Core, World, Sim | no (as today) | no |
| Isopixel.Render | src/Isopixel.Render | engine | Core, World, Sim | no | yes |
| Isopixel.Runtime | src/Isopixel.Runtime | engine | Core, World, Sim, Persistence, Render | no | yes |
| Isopixel.Modules.CharacterCamera | src/Isopixel.Modules.CharacterCamera | module | Core | yes | no |
| Isopixel.Modules.FogOfWar | src/Isopixel.Modules.FogOfWar | module | Core, World | yes | no |
| Isopixel.Modules.BuildingInteriors | src/Isopixel.Modules.BuildingInteriors | module | Core, World | yes | no |
| Isopixel.Modules.CharacterVisibility | src/Isopixel.Modules.CharacterVisibility | module | Core, World, FogOfWar, BuildingInteriors | yes | no |
| Isopixel.Modules.Items | src/Isopixel.Modules.Items | module | Core, World, Sim | yes | no |
| Isopixel.Modules.BuildingInteriors.Render | src/Isopixel.Modules.BuildingInteriors.Render | module | Core, World, Render, BuildingInteriors | no | yes |
| Isopixel.Modules.FogOfWar.Render | src/Isopixel.Modules.FogOfWar.Render | module | Core, World, Render, FogOfWar, BuildingInteriors, CharacterVisibility | no | yes |
| Isopixel.Modules.CharacterVisibility.Render | src/Isopixel.Modules.CharacterVisibility.Render | module | Core, World, Sim, Render, CharacterVisibility, BuildingInteriors, BuildingInteriors.Render, FogOfWar, FogOfWar.Render | no | yes (ImGui for the panel) |
| Isopixel.Modules.Items.Render | src/Isopixel.Modules.Items.Render | module | Core, World, Sim, Render, Items | no | yes |
| Sample.Character.Sim | samples/Sample.Character/Sample.Character.Sim | sample | Core, World, Sim, Items | yes | no |
| Sample.Character | samples/Sample.Character/Sample.Character | sample exe | any engine or module, Sample.Character.Sim | no | yes |
| Isopixel.Tests | tests/Isopixel.Tests | tests | engine and modules, no samples | | |
| Sample.Character.Tests | tests/Sample.Character.Tests | tests | engine, modules, Sample.Character.Sim | | |

Each project's real reference list is the minimum it compiles with; the table is the upper bound the architecture tests
allow. If a move needs a reference outside the table, stop and decide (usually a missing contract, see 2.4); never
widen the table silently.

### 2.2 Where every file goes

Engine (renamed, same files unless listed):

- `Isopixel.Core`: all of `Game.Core` except `Iso/CameraRig.cs`.
- `Isopixel.World`: `Chunk`, `ChunkCoord`, `WorldMap` (with `ITerrainGenerator`), `TileDef`, `TileRegistry`, `LightField`,
  `LightSource`, new `IVisibilityQuery` (2.4).
- `Isopixel.Sim`: `AnimationSet`, `EntitySimulation` (minus the wanderer AI and `PickUp`/`Drop`), `EntityStore`, `Facing8`,
  `WaypointWalker`, new `IEntityBehaviour` (2.4). `EntityKind` and the item columns of `EntityStore` stay (E1 debt).
- `Isopixel.Render`: `VulkanContext`, `Swapchain`, `SurfaceSelection`, `FrameRenderer`, `FrameTimings`, `GpuInfo`,
  `DepthTarget`, `GpuBuffer`, `TextureArray`, `SpriteAtlas`, `SpriteMasks`, `SpriteInstance`, `SpriteRenderer`,
  `ModelRenderer`, `ModelInstance`, `ModelInstanceBuilder`, `EntitySpriteBuilder`, `EntityPose`, `EntityLight`,
  `ChunkMeshCache`, `ShaderLoader`, `Shaders/*`, new contracts `SeeThroughHole`, `SightMask`, `ILevelCut`, `IWallCut`,
  `NoLevelCut`, `NoWallCut`, `WallCut.FULL` (2.4).
- `Isopixel.Runtime` (new, from `Game.Client`): `ImGuiPlatform`, `DebugOverlay`, `FrameStats`, `WorldStats`, `WorldStreamer`,
  `CameraController`, `WorldEditor`, the host (section 3) and `assets/brand/LOGO_BRUTAL_WHT.png`.

Modules:

- CharacterCamera: `CameraRig`.
- FogOfWar: `SeenMemory`. FogOfWar.Render: `SightWindow`.
- BuildingInteriors: `StructureMap`, `Cutaway`, `ViewCut`. BuildingInteriors.Render: the `ChunkMeshCache` adapters
  `ViewCutLevels` and `CutawayWalls` (2.4).
- CharacterVisibility: `VisionField`, `VisibilityTuning`. CharacterVisibility.Render: `VisibilitySystem`, `EntityFade`,
  `PlayerOccluder`, `OcclusionAudit` (with `Silhouette`), `VisibilityPanel` (folder `Tools/`).
- Items: `Inventory`, `ItemRegistry`, new static `ItemActions.PickUp`/`Drop` (bodies moved verbatim from
  `EntitySimulation`; they only use the public `EntityStore`). Items.Render: `ItemSpriteBuilder`.

Sample:

- `Sample.Character.Sim`: `TerrainGenerator`, `DemoTown`, `ViewScenarios`, `ItemScatter`, new `WandererBehaviour`.
- `Sample.Character`: `CharacterGame` (the `IGame`, from `ClientApp`), `Program`, `SampleOptions` (from `ClientOptions`),
  `SimulationDriver`, `PlayerInput`, `InventoryControls`, `DayClock`, `TestScene`, `MotionTrace`, the audit glue (`Audit`
  from `ClientApp`).
- Content: `assets/defs`, `assets/test`, `assets/models` move to `samples/Sample.Character/assets/`; `assets/brand` moves to
  `src/Isopixel.Runtime/assets/brand/`. Update `eng/gen-test-sprites.py`, `eng/gen-test-model.py`, `eng/fetch-pz-refs.sh`
  and every test that reads assets through `RepoRoot`. The output layout stays `<bin>/assets/...` (Content `Link`), so
  runtime paths do not change.

### 2.3 Module graph (acyclic, pinned by tests)

    CharacterCamera            -> (engine)
    FogOfWar                   -> (engine)
    BuildingInteriors          -> (engine)                  uses IVisibilityQuery, not VisionField
    CharacterVisibility        -> FogOfWar, BuildingInteriors
    Items                      -> (engine)
    BuildingInteriors.Render   -> BuildingInteriors
    FogOfWar.Render            -> FogOfWar, BuildingInteriors, CharacterVisibility
    CharacterVisibility.Render -> CharacterVisibility, BuildingInteriors, BuildingInteriors.Render, FogOfWar, FogOfWar.Render
    Items.Render               -> Items

Why `CharacterVisibility -> BuildingInteriors` and not the reverse: `Cutaway` and `ViewCut` take a `VisionField?` today but
only call `Enabled` and `CanSee`; that becomes the engine contract `IVisibilityQuery`. The only other back edges are
constants: `Cutaway.HoldSeconds = VisibilityTuning.CUTAWAY_HOLD` and `ViewCut.HoldSeconds = VisibilityTuning.COLLAPSE_HOLD`.
Move the values to their owners (`Cutaway.DEFAULT_HOLD_SECONDS = 0.3f`, `ViewCut.DEFAULT_HOLD_SECONDS = 0.3f`) and make
the `VisibilityTuning` constants alias them (`public const float CUTAWAY_HOLD = Cutaway.DEFAULT_HOLD_SECONDS;`).
`VisibilityTuning.CutawayStub = Cutaway.STUB` is already the right direction.

### 2.4 Engine contracts (dependency inversion, exact maths preserved)

All contracts are allocation-free; hot-path ones are generic over struct implementations so the JIT specialises them
(no interface dispatch, no boxing). Names are proposals; keep them neutral (no "player", no "character").

1. `Isopixel.World.IVisibilityQuery`: `bool Enabled { get; }`, `int Level { get; }`, `bool CanSee(int x, int y)`.
   `VisionField` implements it. `Cutaway.Update`/`PickRooms` and `ViewCut.Update` take `IVisibilityQuery?` (a class instance,
   no boxing; called per cell on cell change only).
2. `Isopixel.Sim.IEntityBehaviour`: `void BeforeMove(EntitySimulation sim, int index)` and
   `void AfterMove(EntitySimulation sim, int index, bool moved)`; `EntitySimulation.SetBehaviour(EntityKind kind,
   IEntityBehaviour? behaviour)` stores it in an array indexed by kind; expose `public uint Seed`. In `Tick` replace the
   two wanderer checks with `_behaviours[kind]?.BeforeMove(this, i)` at the exact place of the `Think` call and
   `?.AfterMove(this, i, moved)` at the exact place of the bump check (after `Aim`). `WandererBehaviour` (sample) holds
   `Think`, `_directions`, `THINK_SALT`, `MIN_THINK_TICKS` and `THINK_SPREAD` verbatim, with the same hash inputs
   (`Hashing.Hash2(i, (int)sim.TickNumber, sim.Seed ^ THINK_SALT)`). The sample registers it right after creating the
   simulation, before spawning. `SpeedOf` by kind stays (E1).
3. `Isopixel.Render.SeeThroughHole`: the record struct that `PlayerOccluder` is today without its factory:
   `(X, Y, Depth, CellX, CellY, Level, HoleRadius, CoreAlpha)`, the shader-mirrored constants (`RADIUS`, `MIN_ALPHA`,
   `DIAGONALS`, `BODY_HALF_WIDTH`, `BODY_HEIGHT`, `TALL_SPRITE_PX`, `HOLE_SOFT_START`, `HALF_LEVEL_DEPTH`, `CHEST_HEIGHT`
   since `constants.glsl` uses it) and the CPU mirrors of shader rules (`InRange`, `Overlaps`). `SceneView.Occluder`
   becomes `SceneView.Hole` of type `SeeThroughHole?`. `PlayerOccluder` (CharacterVisibility.Render) keeps
   `At(x, y, z, level)` returning a `SeeThroughHole` and aliases the constants. `ShaderConstantsTests` point at
   `SeeThroughHole`. The body box in the shader is still one character's (E2 makes holes data): say so in ARCHITECTURE.
4. `Isopixel.Render.SightMask`: `readonly ref struct SightMask(ReadOnlySpan<uint> packed, int version, int originX,
   int originY, int level)` and `SightMask.SIDE = 192` (shader `SIGHT_SIDE`). `SpriteRenderer.SetSight(int frameSlot,
   in SightMask mask)` and `SpriteRenderer.ClearSight()` replace `SetSight(int, SightWindow?)`, with the same
   upload-on-version-change logic. `SightWindow.SIDE = SightMask.SIDE`; `SightWindow.Mask` returns the struct. The sprite
   renderer sizes its sight buffers with `SightMask.SIDE`.
5. Entity opacity: `EntitySpriteBuilder.Build`, `ModelInstanceBuilder.Build` and `ItemSpriteBuilder.Build` take
   `ReadOnlySpan<float> opacity` instead of `EntityFade?`, read as `(uint)i < (uint)opacity.Length ? opacity[i] : 1f`
   (identical to `EntityFade.Alpha`; an empty span means opaque). `EntityFade.Values` exposes its array as a span.
6. `ChunkMeshCache` cut contracts (the largest change, do it carefully):

        public interface ILevelCut   // per-building level cut (today ViewCut + StructureMap)
        {
            bool Enabled { get; }            // view.Enabled && view.Structure != null
            int Level { get; }
            int RevealLevel { get; }
            float RevealAlpha { get; }
            bool RevealTouches(int x0, int y0, int size);          // TouchesBuilding(chunk, structure, RevealBuilding)
            bool HiddenTouches(int x0, int y0, int size);          // AnyHidden and the box test, exactly as today
            float Alpha(WallSlot slot, int x, int y, int level);   // view.LevelAlpha(structure.OwnerOf(slot, x, y), level)
        }

        public interface IWallCut    // wall stubs (today Cutaway)
        {
            bool Active { get; }             // ActiveCount > 0
            int Level { get; }
            bool Touches(int x0, int y0, int size);
            float HeightAt(WallSlot slot, int x, int y);           // WallCut.FULL when uncut
        }

        public int Collect<TLevel, TWall>(WorldMap world, Span<SpriteInstance> output, float originX, float originY,
            float visibleWidth, float visibleHeight, in TLevel levels, in TWall walls, out int total)
            where TLevel : struct, ILevelCut where TWall : struct, IWallCut;

   `NoLevelCut` and `NoWallCut` (engine) mean "everything visible"; the `maxLevel` overloads stay for stress runs and
   tests. `WallCut.FULL` is the engine constant and `Cutaway.FULL = WallCut.FULL`. The adapters `ViewCutLevels` and
   `CutawayWalls` (BuildingInteriors.Render) are readonly structs wrapping the classes. Port `Collect` and `CopyPatched`
   line by line: same branch order, same float expressions (`(uint)(alpha * 255f) << 24`), same `hidden` counting. The
   PNG hashes and the `cut=`, `hidden=`, `upper=` audit fields catch any drift; `collect ms` in the smoke report catches a
   slowdown.

## 3. App host API (Isopixel.Runtime)

Goal: a game is one class; the runtime owns window, Vulkan, ImGui platform, splash, frame loop, pacing, streaming, frame
statistics, captures and the smoke report. E0 keeps input on raw GLFW keys (input actions are E1), so the context
exposes the window.

    public static class GameHost
    {
        // GLFW init, Vulkan loader touch, ImGui context, window, VulkanContext, renderer, splash, loop.
        // Returns 0, or 1 when validation reported errors (as today).
        public static int Run(IGame game, HostOptions options);
    }

    public sealed record HostOptions   // parsed from the developer flags; unknown arguments are left to the game
    {
        public string Title { get; init; } = "Isopixel";
        public int2 WindowSize { get; init; } = new(1600, 900);
        public bool Validation, SmokeResize, StockImGuiPlatform, NoSplash, FixedStep, Automation;
        public VkPresentModeKHR PresentMode; public int SmokeFrames;
        public string? CapturePath; public int CaptureFrame = 120; public string? CaptureDir; public int CaptureEvery;
        public static HostOptions Parse(ReadOnlySpan<string> args, List<string> rest);
    }

    public interface IGame : IDisposable
    {
        HostSetup Configure(HostOptions options);              // sprite capacity, atlas pages: needed before the GPU
        void Load(GameContext context);                        // content, world, sim, registries; context.UseWorld(...)
        void Update(GameFrame frame);                          // input, day clock, camera, sim, scripted walks, editor, edits
        void BuildScene(GameFrame frame, SceneOutput output);  // visibility, collect, entities, models, items, view, sight
        void DrawTools(GameFrame frame);                       // ImGui windows after the host's overlay
        void WriteReport(TextWriter output);                   // lines after the smoke report (tour, motion)
    }

`GameContext` gives `Window`, `Vulkan`, `Renderer`, `Atlas`, `Masks`, `Camera` (`IsoCamera`), `Content.Path(relative)`
(`AppContext.BaseDirectory/assets/...`), `FrameStats`, `WorldStats` and `UseWorld(world, meshes, evict)`. `GameFrame`: frame
index, `DeltaSeconds` (fixed 1/120 s with `FixedStep`), period, framebuffer, content scale, seconds since world start,
`AuditFrame` (true when `frame + 1 == CaptureFrame` with a `CapturePath`). `SceneOutput`: the sprite span, `SetSpriteCount`,
`View` (the `SceneView`), the sight mask, `AuditLine` (printed by the host before the `capture:` line). Adjust the shapes to
what the port needs and record every deviation in ADR 0009.

Invariants the port must keep (each is visible in a gate):

1. **Call order inside a frame** stays today's `ClientApp.Run` order: poll, iconified wait, `BeginFrame`, splash, pacing
   and delta, day clock, camera controller, scripted walk, tour steer, `driver.Advance`, fly, snapped origin, motion trace,
   editor, edits, **streamer**, capture-dir request, sprite `Begin`, mesh stats reset, visibility, collect, entities,
   models, inventory controls, items, view, stats, audit, `SetCount`, `SetSight`, platform `NewFrame`, ImGui frame (overlay,
   panels), `EndFrame`, allocation accounting, smoke driver, captures. So `IGame.Update` ends with the editor and the edits;
   the host then runs the streamer with the snapped origin (recomputing `SnappedOrigin` is pure), the capture-dir request
   and `Begin`; `BuildScene` starts at the mesh stats reset. Today `editor.Update` and `DriveEdits` run after `Begin`; moving
   them before it is safe because they touch the world and stats, not the sprite span. Stress mode does not stream (the
   game does not call `UseWorld`).
2. **Atlas layout**: the host adds the logo first (`brutal_logo`, 4x box downscale), then the game adds its sprites in
   ordinal file order, as today. Another order changes texture pages and the capture hashes.
3. **Splash**: 2.5 s wall clock, skipped by `NoSplash` or smoke runs; the 2 s warm-up window counts from world start (the
   `runStart` reset after the splash stays).
4. **Steady allocation accounting**: same window, audit frames excluded.
5. **Smoke report** text identical, line for line (the world lines only when a world is registered).
6. Escape closes; `ImGui.GetIO().IniFilename = null`; exit code from `VulkanContext.ValidationErrorCount`.

Public surface: client types that were `internal sealed` and become runtime API are made `public` on purpose; everything
else stays internal.

## 4. Regression gate (after every phase)

Baseline: `docs/milestones/E0-baseline/README.md` (logs and capture hashes). Phase 0 adds `eng/regression.sh`, which runs
all of this and diffs against the baseline, printing PASS or the first difference:

1. `./build.sh` green; test count 245 plus the tests E0 adds.
2. `CONFIG=Release eng/run.sh --tour`: the `tour:` and `motion:` lines byte-identical to the baseline. Run it twice.
3. `eng/capture-scenarios.sh <dir>`: all seven `audit` lines byte-identical; `shasum -a 256 <dir>/*.png` equal to
   `captures.sha256`.
4. Smoke runs, each reporting `validation: on, errors 0, warnings 0` where validation is on:
   - `CONFIG=Release eng/run.sh --smoke-frames 900 --town --walk --validation`: steady allocations **0 B**;
   - `CONFIG=Release eng/run.sh --smoke-frames 600 --smoke-resize --validation`: 400 B in one frame (the resize);
   - `CONFIG=Release eng/run.sh --smoke-frames 900 --fly --no-validation`: 56 B in one frame;
   - `eng/run.sh --smoke-frames 600 --smoke-resize --validation` (Debug): validation clean; its allocations are no gate.
   Compare `collect ms`, `tick ms` and `scene build ms` with the baseline logs: within run-to-run noise (about 20 percent on
   averages); a larger change needs an explanation in the report.
5. No long dashes (`./build.sh` runs `eng/check-text.sh`).

A gate failure stops the phase: find the cause, never re-baseline to make it pass. The only allowed re-baseline is at the
end of phase 0, and only if phase 0 changed the tour numbers (it should not: a tour without key presses is already
deterministic, checked with a deterministic-streaming build).

## 5. Phases

Each phase: do the steps, run the gate, then (with the owner's consent) commit. Keep phases in separate commits so a
bisect lands on one kind of change.

### Phase 0: hermetic automation and the regression script

1. `ClientOptions`: `Automation = Tour || Scenario is not null`.
2. In automation: `PlayerInput.Update` reads no keys (Follow and Occlusion stay true, Aim and Run false, intent only from
   `Scripted`); `CameraController`, `WorldEditor`, `InventoryControls` and the `DayClock` T key do nothing; the mouse aim
   passed to `driver.Advance` is NaN (so `UpdateAim` switches off, as with no aim).
3. `WorldStreamer`: a constructor flag `unbounded` (set in automation) generates every missing chunk in one frame instead
   of stopping at the `GENERATE_BUDGET_MS` wall-clock budget.
4. `eng/regression.sh [--quick]`: section 4 as a script (quick = build, tour, scenarios). Outputs to a temporary
   directory, diffs, exits 1 on failure.
5. Gate: the tour and audit lines equal the baseline. Optional manual check: run the tour and press Shift and WASD in its
   window; the output must not change.

### Phase 1: mechanical rename

1. `git mv src/Game.X src/Isopixel.X` for Core, World, Sim, Persistence, Render (and their csproj files);
   `git mv tests/Game.Tests tests/Isopixel.Tests`; `git mv src/Game.Client samples/Sample.Character/Sample.Character` with
   `Sample.Character.csproj` (`AssemblyName` and `RootNamespace` `Sample.Character`; fix the relative `ProjectReference`,
   `Content` and `Import` paths). The old directories keep their ignored `bin/` and `obj/`: delete them once
   `git ls-files src/Game.Core` (and the others) is empty; a stale `src/Game.Core` directory breaks
   `EverySourceProjectHasALayeringRule`.
2. Namespaces: `Game.Core`, `Game.World`, `Game.Sim`, `Game.Persistence`, `Game.Render` become `Isopixel.*` in `namespace`,
   `using`, fully qualified names and XML doc crefs; `Game.Client` becomes `Sample.Character`; `Game.Tests` becomes
   `Isopixel.Tests`. Also the shader comments that name C# types.
3. Build glue: `Directory.Build.targets` (`InternalsVisibleTo Include="Isopixel.Tests"`; the property `GameDeterministic`
   becomes `IsopixelDeterministic` everywhere); the embedded shader `LogicalName` and the `ShaderLoader` prefix become
   `Isopixel.Render.Shaders.`; `Isopixel.slnx` gets folders `/src/`, `/samples/`, `/tests/`; regenerate every
   `packages.lock.json` (`dotnet restore Isopixel.slnx --force-evaluate`; lock files list project names).
4. Scripts and docs: `eng/run.sh` builds `samples/Sample.Character/Sample.Character/Sample.Character.csproj` and runs
   `samples/Sample.Character/Sample.Character/bin/$CONFIG/net10.0/Sample.Character`; comments in
   `eng/capture-scenarios.sh`, `eng/BannedSymbols.Deterministic.txt`, `.github/workflows/ci.yml`, `docs/adr/0004`; README
   build and layout sections. `docs/history/` stays untouched.
5. `ArchitectureTests`: same rules with the new names; the client leaves `src/` (samples may reference everything until
   phase 5).
6. Check: `git grep -nE 'Game\.(Core|World|Sim|Persistence|Render|Client|Tests)|GameDeterministic' -- . ':!docs/history'`
   is empty. Gate.

### Phase 2: sample content out of the engine

1. Create `samples/Sample.Character/Sample.Character.Sim/Sample.Character.Sim.csproj` (deterministic, `IsAotCompatible`);
   `git mv` `TerrainGenerator`, `DemoTown`, `ViewScenarios` (from World) and `ItemScatter` (from Sim); namespace
   `Sample.Character`. The executable references it.
2. Move sample content: `git mv assets/defs assets/test assets/models samples/Sample.Character/assets/`; `assets/brand`
   stays at the root until phase 6. Fix the `Content` globs, the generator scripts' output paths and test paths.
3. Create `tests/Sample.Character.Tests` (xunit.v3, `TieredCompilation` false like the engine tests). Move every test file
   that references a sample type; find them with
   `git grep -lwE 'DemoTown|TerrainGenerator|ViewScenarios|ItemScatter|Town' -- tests` (today at least `World/Town.cs`,
   `World/ViewScenarioTests`, `World/BuildingTests`, `World/WorldTests`, `World/StructureMapTests`, `World/ViewCutTests`,
   `World/VisionFieldTests`, `Sim/LocomotionTests`, `Sim/ItemTests`, `Render/RoomOcclusionAuditTests`,
   `Render/VisibilitySystemTests`). Split a file by test only when the engine part needs no sample fixture as it is; never
   rewrite a test to make it fit, move it whole and note it. Share `Allocations.cs` and `RepoRoot.cs` through linked
   `Compile` items. Add `Sample.Character.Tests` to `InternalsVisibleTo` and to the solution.
4. Check: the two test projects together run exactly 245 tests. Gate.

### Phase 3: game rules out of the engine simulation

1. Add `IEntityBehaviour`, `SetBehaviour` and `Seed` (2.4 item 2); move `Think` and its constants to `WandererBehaviour` in
   `Sample.Character.Sim`; the sample and every test that spawns wanderers register it (a helper such as
   `SampleSim.Create(...)` prevents forgetting it).
2. Engine test of the hook: a behaviour gets `BeforeMove`/`AfterMove` once per live non-item entity per tick, in index
   order, and a tick with behaviours allocates nothing (`Allocations` helper). Small; count it in the report.
3. Gate (wanderers only appear in the smoke runs: their tick and entity figures must match).

### Phase 4: engine contracts, still in the old assemblies

Introduce every contract of 2.4 (items 1, 3, 4, 5, 6) while the module types still live in the engine assemblies, so this
phase changes signatures only and the gate separates any maths drift from the later file moves. Order:
`IVisibilityQuery`, the hold-constant move, `SeeThroughHole`, `SightMask`, entity opacity spans, the `ChunkMeshCache`
generics last (own sub-commit). Quick gate after each step, the full gate at the end; compare `collect ms`.

### Phase 5: module assemblies

1. Create the module projects (2.1) in graph order and `git mv` their files (2.2): CharacterCamera, FogOfWar,
   BuildingInteriors, CharacterVisibility, Items, BuildingInteriors.Render, FogOfWar.Render, CharacterVisibility.Render
   (with `VisibilityPanel`), Items.Render. Namespaces `Isopixel.Modules.<Name>`; the `.Render` projects either share the
   module namespace or add `.Render`: pick one rule and write it in ADR 0008. Move `PickUp`/`Drop` into `ItemActions`.
   Headless module projects set `IsopixelDeterministic` and `IsAotCompatible`.
2. Tests move into `tests/Isopixel.Tests/Modules/<Name>/`; engine tests stay in `Core/`, `World/`, `Sim/`, `Render/`.
3. The module architecture tests of section 6.
4. Check: no engine csproj references `Isopixel.Modules.*`, and
   `git grep -n 'Isopixel.Modules' -- src/Isopixel.Core src/Isopixel.World src/Isopixel.Sim src/Isopixel.Persistence src/Isopixel.Render`
   is empty. Gate.

### Phase 6: Isopixel.Runtime and the app host

1. Create `src/Isopixel.Runtime` (engine references only; BRUTAL Glfw, ImGui, Logging, Numerics). Licence files: either an
   `Isopixel.Runtime.targets` that every executable referencing the runtime imports, or an import in
   `Directory.Build.targets` for `OutputType=Exe` projects; pick one and record it in ADR 0009.
   `git mv assets/brand src/Isopixel.Runtime/assets/brand`, copied to `<bin>/assets/brand/`.
2. Move `ImGuiPlatform`, `DebugOverlay`, `FrameStats`, `WorldStats`, `WorldStreamer`, `CameraController`, `WorldEditor`.
3. Write `GameHost`, `HostOptions`, `IGame`, `GameContext`, `GameFrame`, `SceneOutput`, `HostSetup` (section 3): the
   splash (`DrawSplash` and the logo load from `ClientApp`), the frame loop, the smoke driver and report, captures, and the
   start-up now in `Program.cs` (GLFW init, Vulkan loader touch, ImGui context).
4. Port the sample: `ClientApp` becomes `CharacterGame : IGame`; `ClientOptions` becomes `SampleOptions` with only the
   sample's flags (`--stress --stack --fly --edits --seed --entities --start-tile --spread --entity-sprites --town
   --keep-chunks --hour --day-seconds --scenario --walk --tour --zoom`); host flags go through `HostOptions.Parse`. `--tour`
   and `--scenario` set `NoSplash`, `FixedStep` and `Automation` through the host's parse path. The sample's `Program.cs`:
   parse, then `GameHost.Run(new CharacterGame(sampleOptions), hostOptions)`.
5. Gate. This is the riskiest phase for call order: compare the smoke reports field by field, not only the gated lines.

### Phase 7: tests, docs, decisions, report

1. Final `ArchitectureTests` (section 6).
2. Docs: README (status, layout, commands, test count); `docs/ARCHITECTURE.md` (assemblies = the new layout, the module
   graph, the contracts, the coupling table with E0 rows done and E1/E2 rows kept); `docs/ROADMAP.md` (E0 done, the answers
   to its open questions); ADR 0008 and ADR 0009.
3. Full gate, then the report (section 7). Stop.

## 6. Architecture tests to add

Replace the hand-written table with rules over every csproj under `src/`, `samples/` and `tests/`, classified by name and
place (`Isopixel.Modules.*` module, other `Isopixel.*` under `src/` engine, `samples/` sample, `tests/` tests):

1. Every project is classified and has an entry in the allowed-reference table (engine table as today plus Runtime;
   module table = section 2.3).
2. Engine projects reference only engine projects, following the engine table.
3. No engine project references a module or a sample; no module references a sample.
4. Module references follow the module graph, and the graph is acyclic (topological sort inside the test).
5. Headless projects (engine headless, modules without `.Render`, `Sample.Character.Sim`) reference no presentation package
   (the existing prefix list) and set `IsopixelDeterministic` (Persistence keeps its current exemption).
6. `Isopixel.Tests` references no sample project.
7. Among engine projects only Render and Runtime reference presentation packages.
8. The splash asset `src/Isopixel.Runtime/assets/brand/LOGO_BRUTAL_WHT.png` exists, and the public API of the runtime has
   no member that disables the splash other than `HostOptions.NoSplash` (a reflection test over public members).

## 7. Report: docs/milestones/E0.md

Sections: **Works** (what moved where, the API, the graph); **Measured** (the gate table: tests, tour lines, audit lines,
hashes, smoke allocations, validation, collect, tick and scene timings before and after); **Deferred** with the milestone
(`EntityKind` and item columns E1; GLFW keys in the sample and the runtime E1; the one-character shader body box and the
single sight window E2; `VisibilityTuning` still carries camera settings; `WorldStats` carries visibility fields);
**Risks**; **Questions for E1** (at least: entity definition format and where components live; tile tags against
`TileKind`; sprite manifest format; input action map ownership between Runtime and games; whether `Sample.Character.Sim`
content moves to JSON in E1). Then stop and wait for the owner's go.

## 8. Risks

| Risk | Handling |
| --- | --- |
| The host port changes the call order and shifts the tour or the captures | Invariant list in section 3; byte-identical gate; phase 6 alone in its commit |
| Atlas order changes when the logo moves to the runtime | Host adds the logo first; capture hashes catch it |
| Generic `Collect` changes float results or speed | Line-by-line port, own sub-commit, hashes plus `collect ms` |
| Behaviour calls in the tick allocate or slow it | One call per entity per tick from a cached array; allocation test; `tick ms` compared |
| Stale `bin/obj` of old project folders confuse the build or tests | Delete old folders after `git mv` (phase 1 step 1) |
| Lock files out of date fail the CI locked restore | Regenerate in every phase that adds or renames projects |
| Windows CI (glslang step unverified, no remote yet) | Unchanged by E0; noted in the report |
| The test count drifts during the split | Count after phases 2, 3, 5 and 7 against 245 plus the added tests |
| Sixteen projects are harder to navigate | The graph and the "headless vs .Render" rule make every location predictable; ADR 0008 explains it |
