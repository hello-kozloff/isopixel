# Persistence (Isopixel.Persistence)

Map files: snapshots of edited chunks written to a compact `.ipxmap` file and laid back over a terrain generator on load.
It saves the world's cells and lamps. It does not yet save entities or any module state.

## What it is

`Isopixel.Persistence` (`src/Isopixel.Persistence/`) is an engine assembly with one source file, `WorldSave.cs`. It holds:

- `ChunkSnapshot`: a copy of one chunk's content;
- `SavedChunks`: the set of snapshots, keyed by chunk coordinate, that a map consists of;
- `SavedTerrain`: a terrain generator decorator that applies snapshots over another generator;
- `WorldSave`: the binary file format, version 1.

It is the storage behind the sample's builder mode: build a map, save it, walk it with the character sample.

## Why it exists

Chunks are generated on demand and dropped when the camera leaves. Without persistence an edit lives only as long as the
process, and only because `WorldMap` refuses to evict modified chunks. A map editor needs edits that survive a restart,
and a game needs the same file to load over its base world.

The key idea: the base world is reproducible from code (a deterministic generator), so a file has to hold only the chunks
that differ from it.

## Abstractions

| Type | Responsibility | Consumers |
| --- | --- | --- |
| `ChunkSnapshot` | `Capture(chunk)` copies tiles, north and west walls and lamps; `ApplyTo(chunk)` writes them back | the two below |
| `SavedChunks` | `Store`, `TryGet`, `Clear`, `StoreModified(world)` | builder, `WorldSave` |
| `SavedTerrain` : `ITerrainGenerator` | inner generator, then the snapshot for that coordinate, if any | `WorldMap` |
| `WorldSave` | `Write`, `Read` on streams; `WriteFile`, `ReadFileOrEmpty` on paths | games |

The project references `Core` (`ContentException`), `World` and `Sim`; the code does not use `Sim` yet. In the sample,
`MapFile`, `BuilderGame` and `CharacterGame` consume it.

## How it works

### What is saved

| Saved | Not saved |
| --- | --- |
| tile ids of all 32 x 32 x 8 cells of each saved chunk | entities, their columns, inventories, loose items |
| north and west wall ids | time of day, camera, seed, generator choice |
| lamps (cell, level, RGB, radius) | cell flags and light (derived), fog-of-war memory |
| the tile name table | undo history |

Walls, floors, stairs and doors are all tile ids, so buildings round-trip fully.

### From edit to file

Every successful write to a chunk sets `Chunk.Modified`. After generation `WorldMap` calls `MarkGenerated()`, so
"modified" means edited since it was produced, and modified chunks are never evicted. On save,
`SavedChunks.StoreModified(world)` snapshots every modified loaded chunk into the set, replacing older snapshots. Chunks
that came from the file and were not edited stay in the set from the load, so they are written again unchanged. A saved
chunk is stored whole, even if the edit was one cell or was later undone.

### From file to world

`SavedTerrain.Generate` runs the inner generator and then applies the snapshot through the chunk's setters, which keeps
`Version`, `LightVersion` and `HighestLevel` consistent. `WorldMap` then marks the chunk as generated, so an untouched
saved chunk may be evicted and will come back from memory on the next visit. The snapshot replaces the generated content
completely, including empty cells: later changes to the generator do not reach saved chunks.

```mermaid
flowchart LR
    F[.ipxmap] -- Read --> S[SavedChunks]
    G[inner generator] --> T[SavedTerrain]
    S --> T
    T --> W[WorldMap chunks]
    W -- StoreModified --> S
    S -- WriteFile --> F
```

### File layout

Integers are little endian.

| Part | Content |
| --- | --- |
| magic | `IPXMAP` (6 bytes, uncompressed) |
| version | int32, currently 1 (uncompressed) |
| deflate stream | everything below |
| name table | int32 count, then one `BinaryWriter` string per tile id 1..count (empty for a gap) |
| chunk count | int32 |
| per chunk | int32 x, int32 y; 8192 uint16 tiles, 8192 north walls, 8192 west walls; int32 lamp count |
| per lamp | int32 x, y, level; bytes R, G, B; int32 radius |

A chunk is about 48 KB before compression. Cell order is the chunk's own: `(level * 32 + y) * 32 + x`.

### Tiles by name

The name table maps the file's ids to names. On read, each name is looked up in the current `TileRegistry` and cell ids
are remapped, so reordering or renumbering `tiles.json` keeps maps working. A name the registry no longer has is an error
only if a cell actually uses it; the `ContentException` then names the file, the chunk and the tile. Renaming a tile still
breaks maps that use it.

### Errors and safety

