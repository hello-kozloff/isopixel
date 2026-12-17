# E1 plan: data-driven content

Status: planned 2026-12-17. Branch: `e1/data-driven-content` (from `main` at ac65728).
This file is self-contained: a fresh session can execute E1 from it alone.

## 0. Read first

- Isopixel is an isometric **engine** on BRUTAL (.NET 10, Vulkan 1.3, macOS via MoltenVK), not a game. The town is a test
  sample (`samples/Sample.Character`). Docs: `README.md`, `docs/VISION.md`, `docs/ARCHITECTURE.md`, `docs/ROADMAP.md`,
  ADRs `docs/adr/0006` to `0009`. E0 report with the open questions this plan answers: `docs/milestones/E0.md`.
- E1 replaces closed enums and folder scans with **content definitions**: entity definitions, tile tags, a sprite
  manifest, schema versions, input actions. It is still a **no visible change** milestone for the sample: every phase
  ends with the regression gate (section 4) passing byte for byte against `docs/milestones/vis-baseline/`.
- Layout rules from E0 (ADR 0008) hold: engine projects never reference modules or samples; modules form the acyclic
  graph pinned by `tests/Isopixel.Tests/ArchitectureTests.cs`; headless projects (Core, World, Sim, headless modules,
  `Sample.Character.Sim`) are deterministic (banned symbols in `eng/BannedSymbols.Deterministic.txt`: no wall clock,
  `System.Random`, `Guid`, `Parallel`, LINQ) and reference no Vulkan, GLFW or ImGui.
- Conventions: Conventional Commits with the assembly as scope (`feat(sim): ...`, `refactor(runtime): ...`); **no long
  dashes** (U+2014, U+2013) in any file or commit message (`eng/check-text.sh` runs in `./build.sh`). One commit per
  phase, never squash phases together; the owner has approved committing E1 phase by phase on the branch, but never
  merge to `main` or push without asking. End commit messages with the attribution line the session gives.
- Environment: .NET SDK in `~/.dotnet` (scripts find it via `eng/dotnet-env.sh`), Vulkan and glslang from Homebrew. Run
  every `dotnet test` and app run with `</dev/null` (an open stdin hung runs before). The gate needs the display awake
  (vsync) and a window; never run two gates at once. The rtk hook rewrites `grep`, `rg` and `git status` output: use
  `/usr/bin/grep`, `git grep` or `/usr/bin/git` for raw lines; the shell is zsh, so quote globs (`--include='*.cs'`).
- `dotnet format whitespace --verify-no-changes` runs in `./build.sh`: run `dotnet format whitespace Isopixel.slnx`
  before building when you touched many files (stacked `for` loops get indented one level per loop).
- Never invent BRUTAL APIs: cite the BRUTAL source file a use is based on (`BRUTAL-Ref:` commit trailer). E1 should need
  none beyond what `Isopixel.Runtime` already calls (`GlfwWindow.GetKey`, `GetMouseButton`, `OnScroll`, `OnKey`).
- Stop at the end and write `docs/milestones/E1.md` (section 7); do not start E2.

## 1. Decisions (delegated by the owner, 2026-12-17)

The owner said "go" on the six questions of `docs/milestones/E0.md` ("Questions for E1"), which accepts the strict,
enforceable defaults below. Phase 7 records them in ADRs 0010 and 0011.

1. **Entity definitions are JSON**, `assets/defs/entities.json`, parsed by a new `Isopixel.Sim.EntityDefRegistry` with the
   same id rules as tiles and items (stable 16-bit ids, saves will store them, gaps allowed, never renumber).
   `EntityKind` disappears; `EntityStore.Kind` becomes `EntityStore.Def` (`ushort[]`).
   **Components**: the engine keeps the locomotion core as struct-of-arrays columns in `EntityStore` (position, level,
   lift, intent, run, aim, facing, animation state). Everything else becomes a **registered column**: a module or game
   calls `store.AddColumn<T>(name)` before the first `Create` and gets a `T[]` of the store's capacity, zeroed on
   `Create`. `Item` and `Amount` move to the Items module, `ThinkAt` to the sample's wander behaviour. Same memory
   layout as today (struct of arrays, slot-indexed), no dictionaries, no per-entity objects, allocation-free.
   Rejected: per-module stores keyed by `EntityId` (hash lookups in hot loops, two sources of truth for liveness).
