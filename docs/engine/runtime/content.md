# Content definitions and loading

Tiles, entities, animations, items, sprites, models, input bindings and the builder palette are JSON files with a
schema version and stable ids. Parsing is pure and lives next to the types it produces; file access lives in the runtime
and in the game.

## What it is

A content root is the `assets` directory next to the executable. It holds:

| File | Parsed by | Assembly |
| --- | --- | --- |
| `sprites.json` (sprites and models) | `SpriteManifest` | `Isopixel.Core` (`Atlas`) |
| `defs/tiles.json` | `TileRegistry` | `Isopixel.World` |
| `defs/entities.json` | `EntityDefRegistry` | `Isopixel.Sim` |
| `defs/animations.json` | `AnimationSet` | `Isopixel.Sim` |
| `defs/items.json` | `ItemRegistry` | `Isopixel.Modules.Items` |
| `defs/palette.json` | `TilePalette` | `Isopixel.Runtime` |
| `input.json`, `builder-input.json` | `InputBindings` | `Isopixel.Runtime` |

The shared rules are `JsonContent` and `ContentException` in `Isopixel.Core.Content`. The runtime adds `ContentLoader`,
which does the I/O for the manifest and the input bindings.

## Why it exists

Before E1 the engine could not describe a different game without editing its code: a closed `EntityKind` enum, a
`TileKind` that mixed geometry with meaning, content discovered by scanning folders (so atlas pages, and therefore
screenshot hashes, depended on the file system) and no format versions
([ADR 0010](../../adr/0010-content-definitions.md)). Saves need ids that survive content edits, and authors need errors
that point at the line that is wrong rather than a crash three systems later.

## Abstractions

| Type | Responsibility |
| --- | --- |
| `JsonContent` | `SCHEMA` = 1, parse, root and object checks, typed getters that name file, entry and property |
| `ContentException : FormatException` | `File`, `Entry` and a message of the form `file: entry: problem` |
| `SpriteManifest`, `SpriteEntry`, `ModelEntry` | The only list of what is loaded, in atlas order |
| `ContentLoader` | `LoadSprites`, `LoadInput`, `ModelPath`; defaults `MANIFEST` and `INPUT` |
| `TileRegistry`, `EntityDefRegistry`, `AnimationSet`, `ItemRegistry` | Immutable tables built from text |
| `EntityStore.AddColumn<T>` | Game or module data per entity, next to the engine's arrays |

Every parser has the shape `Parse(string json, string source, ...)`: it takes text plus a name to use in errors and does
no I/O. That keeps Core, World and Sim free of file access (they are the deterministic assemblies) and lets tests feed
strings.

## How it works

### Load flow

```mermaid
flowchart LR
    G[IGame.Load] --> M[ContentLoader.LoadSprites]
    M --> P[SpriteManifest.Parse] --> A[decode PNG, SpriteAtlas.Add, SpriteMasks.Add]
    G --> I[ContentLoader.LoadInput] --> B[InputBindings.Parse, InputMap.Use]
    G --> R[game reads defs/*.json] --> T[registry Parse]
    T --> S[simulation: resolve clips, bind behaviours, Validate]
```

`LoadSprites` reads the manifest and, for each entry in order, checks that the file exists, decodes the PNG, packs it
into the atlas and, unless `"mask": false`, records an opacity mask. A missing manifest or file is a `ContentException`
naming the entry. `LoadInput` parses the bindings and hands them to `GameContext.Input`; call it before registering
actions. The definition files are read by the game itself with `File.ReadAllText` on `GameContext.ContentPath(...)` and
passed to the parsers.

### Common rules

- The root is an object with `"schema": 1`. A missing or different version is an error naming the supported one.
- Unknown properties are errors at the root and in every entry. A typo therefore fails instead of silently applying a
  default.
- Duplicate names are errors. Malformed JSON becomes a `ContentException` naming the file.
- Errors read like `tiles.json: tiles[17] 'water': unknown property 'water'`.
- There is no partial load and no fallback: the exception propagates out of `Load`.

### Stable ids

Tiles, entities and items share one scheme: an entry's `id` is explicit, or the previous entry's id plus one (the first
gets 1). Valid ids are 1 to 65534, gaps are allowed, duplicates are errors and 0 means empty or none. Once saves or maps
refer to an id it must never be renumbered or reused. Animation clips have no ids; they are referenced by name. Saved
maps store tiles by name (see [persistence](../persistence.md)).

### Sprite manifest

```json
{ "schema": 1,
  "sprites": [ { "name": "grass", "file": "sprites/grass.png", "mask": true } ],
  "models": [ { "name": "person", "file": "models/person.glb" } ] }
```

`models` is optional and `mask` defaults to true. Atlas order is manifest order, so atlas pages, and every capture, are
a function of this file. When E1 introduced the manifest it was generated in the old ordinal folder order so that
capture hashes did not change; a test pins that order. A sprite name a definition refers to but the manifest does not
list surfaces as `KeyNotFoundException` from `SpriteAtlas.Get` when the game resolves it.

### Tiles

Properties: `id`, `name`, `sprite` (default: name), `offsetY`, `layer` (0..15), `shape` (`floor`, `wall`, `stairs`),
`solid`, `walk` (default true), `cost` (finite, at least 1), `tags`, `post`, `transparent`, `spriteWest`,
`spriteCorner`, `spritePost`, `climb` (`+x`, `-x`, `+y`, `-y`), `step`, `steps` (1..8) and `opening`
(`left`, `right`, `bottom`, `top`).

