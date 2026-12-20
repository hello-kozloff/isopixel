# World: chunks, tiles, walls and light

`Isopixel.World` holds what the world is made of: a chunked grid of cells on eight levels, thin walls on cell edges, a
data-driven tile table and point lights. It is headless and deterministic: the simulation reads it for collision, the
renderer meshes it, the modules derive rooms and sight from it.

## What it is

The assembly `src/Isopixel.World` (it references only [Core](core.md)) with four groups of types:

- **Storage:** `WorldMap`, `Chunk`, `ChunkCoord`, `ChunkRect`, `ITerrainGenerator`.
- **Content:** `TileRegistry`, `TileDef`, `TileShape`, `TileTag`, `WallOpening`.
- **Light:** `LightSource`, `LightField`, `DayCycle`.
- **Contracts for others:** `WallEdge`, `WallSlot`, `IVisibilityQuery`, `WallCut`, `WallCutState`.

It contains no terrain: what a chunk is filled with comes from the game through `ITerrainGenerator` (the sample's
`TerrainGenerator`, `DemoTown` and `FlatGround` live under `samples/`).

## Why it exists

An isometric engine needs one authoritative answer to "what is in this cell" that collision, rendering, lighting,
line of sight, saving and editing all agree on. The model also has to be unbounded in x and y, cheap to keep in memory
only near the camera, editable at runtime, and able to tell its caches when they are stale. Without it each system
would keep its own copy of walls and floors, and they would disagree on the first edit.

## Abstractions

| Type | Responsibility | Consumers |
| --- | --- | --- |
| `WorldMap` | The loaded chunks: create on demand, read and write by world coordinates, unload, pool | Sim, Render, Persistence, Runtime, modules |
| `Chunk` | 32 x 32 x 8 cells as struct-of-arrays, edge walls, lights, change counters | mesher, light field, module maps, save |
| `ITerrainGenerator` | `Generate(Chunk)`; must give the same content for the same seed and coordinate | samples; `SavedTerrain` wraps one |
| `TileRegistry`, `TileDef` | Tile table parsed from `tiles.json`; id, shape, flags, tags, sprites | every system that reads tiles |
| `LightField` | Flood-filled lamp light per chunk, unoccluded sample for entities | `ChunkMeshCache`, `EntityLight` |
| `DayCycle` | Sun colour by hour, ambient floor | `SceneLight` in Render |
| `IVisibilityQuery` | "Can the viewer see this cell" | implemented by `VisionField`; read by `Cutaway`, `ViewCut` |
| `WallCut`, `WallCutState` | How much of a wall edge is kept | `Cutaway`, `ChunkMeshCache` |

The last two are engine contracts that exist so the engine never names a module type
([ADR 0008](../adr/0008-engine-modules-samples-layout.md)).

## How it works

### Coordinates

A cell is addressed by `(x, y, level)` in integers. x and y are unbounded and may be negative; level is 0..7. A point
in continuous world space `(x, y)` lies in cell `(floor x, floor y)`.

```text
chunk = (x >> 5, y >> 5)        arithmetic shift floors, so tile -1 is in chunk -1
local = (x & 31, y & 31)        tile -1 is local 31
cell index = level << 10 | localY << 5 | localX
```

Keeping level in the high bits makes one level of a chunk contiguous, which is what the per-level mesh loop and
per-level passes want (decided in M2, 2026-12-10).

### Chunk

A chunk is a column of 8192 cells: `ushort[]` tile ids, two `ushort[]` wall arrays, a `byte[]` of flags, a `byte[]` of
light and a list of point lights. That is 64 KiB of cell arrays per chunk, all allocated with the chunk, so that a
pooled chunk that receives a house never allocates. (`Flags` and `Light` are currently unused, see the debts.)

Change tracking drives every cache:

| Member | Changes when | Used by |
| --- | --- | --- |
| `Version` | any real tile, wall or light change, and `Reuse` | chunk meshes, structure map, vision field |
| `LightVersion` | a light is added or removed (and `Reuse` of a lit chunk) | `LightField.Stamp` |
| `Modified` | set by edits, cleared by `MarkGenerated` | eviction, saving |
| `HighestLevel` | raised by non-empty writes, never lowered by removals | culling |

Writing a value a cell already holds returns `false` and bumps nothing. Versions only count up, also across pool
reuse, so a cache that remembers a chunk object and an old version always notices.

### WorldMap, generation and streaming

`WorldMap` is a dictionary from `ChunkCoord` to `Chunk` plus a stack of spare chunks.

- **Reads never generate.** `GetTile` and `GetWall` return empty (0) for unloaded chunks and for levels outside 0..7.
  What "unloaded" means is the caller's decision: collision treats it as blocked (see [sim](sim.md)).