2. **`TileKind` stays as the geometry shape** the mesher, collision and stairs need, renamed `TileShape`
   (`Floor`, `Wall`, `Stairs`; JSON key `"shape"`, the old `"kind"` is rejected). Semantics move to **tags** and
   **properties**: `"tags": ["water"]`, `"tags": ["door"]`, `"tags": ["window"]`; `"cost"` (movement cost, number >= 1,
   default 1, for E3 navigation); `"walk": false` (a floor nobody can stand on, replaces `"water": true`). Engine
   physics keeps typed fields (`Solid`, `Post`, `Transparent`, `Walk`, `Cost`): the engine never branches on a tag
   name, only games and modules do. Tags are interned per registry into a 64-bit mask (`TileRegistry.Tag("door")` gives a
   `TileTag`, `def.Has(tag)` is one AND); more than 64 distinct tags is a load error.
3. **Sprite manifest** per content root: `assets/sprites.json` lists every sprite (name, file, mask) and every model (name,
   file). **Atlas order is manifest order**, so pages and capture hashes are a function of the manifest, not of the
   file system. The sample's manifest is written in today's ordinal file order, so the hashes stay identical. A PNG in
   the folder that the manifest does not list is a test failure (not a runtime error: shipped games may carry extra files).
4. **Input actions are owned by `Isopixel.Runtime`.** A game registers named actions (buttons and 2D axes) with default
   bindings; bindings live in `assets/input.json` (schema-versioned, overridable later by a user file). The runtime reads
   GLFW, applies ImGui capture, and in automation runs every action reads neutral (hermetic, as `PlayerInput` does today).
   The tools' keys (`CameraController`, `WorldEditor`, Escape) become runtime actions in a `tools` and `host` group.
   `GameContext.Window` stops being public; an architecture test bans `Brutal.GlfwApi` outside `Isopixel.Runtime` and
   `Isopixel.Render` (the Vulkan surface needs the window).
5. **Sample content stays C#** (`DemoTown`, `ViewScenarios`, the tour waypoints) until the E8 editor can write it. Hand
   written JSON for a town would churn twice and risks the byte-identical gate for no engine gain.
6. **Behaviours are bound by name per definition.** An entity definition says `"behaviour": "wanderer"`; the game binds the
   name once with `sim.BindBehaviour("wanderer", new WandererBehaviour())`; a definition naming an unbound behaviour is an
   error when the simulation starts (`sim.Validate()`, called by `SampleSim.Create`). `IEntityBehaviour` keeps its two
   calls. Ordered systems in the tick are deferred to E5 (turn scheduler), where order starts to matter.
7. **Schema versions everywhere**: every definition file has `"schema": 1` at the root; a missing or unknown version
   and any unknown property are errors. Errors are `Isopixel.Core.ContentException` with the file, the entry (index and
   name) and the property, for example
   `tiles.json: tiles[17] 'water': unknown property 'water' (schema 1 uses "walk": false and "tags": ["water"])`.
   Parsers keep taking text (no I/O in Core, World, Sim); a `source` argument names the file in messages.
8. **Out of scope** (recorded in the report and `docs/ROADMAP.md`): textured models (`GlbReader` ignores textures and
   materials, `src/Isopixel.Core/Models/GlbReader.cs:10`; needs a texture binding in `ModelRenderer` and a new shader
   path, so it is a render feature, proposed for E7); user binding overrides and a rebinding UI (E7); hot reload (E8).