- Geometry is `shape`; meaning is data. The old `water` and `kind` properties are rejected with a hint.
- A wall needs `spriteWest`; corner and post sprites and `opening` are for walls only; stairs need `climb`.
- Tags are interned per registry into bits of a 64-bit mask (`MAX_TAGS` = 64), so `TileDef.Has(tag)` is one AND.
  Code obtains a `TileTag` by name with `Tag` or `TryTag`.
- The tag `door` is allowed on walls only and `window` on transparent walls only. `door` is one place where engine
  behaviour depends on a tag name.
- `opening` needs `0 <= left < right <= 1` and `0 <= bottom < top <= 255`.

How tiles are used is covered in [world](../world.md) and
[chunk meshing](../render/chunk-meshing-and-wall-cut.md).

### Entities and animations

An entity definition needs `body`: `model` (skinned 3D), `sprite` (animated sprites) or `none` (the engine's builders
skip it and a module draws it, as with item stacks). `mobile` defaults to true. An immobile definition may not have
`speed`, `runSpeed`, `jogFrom`, `clips` or `behaviour`. A mobile one needs `speed` and `clips` with `idle` and `walk`;
`runSpeed` defaults to `speed`; a `jog` clip needs `jogFrom`, and without one jog plays the walk clip.

An animation clip has `name`, `fps` in (0, tick rate], `frames` (sprite names), optional `modelClip` and `refSpeed`.
Frame timing is converted to whole simulation ticks, `max(1, round(tickRate / fps))`, so animation state is
deterministic. Clip names used by definitions are resolved when the simulation is constructed; an unknown clip is a
`ContentException` naming the definition.

A `behaviour` name is bound by the game with `EntitySimulation.BindBehaviour` before spawning, and `Validate()` fails
for any unbound name. The sample does this in `SampleSim.Create`. See [sim](../sim.md).

### Items

`id`, `name`, `sprite` (default: name) and `stack` (1..999, default 1). See [items](../../modules/items.md).

### Game data on entities

`EntityStore.AddColumn<T>(name)` adds an unmanaged per-entity column that grows and compacts with the store. It must be
registered before the first entity is created, and names are unique; the probe lists and edits columns by name.

### Palette and input

The palette is `{"schema":1,"groups":[{"name","tiles":[tile names]}]}`; see [editor and menu](editor-and-menu.md). The
input format is in [input](input.md).

### Asset copying

Content reaches the output directory through MSBuild. The sample project includes
`../assets/**/*.{glb,json,png}` with a link under `assets/` and `PreserveNewest`; the runtime project copies its own
`assets/brand/*.png` (the splash logo) the same way. `Directory.Build.targets` imports
`eng/ThirdPartyNotices.targets` for non-test executables, which copies package licences and the BRUTAL notice.

## Why this approach

**JSON with a strict reader.** Chosen: `System.Text.Json` documents walked by hand, every property checked. Rejected in
ADR 0010: loose parsing. Strictness costs a list of allowed properties per type that must be kept up to date.

**Parsers next to their types.** One central content assembly would have to reference World, Sim and modules. Instead
each assembly parses its own definitions and only the two shared primitives sit in Core. The cost is that no single
place lists every format; the table above is that list.

**Explicit manifest instead of folder scans.** Determinism of atlas pages matters because capture hashes are a
regression gate. The cost: adding a sprite means adding a line. An unlisted PNG is reported by a test, not at run time,
because shipped games may carry extra files.

**Columns on the entity store for module data.** ADR 0010 rejected per-module stores keyed by `EntityId`. Columns keep
data dense and moved together with the entity.

**Game content still in C#.** The demo town, view scenarios and tour stay as code until an editor can produce them (E8).

**Floats read as written.** `GetSingle` rounds the decimal to the nearest float, as a C# literal does. Moving speeds
from code to JSON had to keep the simulation bit-identical, so a test pins values such as 2.6.

## Invariants, limits and known debts

- Never renumber or reuse ids once content has been saved.
- Atlas capacity is fixed by `HostSetup`; a full atlas throws with the sprite name.
- At most 64 distinct tile tags per file.
- No hot reload of definitions or sprites (planned with tools, E8).
- Content errors are exceptions at load. A shipped game may want a friendlier screen (game UI, E7).
- `GlbReader` ignores glTF textures and materials; textured models were moved from E1 to E7.
- The `door` tag special case could become a typed `opening` kind.
- There is one schema version and no migration code for content.

## Tests and verification

- `ContentSchemaTests`: every shipped JSON file declares schema 1 and parses; a definition file with no parser fails.
- `SpriteManifestTests`: manifest parsing and the sample's atlas order.
- `SourceRulesTests`: content is not found by scanning folders (`ContentIsNotFoundByScanningFolders`), the closed kind
  enums stay removed, only Runtime and Render use GLFW.
- `InputMapTests` and `TilePaletteTests` cover the runtime parsers.

## Code map

| File | Contents |
| --- | --- |
| `src/Isopixel.Core/Content/JsonContent.cs`, `ContentException.cs` | Shared rules and error type |
| `src/Isopixel.Core/Atlas/SpriteManifest.cs` | Sprite and model manifest |
| `src/Isopixel.Runtime/ContentLoader.cs` | Sprite and input loading |
| `src/Isopixel.World/TileRegistry.cs`, `TileDef.cs` | Tiles |
| `src/Isopixel.Sim/EntityDefRegistry.cs`, `AnimationSet.cs` | Entities and clips |
| `src/Isopixel.Modules.Items/ItemRegistry.cs` | Items |
| `src/Isopixel.Runtime/TilePalette.cs`, `Input/InputBindings.cs` | Palette and bindings |
| `samples/Sample.Character/assets/` | A complete content root |

Related: [input](input.md), [editor and menu](editor-and-menu.md), [runtime](README.md), [world](../world.md),
[sim](../sim.md), [ADR 0010](../../adr/0010-content-definitions.md).