- **Writes generate.** `SetTile`, `SetWall` and `ToggleLight` create the chunk first, then edit it.
- `GetOrCreate` takes a chunk from the pool or allocates one, runs the generator, then `MarkGenerated`, so generated
  content does not count as an edit.
- `Reserve(n)` fills the pool up front (the samples reserve 24) so the first streaming does not allocate.
- `Regenerate` refills every loaded chunk in place (map reset).
- `UnloadOutside(keep, removed)` moves unmodified chunks outside the rectangle to the pool. Modified chunks stay.

The policy of when to load is in the runtime's `WorldStreamer` ([runtime](runtime/README.md)): the viewport rectangle
plus 1 chunk is loaded, chunks beyond 3 are evicted before new ones are generated, missing chunks are generated
nearest first within 1 ms per frame (at least one). In automation runs the budget is off, so results do not depend on
machine speed.

A generator sees one chunk at a time. Anything larger than a chunk (a house, a lake) therefore has to be a pure
function of world coordinates and seed, so that each chunk can compute its own part in any load order.

### Edge walls

A wall is not a cell. It is an id on the **north edge** (toward -y, screen upper right) or **west edge** (toward -x,
upper left) of a cell. The south wall of `(x, y)` is the north wall of `(x, y+1)`; the east wall is the west wall of
`(x+1, y)`. Every wall has exactly one owner.

```text
               north edge of (x,y)
             +--------------------+
   west edge |                    | = west edge of (x+1,y)
   of (x,y)  |    cell (x,y)      |
             |                    |
             +--------------------+
              = north edge of (x,y+1)
```

`WallSlot` is the 2-bit encoding of "what a sprite stands on" used through the whole visibility pipeline: `None` (a
cell), `North`, `West`, `Post` (the corner square of two walls, stored on a north edge). One enum for mesh metadata,
sprite instances and the shader replaced several ad-hoc translations (M7.7 audit).

Corners join automatically when a wall names `spriteCorner` and `spritePost`: that logic is in the mesher, see
[chunk meshing and wall cut](render/chunk-meshing-and-wall-cut.md).

### Tiles