## 2. What exists today (facts the plan relies on)

| Thing | Where | Today |
| --- | --- | --- |
| Entity kinds | `src/Isopixel.Sim/EntityStore.cs` | `enum EntityKind : byte { Player, Wanderer, Item }`, column `Kind` |
| Speeds | `src/Isopixel.Sim/EntitySimulation.cs` | consts `PLAYER_SPEED = 1.5f`, `RUN_SPEED = 3.5f`, `WANDERER_SPEED = 1.5f`, `JOG_SPEED = 2.6f` (19 uses across src, samples, tests) |
| Spawn speed | `EntitySimulation.SpawnNear` | `kind == EntityKind.Player ? PLAYER_SPEED : WANDERER_SPEED` |
| Clips | `EntitySimulation` ctor | hard-coded `"person_idle"`, `"person_walk"`, optional `"person_jog"` |
| Behaviours | `EntitySimulation.SetBehaviour(EntityKind, IEntityBehaviour)` | array by kind; items rejected; `samples/.../SampleSim.cs` binds `WandererBehaviour` |
| Item columns | `EntityStore.Item`, `EntityStore.Amount`, `CreateItem` | used by `Isopixel.Modules.Items` (`ItemActions`), `Items.Render` (`ItemSpriteBuilder`) |
| Wanderer column | `EntityStore.ThinkAt` | only `samples/.../Sample.Character.Sim/WandererBehaviour.cs` |
| Kind checks in render | `EntityPose.cs:43`, `EntitySpriteBuilder.cs:50`, `ModelInstanceBuilder.cs:69`, `ItemSpriteBuilder.cs:35` | skip or select `EntityKind.Item` |
| Tile shapes | `src/Isopixel.World/TileRegistry.cs`, `TileDef.cs` | `TileKind` from `"kind"`; uses: `VisionField.cs:70-71`, `ChunkMeshCache.cs:518` (door = wall, not solid, not post), `WorldEditor.cs:58`, `EntitySimulation.cs:91-92` (`_standable` uses `!def.Water`) |
| Tile file | `samples/Sample.Character/assets/defs/tiles.json` | ids 1.., `"kind"`, `"water": true` on id 18 |
| Items, clips | `assets/defs/items.json` (`ItemRegistry`, Items module), `assets/defs/animations.json` (`Isopixel.Sim.AnimationSet`) | no schema field |
| Sprites | `CharacterGame.LoadSprites` | every `assets/test/*.png` in ordinal order (122 files), `atlas.Add` + `masks.Add` for each; `TestAtlas.cs` in tests does the same |
| Model | `CharacterGame.Load` | `assets/models/person.glb` by path |
| Raw keys | `PlayerInput`, `InventoryControls`, `DayClock` (sample); `CameraController`, `WorldEditor`, `GameHost.cs:73` Escape (runtime) | `GlfwWindow.GetKey`, `GetMouseButton`, `OnScroll`; `GameContext.Window` public |

## 3. Target design

### 3.1 Content errors and schema (Isopixel.Core)

```csharp
public sealed class ContentException(string source, string entry, string message) : FormatException(...)
// "tiles.json: tiles[17] 'water': ..."; entry "" for root-level errors.
internal helper JsonContent: RequireSchema(root, source, supported: 1), RejectUnknown(element, allowed, source, entry), typed getters.
```
Every registry (`TileRegistry`, `ItemRegistry`, `AnimationSet`, `EntityDefRegistry`, `SpriteManifest`, `InputBindings`)
gets `Parse(string json, string source)`; the old one-argument overload is removed (tests pass a source name).

### 3.2 Entity definitions (Isopixel.Sim)

`assets/defs/entities.json`, schema 1:

```json
{ "schema": 1, "entities": [
  { "id": 1, "name": "person",   "speed": 1.5, "runSpeed": 3.5, "jogFrom": 2.6, "body": "model",
    "clips": { "idle": "person_idle", "walk": "person_walk", "jog": "person_jog" } },
  { "id": 2, "name": "wanderer", "speed": 1.5, "runSpeed": 3.5, "jogFrom": 2.6, "body": "model",
    "clips": { "idle": "person_idle", "walk": "person_walk", "jog": "person_jog" }, "behaviour": "wanderer" },
  { "id": 3, "name": "item_stack", "mobile": false, "body": "none" } ] }
```

- `EntityDef(ushort Id, string Name, bool Mobile, float Speed, float RunSpeed, float JogFrom, EntityBody Body, string? Idle,
  string? Walk, string? Jog, string? Behaviour)`; `EntityBody { Model, Sprite, None }` (None: a module draws it, as Items).
  Mobile definitions need `speed` and `clips.idle`, `clips.walk`; `jog` and `runSpeed` default to walk and speed.
  Check the numbers parse to exactly the old floats (`1.5f`, `3.5f`, `2.6f`): `JsonElement.GetSingle` of `"2.6"` is the
  same `float` as the C# literal `2.6f` (both round the decimal to nearest); a unit test pins it.
- `EntityStore(int capacity)` unchanged; `Create(ushort def, x, y, level)` (speed comes from the definition at simulation
  level, see below); `Def` column replaces `Kind`. `CreateItem` leaves the engine (Items module, 3.3).
- `EntitySimulation(WorldMap, TileRegistry, EntityDefRegistry, AnimationSet, EntityStore, uint seed)`: per definition it
  resolves clip indices once (arrays by def id, like the tile lookup tables) and the speeds; `Running` uses the def's
  `RunSpeed`; the gait uses the def's `JogFrom`. Immobile definitions are skipped in `Tick` exactly where items are
  skipped today (after the Prev copies), so tick order and results are unchanged.
- `SpawnNear(ushort def, ...)`; `Store.Speed` keeps existing as the per-entity walk speed set from the def at spawn (games
  may change it per entity).
- Constants `PLAYER_SPEED`, `WANDERER_SPEED`, `RUN_SPEED`, `JOG_SPEED` are deleted; tests read speeds from a test
  definition file (`tests/.../TestDefs.cs` with the same numbers) instead.
