# 0010: Content definitions: entity definitions, registered columns, tile shapes and tags, sprite manifest, schema versions

Status: accepted (2026-12-17, decisions delegated by the owner after the E0 report; implemented in E1)

## Context

After E0 the engine still had closed kinds and folder scans: `EntityKind { Player, Wanderer, Item }` chose speeds, clips
and item rules inside `EntitySimulation`; `EntityStore` carried item and wanderer columns; `TileKind` mixed geometry with
meaning (a door was "a wall that is neither solid nor a post", water was a flag); the sample loaded every PNG of a folder,
so atlas pages depended on the file system; no definition file had a version. The questions are in
[the E0 report](../milestones/E0.md) ("Questions for E1"); the owner accepted the strict, enforceable defaults.

## Decision

**Schema and errors.** Every definition file has `"schema": 1` at the root. A missing or other version and any unknown
property are errors. Errors are `Isopixel.Core.Content.ContentException` (a `FormatException`) naming the file, the entry
(index and name) and the problem, for example
`tiles.json: tiles[17] 'water': unknown property 'water' (schema 1 uses "walk": false and "tags": ["water"])`.
Parsers take text and a source name (no I/O in Core, World, Sim); `JsonContent` holds the shared rules and typed getters.

**Entity definitions** (decision 1). `assets/defs/entities.json`, parsed by `Isopixel.Sim.EntityDefRegistry` with the
tile and item id rules (stable 16-bit ids, gaps allowed, never renumber). A definition has a `body` (`model`, `sprite`,
`none`: a module draws it), `mobile` (default true), and for mobile ones `speed`, `runSpeed` (default speed),
`jogFrom` (needed with a jog clip), `clips { idle, walk, jog? }` and an optional `behaviour` name. `EntityKind` is gone;
`EntityStore.Def` (`ushort[]`) holds the definition of each slot. The simulation resolves clips and speeds per definition
once (arrays by definition id); an unknown clip fails at construction with the definition's name. Immobile definitions are
skipped in `Tick` where items were (after the previous-position copies), so tick order is unchanged. The speed constants
are gone; `SpawnNear(def, ...)` sets `Store.Speed` from the definition and games may change it per entity.

**Registered columns** (decision 1). The engine keeps the locomotion core as struct-of-arrays columns. Everything else is a
column a module or game registers before the first `Create`: `T[] EntityStore.AddColumn<T>(name)` (unmanaged `T`, the
store's capacity, zeroed by `Create` with `Array.Clear` on the slot, no allocation; registering late or twice throws).
`ItemColumns` (Items module) owns the item stack definition, the item and amount columns and `CreateItem`; the sample's
`WandererBehaviour` owns its think column. Rejected: per-module stores keyed by `EntityId` (hash lookups in hot loops, two
sources of truth for liveness).

**Tile shapes, tags and properties** (decision 2). `TileKind` became `TileShape` (`Floor`, `Wall`, `Stairs`; JSON
`"shape"`), the geometry the mesher, collision and stairs need. Meaning moved to tags (`"tags": ["door"]`, interned per
registry into a 64-bit mask: `TileRegistry.Tag(name)` gives a `TileTag`, `TileDef.Has(tag)` is one AND; a 65th distinct tag is
a load error) and typed properties: `walk` (default true; false is a floor nobody stands on), `cost` (movement cost,
at least 1, for E3). The engine branches on typed fields only, except the mesher's door outline, which reads the `door` tag
(`door` and `window` are validated: walls only, `window` needs `transparent`). The old `"kind"` and `"water"` are
rejected with the replacement named.

**Sprite manifest** (decision 3). `assets/sprites.json` lists every sprite (`name`, `file`, `mask` default true) and every
model. Atlas order is manifest order: pages and capture hashes are a function of the manifest. `SpriteManifest` (Core)
parses it; `ContentLoader.LoadSprites` and `ContentLoader.ModelPath` (Runtime) load through it. A PNG of the folder that the
manifest does not list is a test failure, not a runtime error (shipped games may carry extra files).

**Sample content stays C#** (decision 5): `DemoTown`, `ViewScenarios` and the tour, until the E8 editor writes them.

**Behaviours by name** (decision 6). A definition names its rules (`"behaviour": "wanderer"`); the game binds the name once
(`sim.BindBehaviour("wanderer", behaviour)`); `sim.Validate()` fails with the definition and file when a named behaviour is
unbound (`SampleSim.Create` calls it). `IEntityBehaviour` keeps its two calls. Ordered systems wait for E5.

Deviations from the plan's sketch (docs/plans/E1-data-driven-content.md, section 3):

- `JsonContent` is public (World, Sim, modules and Runtime use it), and the file name is `ContentException.File`
  (`Exception.Source` exists).
- `body` is required; `jogFrom` is required with a jog clip and infinite without one (the jog clip then equals walk).
- `EntityStore.Create(def, x, y, level)` leaves `Speed` at 0: `SpawnNear` sets it. `WaypointWalker.Steer` takes the
  walker's speed instead of a default constant.
- `ItemColumns.Register(store, def)` takes the stack definition; `Isopixel.Modules.Items.Render` now references
  `Isopixel.Modules.Items` (allowed by the module graph).
- The section 6 checks are text scans of the sources (`SourceRulesTests`) and one test that parses every shipped content file.

## Consequences

- A new kind of entity, tile meaning or sprite is a content change; a new game rule is a column plus a named behaviour.
- Saves (E6) can store definition ids and tile ids; schema versions give migrations a hook.
- The engine's tile semantics are only the typed fields, so a game's tags never reach the renderer except `door`.
- Textured models are not in E1 (`GlbReader` ignores textures and materials): a render feature, proposed for E7.
- Every gate stayed byte-identical through E1: the speeds parse to the same floats (pinned by a test) and the manifest is
  written in the old ordinal file order (a test compares the two lists).