`Read` throws `ContentException` for a wrong magic, a version outside `1..VERSION`, a truncated file, damaged deflate data,
an id missing from the name table or an unknown tile name. `WriteFile` creates the directory, writes `path + ".tmp"` and
moves it over the target, so a failed save leaves the old map whole. `ReadFileOrEmpty` returns an empty set for a missing
file, which is how a new map starts.

### In the sample

The builder (`--builder`, map at `--map PATH`, default `maps/builder.ipxmap`, git-ignored) loads with
`SavedTerrain(new FlatGround(...))`. It saves on F5, the Save button, the probe command `map.save`, and on quit when
there are unsaved edits. "Clear map" empties the set and regenerates the loaded chunks; the file changes on the next save.
The character sample with `--map` requires the file to exist and plays it over flat ground; edits made there are not
saved. See [editor and menu](runtime/editor-and-menu.md).

## Why this approach

**Snapshots over a generator, not a full world dump.** The world is unbounded and mostly reproducible. Inferred: whole
chunks were chosen over per-cell diffs because capture and apply are a few array copies and do not depend on knowing what
the generator produced. The cost: about 48 KB (before deflate) per touched chunk, and saved chunks do not follow generator
changes.

**A generator decorator.** The streamer and `WorldMap` need no knowledge of saves: eviction and reload just work, and any
generator can be the base.

**Tile names in the file.** The stated intent is that reordering the tile registry keeps maps working. Inferred: tile ids
are declared stable ([ADR 0010](../adr/0010-content-definitions.md) notes saves can store them), but names also survive an
id change and give a readable error. The cost is a small table per file.

**Binary with deflate.** Inferred: chunks are large, highly repetitive id arrays; a text format would be far bigger and
slower to parse. The cost: maps cannot be diffed or merged in git.

**Temporary file and rename.** A crash or full disk during a save must not destroy the previous map.

**Version in the uncompressed header.** Inferred: a newer file can be rejected with a clear message before any
decompression.

## Invariants, limits and known debts

- A snapshot always has all three id arrays of `Chunk.VOLUME` length.
- The whole map is held in memory as snapshots, in addition to loaded chunks; there is no streaming from disk.
- Chunk order in the file follows dictionary order, so two saves of one map are not guaranteed to be byte-identical.
- No checksum. Some kinds of damage (negative counts, a bad string length) escape as raw .NET exceptions, not
  `ContentException`.
- No explicit flush to disk (`fsync`) before the rename.
- No migration code: only version 1 exists, and a format change must add the reading path for it.
- Lamp counts and coordinates are not validated against the chunk they are stored in.
- Unlike the other headless projects, `Persistence` does not set `IsopixelDeterministic`; the architecture tests exempt it
  explicitly until E6.

### Planned in E6

The roadmap milestone E6 is the full save system ([roadmap](../roadmap.md)):

- save and load the world (edited chunks), **entities** and **module state** through this assembly;
- a versioned format with migrations, referencing content by the stable ids introduced in E1;
- tests for round trip, migration from older versions and determinism after load.

Known inputs for that design: loose items are entities and must be saved, which also holds back per-chunk loot tables;
seen memory (fog of war) is not saved; entity definition and item ids are stable for this purpose. Inferred: whether
tiles stay keyed by name or move to ids has to be settled there. Later milestones add saving from the map editor (E8) and
streaming of saved chunks for large maps (E9).

## Tests and verification

`tests/Isopixel.Tests/Persistence/WorldSaveTests.cs` covers: round trip of tiles, walls and lamps; name remapping after a
registry reorder; a missing tile failing only when used; foreign, newer and truncated files; saved chunks returning after
eviction; `WriteFile` overwriting without leaving `.tmp` behind, and a missing file reading as empty.

By hand: run the builder, place tiles, press F5, then run the character sample with `--map maps/builder.ipxmap`. The
builder's probe command `map.info` shows the saved chunk count and unsaved edits.

## Code map

| File | Contents |
| --- | --- |
| `src/Isopixel.Persistence/WorldSave.cs` | `ChunkSnapshot`, `SavedChunks`, `SavedTerrain`, `WorldSave` |
| `src/Isopixel.World/Chunk.cs` | `Modified`, `MarkGenerated`, setters |
| `src/Isopixel.World/WorldMap.cs` | `ITerrainGenerator`, `UnloadOutside`, `Regenerate` |
| `samples/Sample.Character/Sample.Character/MapFile.cs` | default path, load rules |
| `samples/Sample.Character/Sample.Character/BuilderGame.cs` | load, save, clear |

Related articles: [world](world.md), [simulation](sim.md), [editor and menu](runtime/editor-and-menu.md),
[content](runtime/content.md), [sample](../samples/sample-character.md).
