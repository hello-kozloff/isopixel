# 0008: Engine, modules and samples as separate assemblies

Status: accepted (2026-12-12)

## Context

The prototype (M0 to M7.7) grew one test scene into the code: `Game.*` assemblies, the demo town inside the world
assembly, the wander AI inside the simulation tick, character visibility inside the renderer and a 571-line client that
wired everything by hand. Isopixel is an engine ([ADR 0006](0006-engine-not-game.md)), so genre code has to sit outside the
core, and the rule has to be checked by the compiler, not by convention. The owner delegated the layout questions of E0
("the way an engine architect at a large studio would"); the resulting layout is described in [architecture](../overview/architecture.md).

## Decision

**Assemblies.** Root namespace `Isopixel`. Three kinds of projects, classified by name and place:

| Kind | Projects | May reference |
| --- | --- | --- |
| engine | `Isopixel.Core`, `.World`, `.Sim`, `.Persistence`, `.Render`, `.Runtime` under `src/` | engine projects below it |
| module | `Isopixel.Modules.*` under `src/` | the engine and the modules before it in the module graph |
| sample | everything under `samples/` | engine, modules, its own projects |

**Modules are assemblies**, so "the engine never references a module" is a compiler fact. A module with headless logic
and GPU or ImGui code is split in two: `Isopixel.Modules.X` (headless, deterministic bans on, AOT compatible) and
`Isopixel.Modules.X.Render` (may use Vulkan, GLFW, ImGui). **Both halves share the namespace `Isopixel.Modules.X`**: a
game adds one `using` per module, and the split stays an assembly concern.

**Module graph** (acyclic, pinned by `ArchitectureTests`):

    CharacterCamera            -> (engine)
    FogOfWar                   -> (engine)
    BuildingInteriors          -> (engine)                  uses IVisibilityQuery, not VisionField
    CharacterVisibility        -> FogOfWar, BuildingInteriors
    Items                      -> (engine)
    BuildingInteriors.Render   -> BuildingInteriors
    FogOfWar.Render            -> FogOfWar, BuildingInteriors, CharacterVisibility
    CharacterVisibility.Render -> CharacterVisibility, BuildingInteriors, BuildingInteriors.Render, FogOfWar, FogOfWar.Render
    Items.Render               -> Items

The graph and the table in the plan (section 2.1) are the upper bound; each project lists the minimum it compiles with
(today `CharacterVisibility.Render` needs no `BuildingInteriors.Render` and `Items.Render` needs no `Items`). **Modules set
`DisableTransitiveProjectReferences`**: without it the SDK passes references through, a module compiles against
projects it never names, and "the minimum that compiles" is not the real dependency set. With it every module lists
exactly what it uses, and the architecture tests read the true graph.

**Engine contracts instead of module types (dependency inversion, same maths).** Where the engine used module types it
now owns a small neutral contract and the module implements it:

- `Isopixel.World.IVisibilityQuery` (`Enabled`, `Level`, `CanSee`), implemented by `VisionField`; `Cutaway` and
  `ViewCut` take it.
- `Isopixel.Sim.IEntityBehaviour` (`BeforeMove`, `AfterMove`) registered per kind with `EntitySimulation.SetBehaviour`,
  called at the exact places of the old wander checks; the wander AI is the sample's `WandererBehaviour`.
- `Isopixel.Render.SeeThroughHole` (what `PlayerOccluder` was, without its factory; `SceneView.Hole`),
  `SightMask` (`readonly ref struct`, `SIDE = 192`; `SpriteRenderer.SetSight`/`ClearSight`), opacity spans for the
  entity, model and item builders (`ReadOnlySpan<float> opacities`, empty = opaque).
- `ILevelCut` and `IWallCut` with `NoLevelCut`/`NoWallCut`: `ChunkMeshCache.Collect<TLevel, TWall>` is generic over
  struct implementations, so the JIT specialises it (no interface dispatch, no boxing). The adapters `ViewCutLevels` and
  `CutawayWalls` live in `BuildingInteriors.Render`.
- **`WallCut.FULL` lives in `Isopixel.World`**, not in Render as the plan proposed: the headless `Cutaway` aliases it
  (`Cutaway.FULL = WallCut.FULL`) and a headless module may not reference Render.

**Samples live in this repository** under `samples/` and are split like modules: `Sample.Character.Sim` (deterministic
rules and content generation: `TerrainGenerator`, `DemoTown`, `ViewScenarios`, `ItemScatter`, `WandererBehaviour`) and
`Sample.Character` (the executable). Sample content is in `samples/Sample.Character/assets/`, copied to `<bin>/assets/`.

**Tests.** `tests/Isopixel.Tests` covers engine and modules and may not reference a sample; tests of module types sit in
`tests/Isopixel.Tests/Modules/<Name>/`. `tests/Sample.Character.Tests` holds every test that needs sample content.
Test files moved whole where every test in them needed the sample (including `PresentationTests` and the `TestAtlas`
helper); the three wanderer tests were split out of `EntityTests` into `WandererTests`.

**Architecture tests** (`tests/Isopixel.Tests/ArchitectureTests.cs`) read every csproj under `src/`, `samples/` and
`tests/`: every project is classified and has a reference rule; engine references only engine; no engine or module
reference to a sample; the module graph is acyclic (Kahn's algorithm in the test); headless projects use no presentation
package and set `IsopixelDeterministic` (Persistence keeps its exemption); `Isopixel.Tests` references no sample; among
engine projects only Render and Runtime use presentation packages; the runtime owns the splash ([ADR 0009](0009-app-host-and-splash.md)).

## Consequences

- 15 projects in `src/` instead of 5 (6 engine, 9 module). The "headless vs `.Render`" rule and the graph make every location predictable.
- A new feature that only some genres need starts as a module; the engine grows a contract only when a second consumer
  or the dependency direction needs one.
- The contracts are still shaped by one character: `SeeThroughHole` carries one body box and the shader holds one hole and
  one sight window (E2 makes holes and viewers data). `EntityKind` and the item columns of `EntityStore` stay closed
  until E1.
- Every gate stayed byte-identical through the split (tour, motion, audit lines, capture hashes, Release allocations):
  see the E0 entry in the [roadmap](../roadmap.md).