`TileRegistry.Parse` reads `{ "schema": 1, "tiles": [ ... ] }` with the common content rules of
[Core](core.md#content-files-and-errors). Id 0 (`EMPTY`) means no tile. An explicit `"id"` is the stable id; without one
an entry takes the previous id plus one. Ids may have gaps, must lie in 1..65534 and may not repeat; names are unique.

The split that matters is **geometry against meaning** ([ADR 0010](../adr/0010-content-definitions.md)):

| Kind of field | Fields | Who reads it |
| --- | --- | --- |
| Geometry | `shape`: `floor`, `wall`, `stairs`; `climb`, `step`, `steps` | mesher, collision, stairs |
| Physics and sight | `solid`, `walk`, `transparent`, `cost` | collision, light, sight, (later) navigation |
| Drawing | `sprite`, `spriteWest`, `spriteCorner`, `spritePost`, `offsetY`, `layer` 0..15, `post`, `opening` | mesher |
| Meaning | `tags` | games and modules |

- A cell is standable when its tile is not `solid`, is `walk`, and is a floor or stairs. Water is a floor with
  `"walk": false`: nobody stands on it, but light still passes and it implies no wall.
- A wall that is not `solid` is a doorway.
- Stairs climb one level toward a unit step `(ClimbX, ClimbY)`. A flight of `steps` cells (1..8) rises one level;
  `step` says which cell of the flight this is.
- `opening` describes a window or door on the wall's face: `left`, `right` in 0..1 along the edge, `bottom`, `top` in
  art pixels 0..255. The wall cut outlines it, so windows stay readable on a cut wall.
- `cost` must be a finite number of at least 1. Nothing but the probe reads it yet (planned navigation).
- `sprite` defaults to the tile name. A wall requires `spriteWest`.

Tags are interned per registry into bits of a 64-bit mask: `Tag(name)` or `TryTag` once, then `def.Has(tag)` is one
AND. A 65th distinct tag is a load error. The only tags the engine knows are `door` (walls only; the mesher reads it)
and `window` (walls with `transparent`, validated). The old keys `"kind"` and `"water"` are rejected with the
replacement in the message.

### Light

Light has two independent parts, combined in the sprite shader.

**Sun.** `DayCycle.Sun(hour)` interpolates linearly between hand-picked keyframes (night blue, orange around 6.5 and
19 h, white at noon); the hour wraps at 24. `Ambient` is a constant floor (0.035, 0.04, 0.07) so nothing is pure black.
The sun is a push constant, so changing the time of day costs no mesh rebuild.

**Lamps.** A `LightSource` is a cell, a colour and a radius (capped at `MAX_RADIUS` = 12), stored in its chunk.
`LightField.Compute` fills a buffer of packed RGB for one chunk from the lamps of the 3 x 3 chunks around it (enough,
since 12 < 32):

1. Breadth-first flood from the lamp over 4 neighbours, on the lamp's level only.
2. A cell at distance `d` (straight line from the lamp, not path length) receives `colour * (1 - d / radius)^2`; the
   flood stops at `d >= radius`.
3. Crossing an edge is refused when the wall on it is `solid`; doorways let light through.
4. A solid block is lit itself but the flood does not continue through it.
5. Contributions of several lamps add, saturating at 255 per channel.

The flood uses generation-stamped scratch arrays owned by the `LightField` instance, so it allocates nothing and one
instance serves one thread.

`LightField.Stamp(world, coord, out any)` hashes the light versions of the 3 x 3 neighbourhood. The mesh cache
compares it with the value at the last build, so a lamp toggled next door, or a lit chunk streaming in, relights the
chunk. The mesher stores per instance the lamp colour and a sky value (open when no tile is above the cell in its
column). The vertex shader computes

```text
light = min(sun * (sky + (1 - sky) * 0.35) + lamp + ambient, 1)
```

so roofed cells get 35 percent of the sun, a stand-in for daylight through windows and doors. There are no cast
shadows.

`LightField.Sample` is the cheap variant for moving things: distance only, no walls, lamps of the same level, plus
`sky` from `WorldMap.HasCeiling`. `EntityLight` in Render turns it into sprite flags or a model tint.

### Visibility query

`IVisibilityQuery` has `Enabled`, `Level` and `CanSee(x, y)`. When there is no viewer `Enabled` is false and `CanSee`
is true everywhere, so consumers fall back to their own reach rules. `Cutaway` and `ViewCut` call `Enabled` and
`CanSee`; they do not know that the implementation is `VisionField`
([character visibility](../modules/character-visibility/README.md), [building interiors](../modules/building-interiors.md)).

### Wall cut types

A wall cut lowers the walls between the camera and the viewer. World only defines the numbers: `WallCut.FULL` (100) is
the height of an uncut wall, a value above one storey of 96 art pixels, and `WallCutState(Height, Left, Right)` says
how many art pixels of a wall edge are kept above its base inside the screen window `Left..Right`. Outside the window
the wall stands whole. `Uncut` is the neutral value. The algorithm is in
[building interiors](../modules/building-interiors.md), the drawing in
[chunk meshing and wall cut](render/chunk-meshing-and-wall-cut.md). `WallCut.FULL` lives here, and not in Render,
because the headless `Cutaway` aliases it and may not reference Render.

## Why this approach

**A grid of chunks, 32 x 32 x 8.** Chosen in M2 over 16 x 16 and a single array. A chunk is the unit of streaming,
mesh caching and change tracking, and tile ids are small (`ushort`) indices into a definition table. Cost: a chunk is
allocated in full even when empty above ground, and 8 levels is a hard limit tied to the depth range.

**Struct of arrays, not tile objects.** Flat arrays keep a level contiguous, make copies and clears trivial
(pooling, snapshots) and allocate nothing per cell.

**Walls on edges, not wall blocks.** The alternative in the M4 decision was full-cell wall blocks. Edges give rooms
their full floor area, let collision treat a wall as a thin slab, and make rooms derivable from the same data
(flood fill that stops at edges). Cost: two more arrays, a second storage path in every reader, and corner sprites
that need special handling.

**Upper floors are just tiles.** A floor of level N is a tile at level N, a roof is a floor one level up. Collision,
stairs, "is there a ceiling" and hiding upper levels all fall out of the same data (M4). There is no building or room
object in the world; [building interiors](../modules/building-interiors.md) derives them.

**Shape separate from tags.** The first design had one `TileKind` mixing both (a door was "a wall neither solid nor a
post", water was a flag). E1 split it: the engine branches on typed fields, games add meaning as tags without engine
changes. Rejected: dropping the shape enum and using tags for everything, because the mesher, collision and stairs
need a closed set they can rely on.

**Flood-filled light baked per cell.** Chosen in M6 over a screen-space light pass: it reuses the grid the walls are
already on, respects walls without shadow casting, costs nothing per frame once meshes are cached, and only the sun
is evaluated in the shader. Cost: per-cell granularity, no shadows, a mesh rebuild when lamps change.

**Never dropping modified chunks.** Before persistence existed, evicting an edited chunk would have lost the edit.
Cost: memory grows with the edited area.

## Invariants, limits and known debts

Invariants:

- Generation is a pure function of seed and coordinate; load order must not matter.
- A wall lives only in the edge arrays, never in the cell array.
- Caches compare both the chunk object and its `Version`.
- Do not add or remove chunks while enumerating `WorldMap.Chunks`.
- Not thread safe: one thread owns the world. Threaded meshing and simulation are roadmap work.

Limits and debts:

- `Chunk.Flags` and `Chunk.Light` are allocated and cleared but never read or written by anything (16 KiB per chunk).
  Lighting uses the light field and per-instance data instead.
- Modified chunks are still never evicted although persistence now exists. `SavedTerrain` can restore a saved chunk
  (restored chunks count as unmodified and may be evicted), but edits stay resident until then
  ([persistence](persistence.md)). The code comment on `Chunk.Modified` still says "until persistence exists".
- `Set` does not validate ids against a registry; an unknown id fails later at the lookup.
- Shape-specific keys on the wrong shape (`climb` on a floor, `post` on a floor) are silently ignored or accepted,
  although unknown keys are errors.
- Streaming computes the visible rectangle on level 0 with a 1 chunk margin. Tall content shifts up to 48 tiles on
  screen at 8 levels and may need a larger margin (noted in M2, still so).
- Collision queries go through the chunk dictionary per cell. In M4 this made the tick about 2.6x dearer
  (3000 entities: 0.88 to 2.34 ms, Release, M1 Pro, prototype phase 2026-12-10..11). A per-chunk walkability cache is the obvious fix.
- Light: stays on the lamp's level; `window` walls are solid and therefore block light (sight passes them);
  entities are lit through walls; lamp light is clamped after the sun, so lamps do little by day; a wall edit in a
  neighbouring chunk does not by itself relight this one (only west and north neighbours trigger a rebuild, for
  corner joints); the stamp is a 32-bit fingerprint.
- The doc comments of `WallCut` ("percent of a storey") and `WallCutState` ("art pixels") disagree; the code compares
  the value with art-pixel heights.
- Deferred: doors that open and close, roofs other than flat floor tiles, slopes, cast shadows. Water is flat and static:
  no animation, shore transition sprites, swimming or wading. Lamps do not flicker, and their falloff is a smooth
  gradient over pixel art (a quantised ramp was noted as possibly better, M6).

## Tests and verification

| Test file | What it pins |
| --- | --- |
| `tests/Sample.Character.Tests/World/WorldTests.cs` | floor division, edits, versions, deterministic generation, unload rules, pooled chunk equals a fresh one, registry ids and errors, lakes and dry houses |
| `tests/Isopixel.Tests/World/TileTagTests.cs` | tag interning and the 64 limit, `door`/`window` rules, cost, rejected old keys, `walk`, sample door set |
| `tests/Isopixel.Tests/World/LightTests.cs` | sun curve, lamp stopped by walls and passed by doorways, stamp changes, mesh flags and relight, entity tint |
| `tests/Sample.Character.Tests/World/BuildingTests.cs` | wall storage, collision, stairs, generated houses |
| `tests/Isopixel.Tests/Render/ChunkMeshCacheTests.cs`, `WallJoinTests.cs` | rebuild on edit, retain, corner joints across chunks |
| `tests/Isopixel.Tests/Persistence/WorldSaveTests.cs` | chunk snapshots and restore |

Recorded measurements (Release, 3200 x 1800; the prototype machine was a MacBook Pro M1 Pro, macOS 26.6.2):

- Chunk generation about 0.1 ms per chunk; 500 random edits per frame cost 0.206 ms average scene build (M2,
  2026-12-10).
- Pooling and the 1 ms budget, `--fly`, 1500 frames: chunk generation max per frame 15.3 to 0.9 ms, steady
  allocations 6 280 360 B in 41 frames to 56 B in 1 frame (M7.6, 2026-12-10..11).
- Lighting: 0 B steady. An early run allocated 280 B per frame by enumerating lights through an interface, which is why
  `Chunk.Lights` is exposed as a `List<LightSource>` (M6).

## Code map

| File (under `src/Isopixel.World`) | What is in it |
| --- | --- |
| `WorldMap.cs` | `ITerrainGenerator`, `WorldMap` |
| `Chunk.cs` | cell storage, edits, lights, versions, pooling |
| `ChunkCoord.cs` | `WallEdge`, `WallSlot`, `ChunkCoord`, `ChunkRect` |
| `TileDef.cs` | `TileShape`, `TileTag`, `TileDef`, `WallOpening` |
| `TileRegistry.cs` | `tiles.json` parsing and validation |
| `LightField.cs`, `LightSource.cs` | lamp flood, sample, stamp; `LightSource`, `DayCycle` |
| `IVisibilityQuery.cs`, `WallCut.cs` | engine contracts |

Related articles: [core](core.md), [sim](sim.md), [persistence](persistence.md),
[chunk meshing and wall cut](render/chunk-meshing-and-wall-cut.md), [runtime](runtime/README.md),
[content](runtime/content.md), [building interiors](../modules/building-interiors.md),
[character visibility](../modules/character-visibility/README.md), [fog of war](../modules/fog-of-war.md).