- Render: `EntitySpriteBuilder`, `ModelInstanceBuilder`, `EntityPose` take the `EntityDefRegistry` (or a `bool[]` "drawn as
  body" per def built from it) and skip `Body == None` instead of `Kind == Item`. Sprite or model choice per def is
  only wired for `Model` in the sample (one model today); `Sprite` keeps the current sprite path.
- The sample resolves names once at load: `defs.IdOf("person")`, never numbers in code.

### 3.3 Registered columns

```csharp
public T[] EntityStore.AddColumn<T>(string name) where T : unmanaged;   // throws after the first Create or on a duplicate name
```
`Create` clears every registered column at the slot: the store keeps the columns in an `Array[]` and calls
`Array.Clear(column, index, 1)`, which does not allocate. Items module:
`ItemColumns.Register(store)` returns `ItemColumns { ushort[] Item; int[] Amount; ushort Def }` and owns
`CreateItem`; `ItemActions` and `ItemSpriteBuilder` take `ItemColumns` and select by `Def[i] == columns.Def`.
The sample's `WandererBehaviour` registers `ThinkAt` (`long[]`) in its constructor (it receives the store).
Determinism check: registration order and clearing happen before the tick; values identical to the old fixed columns.

### 3.4 Tiles: shape, tags, properties (Isopixel.World)

- `TileKind` renamed `TileShape`; JSON `"shape"`; `"kind"` and `"water"` rejected with a message naming the replacement.
- New fields: `Walk` (default true; false makes a floor or stairs cell not standable: `EntitySimulation._standable`
  becomes `!Solid && Walk && Shape is Floor or Stairs`), `Cost` (float, default 1, >= 1), `Tags` (`ulong` mask).
- `TileRegistry.Tag(string name)` returns `TileTag` (a bit) or throws; `TileRegistry.TryTag`; `TileDef.Has(TileTag)`.
- Validation: tag `door` and `window` only on walls; `window` requires `transparent`; `opening` still walls only.
- `ChunkMeshCache.cs:518` uses the `door` tag instead of "wall, not solid, not post". In the sample only `wall_door`
  matches both rules today; a test asserts the tag set equals the old derived set for `tiles.json`, so the mesh is
  unchanged. `ChunkMeshCache` gets the tag from the registry it already receives.
- `tiles.json`: add `"schema": 1`, rename `"kind"` to `"shape"`, id 18 water becomes `"walk": false, "tags": ["water"]`,
  doors `"tags": ["door"]`, windows `"tags": ["window"]`.

### 3.5 Sprite manifest (Isopixel.Core parse, Isopixel.Runtime load)

`assets/sprites.json`, schema 1:
```json
{ "schema": 1,
  "sprites": [ { "name": "block_brick", "file": "test/block_brick.png" }, ... ],
  "models":  [ { "name": "person", "file": "models/person.glb" } ] }
```
- `"mask"` (default true) controls `SpriteMasks.Add`; today every sprite gets a mask, so the sample lists none.
- `Isopixel.Core.Atlas.SpriteManifest.Parse(json, source)` (pure); `Isopixel.Runtime.ContentLoader.LoadSprites(GameContext,
  string manifest)` reads files in manifest order and calls `atlas.Add` and `masks.Add`; missing file or duplicate name is
  a `ContentException`. `ContentLoader.ModelPath(name)` resolves model files.
- Generate the sample manifest from `ls assets/test/*.png` in **ordinal** order (`StringComparer.Ordinal`, as
  `Directory.GetFiles(...).Order(StringComparer.Ordinal)` did; check `LC_ALL=C ls` matches). The capture hashes prove it.
- Tests: `tests/Sample.Character.Tests/Render/TestAtlas.cs` loads through the manifest too; a test lists
  `assets/test/*.png` and asserts each appears in the manifest exactly once and every manifest file exists.

### 3.6 Input actions (Isopixel.Runtime)

```csharp
public sealed class InputMap
{
    public InputButton Button(string name);             // registered at Load, before the first frame
    public InputAxis2 Axis(string name);                // four directions
    // per frame (runtime): Update() reads GLFW once; neutral when ImGui wants the keyboard or in automation runs
}
public readonly struct InputButton { bool Down; bool Pressed /* edge this frame */; }
```
- `assets/input.json`, schema 1: `{ "schema": 1, "actions": { "move": { "axis": { "up": ["W","Up"], "down": ["S","Down"],
  "left": ["A","Left"], "right": ["D","Right"] } }, "run": ["LeftShift","RightShift"], "aim": ["Space"], "follow": ["F"],
  "occlusion": ["O"], "time": ["T"], "grab": ["G"], "drop": ["H"], "slot": { "axis1": { "prev": ["Comma"], "next": ["Period"] } } } }`.
  Key names are the `GlfwKey` enum member names (parsed with `Enum.TryParse<GlfwKey>`, ignore case off); an unknown key
  or an action without a binding is a `ContentException`. Mouse buttons: `"MouseLeft"`, `"MouseRight"`, `"MouseMiddle"`.
- Runtime actions (`tools.pan`, `tools.drag`, `tools.paint`, `tools.erase`, `tools.cycle`, `tools.brush1..9`,
  `tools.lamp`, `tools.bracket`, `host.quit`) have built-in defaults equal to today's keys, so a game that ships no
  binding for them still has the tools. Scroll stays an event the runtime turns into `InputMap.Scroll` steps.
- `PlayerInput`, `InventoryControls`, `DayClock` read actions; their automation rules stay exactly as they are (the
  tour and scenarios must not change by a frame). Edge detection moves into `InputButton.Pressed` and must match the
  old "down now, not down last frame, ImGui not capturing" logic.
- `GameContext.Window` becomes internal; `GameContext.Input` (the `InputMap`) is public. Splash, Escape and the ImGui
  platform glue (`ImGuiPlatform.cs`) stay in the runtime and may keep raw GLFW.
- Architecture test: no `using Brutal.GlfwApi` (and no `GlfwKey`) in any project except `Isopixel.Runtime` and
  `Isopixel.Render`; the sample references no GLFW type.

## 4. Regression gate (after every phase)

`eng/regression.sh` (full) diffs against `docs/milestones/vis-baseline/`: `./build.sh` green (0 warnings, text rules,
whitespace) with at least 272 tests and none failing; two `--tour` runs byte-identical (6253 frames); every `audit`
line and every capture PNG hash identical; Release smoke allocations equal (0 B for `--town --walk`, 400 B in one frame
for resize, 56 B in one frame for `--fly`); validation errors and warnings 0. `eng/regression.sh --quick` (build, tour,
captures) is enough between small steps; run the full one at the end of each phase. **Never re-baseline to pass.** A
difference means behaviour changed: find it. Leave the test floor (`MIN_TESTS`) at 272 and report the
real count.

In phases 6 and 7 also check every key by hand in `eng/run.sh --town` (walk, run, aim, F, O, T, G/H, comma/period, tile
brush 1..9, Q/E, brackets, right-click paint, Shift erase, L lamp, scroll zoom, drag pan, Escape); earlier phases do
not touch input code.

## 5. Phases

Each phase: implement, `dotnet format whitespace`, gate, commit (`<type>(<scope>): ...`), next phase.

### Phase 0: branch, schema and content errors

- `git switch -c e1/data-driven-content` from `main`.
- `ContentException` and `JsonContent` helpers (3.1) in Core. `TileRegistry`, `ItemRegistry`, `AnimationSet` take a
  `source`, require `"schema": 1`, reject unknown properties. Add `"schema": 1` to the three JSON files (no other change).
- Tests: per registry, missing schema, schema 2, unknown property, and a message that contains file, index, name.
- Commit `feat(core): schema versions and content errors for definition files`.

### Phase 1: tile shape, tags and properties

- 3.4 in full. Update `VisionField`, `ChunkMeshCache`, `WorldEditor`, `EntitySimulation`, `TileDef`, tests.
- Tests: tag interning, 65th tag fails, door and window rules, `walk: false` not standable, `cost` range, `"kind"` and
  `"water"` rejected with the hint, door tag set equals the old derived set on the sample's `tiles.json`.
- Commit `feat(world): tile shapes, tags and movement cost`.

### Phase 2: sprite manifest

- 3.5 in full; `CharacterGame.LoadSprites` and the model path go through `ContentLoader`; `TestAtlas` too.
- Gate: capture hashes are the proof of identical atlas order.
- Commit `feat(runtime): sprite manifest decides atlas order`.

### Phase 3: entity definitions

- 3.2 in full: `EntityDefRegistry`, `entities.json`, `EntityStore.Def`, simulation and render changes, delete
  `EntityKind` and the speed constants, update all callers (about 80 lines in tests, see `git grep -n 'EntityKind\.'`).
- `Item` entities still use the fixed `Item`/`Amount` columns in this phase (def `item_stack`, `Body.None`).
- Tests: parse rules, defaults, exact floats, unknown clip name fails at simulation construction with the def name,
  immobile defs never move, spawn speed from def.
- Commit `feat(sim): entity definitions replace EntityKind`.

### Phase 4: registered columns

- 3.3: `AddColumn<T>`, `ItemColumns` in the Items module (with `CreateItem`), `ThinkAt` into `WandererBehaviour`; delete
  `EntityStore.Item`, `Amount`, `ThinkAt`, `CreateItem`.
- Tests: columns zeroed on create and on slot reuse, registration after first create throws, duplicate name throws,
  zero allocations for create and destroy with columns (existing allocation test pattern in `EntityTests`).
- Commit `refactor(sim): game and module columns registered on the entity store`.

### Phase 5: behaviours by name

- 6 of section 1: `BindBehaviour(string, IEntityBehaviour)`, `Validate()`, behaviour array by def id; delete
  `SetBehaviour(EntityKind, ...)`. `SampleSim.Create` binds and validates.
- Tests: rewrite `EntityBehaviourTests` for names; unbound name fails with def and file; binding an immobile def's
  behaviour is an error (as items today).
- Commit `feat(sim): behaviours bound by name in entity definitions`.

### Phase 6: input actions

- 3.6 in full; port `PlayerInput`, `InventoryControls`, `DayClock`, `CameraController`, `WorldEditor`, Escape.
- Tests (headless): binding parse rules, unknown key, edge detection on a fake key source (`InputMap` reads keys through
  an internal `IKeySource` so tests drive it without a window), automation gives neutral values, architecture test for
  GLFW outside Runtime and Render.
- Interactive check of every key (section 4) plus the gate.
- Commit `feat(runtime): input actions with bindings from content`.

### Phase 7: docs, decisions, report

- ADR `0010-content-definitions.md` (decisions 1, 2, 3, 5, 6, 7) and `0011-input-actions.md` (decision 4).
- `docs/ARCHITECTURE.md`: coupling list (E1 rows done), content files table; `docs/ROADMAP.md`: E1 done, textured models
  moved to E7 with the reason; `README.md` content section (file list, schema rule).
- `docs/milestones/E1.md` (section 7), then stop.
- Commit `docs: E1 decisions, architecture and report`.

## 6. Architecture tests to add

- No project except `Isopixel.Runtime` and `Isopixel.Render` uses `Brutal.GlfwApi` (scan `*.cs` for the namespace).
- No `EntityKind` or `TileKind` type anywhere (guards against a revert).
- Every `*.json` under `samples/*/assets/defs` and `sprites.json`, `input.json` has `"schema"` (parse them all in a
  test through their registries).
- `Directory.GetFiles` is not used under `samples/` and `src/` for content (the manifest is the only list).

## 7. Report: docs/milestones/E1.md

Same shape as `docs/milestones/E0.md`: what works (per phase), measured (gate output, test count, allocation table,
any timing change in load), deferred (textured models, user bindings, content as data for the town), risks, and
**Questions for E2** (N viewers and factions, see-through holes in a storage buffer, camera modes, the rotation
decision). Work stops there until the owner says go.

## 8. Risks

- **Float parse of speeds**: a different `float` from JSON than from the C# literal changes the tour. Pinned by a unit
  test in phase 3 before touching the simulation.
- **Atlas order**: any difference between the manifest order and the old ordinal scan changes pages and hashes. Generate
  the manifest with a script, not by hand, and keep the old scan in a test that compares the two lists.
- **Edge detection in input**: `Pressed` must fire on the same frame as the old `down && !wasDown && !WantCapture`; the
  old code updated `wasDown` even while ImGui captured. Copy that exactly.
- **Tick order with immobile defs**: items are skipped after the Prev copies today; keep the skip at the same place or
  interpolation of item positions changes (they never move, but `PrevHeight` does get written).
- **Column clearing cost**: `Array.Clear` per registered column on every `Create`; with 2 to 5 columns this is noise, but
  measure `--fly` once (streaming spawns nothing today, so expect no change).
- **Test churn**: about 80 call sites change in phase 3; do it with a mechanical replace (`EntityKind.Player` to
  `TestDefs.Person`, `EntityKind.Wanderer` to `TestDefs.Wanderer`), then fix the rest by hand.
