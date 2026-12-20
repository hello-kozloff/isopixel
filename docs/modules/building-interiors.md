# Building interiors

`Isopixel.Modules.BuildingInteriors` finds buildings and rooms from the tiles, cuts the walls that stand between the
camera and the room the player looks into, and hides the storeys that would cover them. The `.Render` half adapts
those decisions to the chunk mesh cache.

## What it is

Three headless classes and two adapters:

- `StructureMap`: which cells belong to which building and which room, inside a window around the player.
- `Cutaway`: which wall edges drop to an ankle-high stub, and the screen shape of the cut.
- `ViewCut`: which buildings lose the storeys above the player's level (they "collapse").
- `CutawayWalls` and `ViewCutLevels` (in `Isopixel.Modules.BuildingInteriors.Render`): struct adapters that hand the two
  cuts to `ChunkMeshCache` as `IWallCut` and `ILevelCut`.

The behaviour follows the genre convention of Project Zomboid (B41/B42); see
[the reference set](character-visibility/pz-references.md). The rules and art are Isopixel's own.

The module decides *what* is cut. Applying the cut to sprites, and drawing the cap, the rounded ends and the opening
outlines, belongs to [chunk meshing and wall cut](../engine/render/chunk-meshing-and-wall-cut.md) and
[sprites and shaders](../engine/render/sprites-and-shaders.md). The order in which these classes run each frame is in
[character visibility](character-visibility/README.md).

## Why it exists

In a 2:1 isometric view the camera always looks toward the north-west. A house therefore hides its own interior
behind its south and east walls and its upper storeys, and a neighbour to the south-east hides the street, the house
behind it and the player. A storey is 96 art pixels, three screen diagonals, so one level up covers three cells.

The first approach (M5, 2026-12-10) flood-filled the player's room in a 49x49 window, dithered its front walls to
alpha 80 of 255 and cut every level above the player on the whole screen. Its failures, recorded before the rewrite:

- dithered walls read as noise and the floor plan was unreadable;
- a room that reached the window edge was "not a room", so large or open rooms switched the feature off;
- the global level cut removed the upper floors of every building on screen while the player was under any roof;
- outside, behind a building, the only help was a large see-through circle, and nothing but the player was visible.

Without the module the measured visible share of the player behind a four storey house was 0.000 without the x-ray
hole (scenario `behind4`, 2026-12-10).

## Abstractions

| Type | Assembly | Responsibility | Consumed by |
| --- | --- | --- | --- |
| `StructureMap` | BuildingInteriors | Labels buildings and rooms; answers ownership of cells and wall edges | `Cutaway`, `ViewCut`, `SightWindow`, `VisibilitySystem`, `VisibilityPanel` |
| `Building` | BuildingInteriors | Record: inclusive cell bounds, top level, column count, seed cell | `ViewCut`, `Cutaway`, `SightWindow`, `ViewCutLevels` |
| `Cutaway` | BuildingInteriors | Picks cut rooms, targets wall edges, resolves cut windows | `VisibilitySystem`, `CutawayWalls` |
| `ViewCut` | BuildingInteriors | Picks collapsed buildings, holds, storey fade | `VisibilitySystem`, `EntityFade`, `ViewCutLevels` |
| `CutawayWalls` | BuildingInteriors.Render | `IWallCut` over a `Cutaway` | `ChunkMeshCache.Collect` |
| `ViewCutLevels` | BuildingInteriors.Render | `ILevelCut` over a `ViewCut` and its `StructureMap` | `ChunkMeshCache.Collect` |

Engine contracts the module uses instead of depending on other modules:

- `IVisibilityQuery` (`Isopixel.World`: `Enabled`, `Level`, `CanSee`) is how `Cutaway` and `ViewCut` ask what is in
  sight. `VisionField` implements it, but this module never names it, so a game can use interiors without line of
  sight.
- `WallCutState` and `WallCut.FULL` (`Isopixel.World`) describe a cut edge: height and a screen x window. They live in
  World because a headless module may not reference Render
  ([ADR 0008](../adr/0008-engine-modules-samples-layout.md)).
- `IWallCut` and `ILevelCut` (`Isopixel.Render`) are implemented by readonly structs, so the generic `Collect` is
  specialised per implementation: no interface dispatch, no boxing. `NoWallCut` and `NoLevelCut` are the empty cuts.

## How it works

### Coordinates used here

A cell is (x, y, level). A wall stands on an edge: the **north** edge of (x, y) separates (x, y-1) from (x, y), the
**west** edge separates (x-1, y) from (x, y). So the south wall of a house is stored as north edges of the row outside
it, and the east wall as west edges of the column outside it. Toward the camera means increasing x and y. See
[world](../engine/world.md).

### StructureMap: buildings

The map covers 5x5 chunks (`SIDE` = 160 cells) centred on the player's chunk. All arrays are allocated in the
constructor. `Update(world, x, y, level)` relabels when:

- the window origin or the player's level changed (at once), or
- one of the 25 chunks was edited, loaded or unloaded, at most once every `EDIT_INTERVAL` = 4 calls.

A relabel runs four passes:

1. **Column tops.** For every column, the highest level above 0 that holds a tile.
2. **Buildings.** A building is a 4-connected set of columns with a top above 0. At most `MAX_BUILDINGS` = 255; the
   rest stay unlabelled. Houses that touch merge into one building.
3. **Roofless enclosures** (`RoofEnclosures`). A space closed off by walls on the player's level counts as roofed one
   level up. Cells reachable from the window border without crossing a wall are outdoors; every other region gets a
   virtual top of `level + 1`, unless it strictly surrounds a separate roofed building (a walled yard), which stays
   outdoors. If anything changed, buildings are labelled again. Doors and windows are walls here; a gap is not.
4. **Rooms.** A room is a flood of building cells that have something above the player's level, stopped by every wall
   edge (doors included). When the map was given a `TileRegistry`, corner posts do not split rooms. At most
   `MAX_ROOMS` = 4095; room bounds and sizes are kept.

`EdgeOwner(edge, x, y)` answers which building a wall belongs to: the cell's building, else the one across the edge,
else the one at (x-1, y-1) (the corner post of a house stands on a cell diagonal to its south-east corner).
`OwnerOf(WallSlot, x, y)` is the same question in mesh terms. Chunk walls are read from the chunk references cached by
the label, not through the world dictionary: that change took a relabel from 0.455 ms to 0.118 ms in a warm
micro-benchmark (M7.5).

### Cutaway: which rooms

`PickRooms` takes the player's room plus the rooms of the neighbouring cells in the facing half-plane (dot product of
offset and facing above 0, all within 1.5 cells). A neighbour's room counts when:

- with an enabled `IVisibilityQuery`: the cell is in sight, so facing a window or a door from outside opens the room
  behind it (a "peek");
- without one: the player can step there (no solid wall; a diagonal needs one open L path).

At most 16 rooms.

### Cutaway: which edges

For every cell of a cut room and every k in 0..`DEPTH`-1 (`DEPTH` = 3), `CutRooms` targets the walls toward the camera:

| Target | Cell of the edge | Why it covers the room cell |
| --- | --- | --- |
| north wall | (x+k, y+1+k) | directly across the k-th diagonal |
| west wall | (x+1+k, y+k) | the same on the other axis |
| north wall, west wall, post | (x+1+k, y+1+k) | walls whose end column and posts stand on the cell's top corner point |

The third row was added by the M7.7 audit. A wall is 96 art pixels tall, three diagonals, and its end column covers
cell centres off the edge's top corner: a person in the corner of a room beside a partition was half hidden by the
next room's front wall (6660 of 11696 audited views failed, 2026-12-11).

`AddBuilding` targets every wall on the player's level owned by one collapsed building.

The cut is **instant**: `Step` puts every targeted edge at `StubHeight` (default `STUB` = 10 art px) and every edge no
longer targeted back to `FULL` in the same frame.

### Cutaway: the shape on screen

A stub that runs to the end of the wall line ends in a hard step. Instead, every cut room has a **window** of screen x
from its leftmost to its rightmost diamond corner (in half tiles of 32 px along x - y). Overlapping or touching
windows merge (at most 64). `ResolveSpans` gives each active edge the window that holds the centre of its front face,
then narrows it to the **run** of cut edges along its wall line, followed for up to 64 edges:

- a run ends at a standing wall of the same line, so the cut rounds off against it;
- where the line itself ends (no wall, or a post) and no other cut wall goes on from that corner, the cut rounds off
  there, even inside a merged window;
- where a cut wall or post does go on from the corner, the run is unbounded and the window decides.

At both ends the cut line rises through a rounded corner of `CornerRadius` (default 8 px) into a vertical edge.
`CutAt` returns this as `WallCutState(height, left, right)`. A collapsed building's window is padded by the corner
radius plus one pixel: all its walls are down, so no rise may stand at its ends.

Heights and targets live in a 256x256 torus of world cells with two axes per cell, so nothing shifts when the player
moves; lists of targeted and active edges (capacity 8192) mean only those are visited. A level change calls `Reset`:
the torus is keyed by (x, y) only, and old-level edges must not be read as walls of the new level.

### ViewCut: which buildings collapse

One level up is drawn three cells up the screen diagonal. So a point of interest (x, y) on the player's level L is
covered by a building when one of its columns reaching level L+k lies at (x+3k-j, y+3k-j), j = 0..2, or one cell to
either side on screen (+1,-1 and -1,+1).

Points of interest are:

1. the player's cell;
2. when in a room, the cells of that room within `ROOM_RADIUS` = 5, so a neighbour whose roof hangs over the interior
   collapses even while the player is inside;
3. with a vision field, the cells in sight of a 10x10 raster around the player (`POI_HALF` = 5), limited to the screen's
   vertical band (abs(dy - dx) at most 4), without the north-west quadrant, and **excluding cells inside buildings**.

The exclusion in 3 came from a playtest: cells seen through a house's own door collapsed the house while the player
stood outside with their nose to it.

Buildings of the rooms the cutaway picked (a peek) and the player's own building are also marked open. A collapsed
building has two separate properties:

| Property | Method | True when |
| --- | --- | --- |
| Upper storeys hidden | `IsCollapsed` | covering, opened by a cut room, own, or held |
| All walls on L cut | `CutsWalls` | only when covering a point of interest, or held after covering |

So peeking into one room through a window hides the upper storeys (they would float above the stubs) but cuts only
that room's front walls; before the split, the whole house dropped to stubs.

Only covering arms the **hold** of `HoldSeconds` (default 0.3 s), and never for the player's own building: otherwise
stepping out of the door dropped every wall of the house for 0.3 s. Hiding and showing are instant.

`IsDrawn(x, y, level)` and `LevelAlpha(building, level)` answer for entities and the mesh. Levels up to L are always
drawn.

### ViewCut: storey fade on stairs

After a level change in the player's own building, one storey fades over `LevelFadeSeconds` (0.2 s): going up, the new
level fades in; going down, the level left fades out. `RevealLevel`, `RevealAlpha` and `RevealBuilding` carry it, and
the building is latched at the start, so walking out mid-fade does not pop. The view level is the whole `Level` of the
player: on stairs the next floor appears on arrival, not by stair lift.

### State across relabels

Building ids change on every relabel. `ViewCut.Remap` finds each building's previous state by its seed cell (the first
cell the row-major scan labels), then by the minimum corner of its bounds (the seed cell was edited away), then by the
old bounds that contain the new seed (the window now clips it).

### Adapters

`CutawayWalls` forwards `Active`, `Level`, `CornerRadius`, `CutAt` and a bounds test `Touches`. `ViewCutLevels` maps
`Alpha(slot, x, y, level)` to `LevelAlpha(OwnerOf(slot, x, y), level)` and tests chunks against the hidden bounds and
the fading building. The mesh cache copies untouched rows as blocks and patches only what a cut touches; cached meshes
stay whole.

## Why this approach

**Cut walls to a stub, per room, instead of fading them.** Dithered front walls were tried in M5 and rejected after
use: noise, and an unreadable floor plan. A stub keeps the plan readable, and a room is the unit a person thinks in.
Cost: a structure analysis of the world, and a wall sprite must be clippable in the shader.

**One structure map for everything.** The room flood with a radius limit and a periodic reflood was replaced by
labels for a whole window. Large and open rooms keep working, and the level cut, the cutaway and the sight mask share
one definition of "building" and "owner". Cost: up to 160x160 cells scanned on each relabel, and labels exist only
inside the window.

**Derive buildings from tiles, not from authored data.** Inferred: the engine lets games edit the world at run time
and generate it, so anything authored per building would have to be kept in sync; no document states this. The cost is
heuristics: houses that touch are one building, and "roofless house" versus "walled yard" needs a rule.

**Treat walled, roofless spaces as roofed.** Added 2026-12-20: a house built without a roof had no rooms and its front
walls were never cut.

**Per-building level cut instead of a global one.** Only buildings that actually cover the player lose storeys, so the
street keeps its roofs (Project Zomboid B38+ behaviour). Cost: upper rows are filtered per instance by owner.

**Collapse every building that covers the player, not just one.** In the `street` scenario two houses cover the player:
keeping either whole left the player hidden (visible share 0.000 and 0.634 without the hole). The planned gate "at most
one collapsed building" was dropped with the user (2026-12-10).

**Instant cuts, no animation, no hold on walls.** The history: walls first animated over 0.2 s; in playtest a sliding
wall read as lag, so the duration became 0; a 0.3 s hold before rising was added so turning in a doorway would not
pump walls, and was removed again with the animation settings in the cut-shape change (2026-12-12). Upper storeys
hide in the same frame, because fading after the walls read as a second step. The storey fade on stairs stays, since
swapping a floor in one frame looked like a pop.

**Screen windows with rounded ends.** Square ends of cut runs were listed as a gap against the reference in M7.5.
Project Zomboid uses authored mask sprites chosen by neighbour flags; Isopixel computes a window and a run per edge
and lets the shader evaluate a distance, so no extra wall art is needed. The no-extra-art reason is inferred.

**Cuts patched into the copy, not the mesh.** The player moves all the time; rebuilding chunk meshes per move would be
far more expensive than patching the few affected rows.

## Invariants, limits and known debts

- `StructureMap` must be labelled on the player's level: `PickRooms` and `CutRooms` do nothing otherwise.
- `Cutaway.Update` (or `PickRooms`) runs before `ViewCut.Update`, so peeked buildings collapse in the same frame.
- Deterministic and headless: no LINQ, wall clock or unseeded random (banned at compile time). No allocation after
  construction.
- Hot but rarely run loops carry `AggressiveOptimization`: run only on events, they stayed on unoptimised tier-0 code.
- One viewer: one player cell, one facing. Several viewers and factions are roadmap work (E2, see
  [roadmap](../roadmap.md)).
- Buildings that touch merge and collapse as one unit.
- A building, room or enclosure is only known inside the 160-cell window. An enclosure clipped by the window border is
  reached by the outdoor flood and is not roofed.
- Capacities: 255 buildings, 4095 rooms, 16 cut rooms, 8192 edges, 64 windows. Excess is silently ignored.
- The torus wraps every 256 cells; only edges near the player are meaningful.
- The Project Zomboid "cut 2 wall cells in front of the player" part of a window peek is not implemented: the room
  behind is cut instead. There are no fence or furniture rules.
- Posts off a house's south-east outer corner are assumed by edge ownership and sight shading (the only placement in
  the demo town).
- A relabel was measured at avg 0.244 ms, max 0.705 ms over 128 relabels (`--town --edits 2`, 1500 frames,
  2026-12-10), above the 0.5 ms gate in single frames; a later run on 2026-12-11 measured avg 0.30..0.33, max 0.8..1.2.

## Tests and verification

| Test file | What it pins |
| --- | --- |
| `tests/Sample.Character.Tests/World/StructureMapTests.cs` | demo town bounds and tops, edge ownership, partitions, posts, roofless houses, yards, relabel triggers, 0 B |
| `tests/Isopixel.Tests/Modules/BuildingInteriors/CutawayTests.cs` | front and back walls, depth, post, peeked rooms, instant drop and rise, level change, windows and runs, doors, mesh copy, cut base against the wall PNGs |
| `tests/Sample.Character.Tests/World/ViewCutTests.cs` | own and neighbour collapse, hold, stairs, hidden walls and entities, seed identity across relabels, peek, storey fade |
| `tests/Sample.Character.Tests/Render/RoomOcclusionAuditTests.cs` | every room cell of every demo house, every storey, 8 facings, through the real pipeline: player visible at least 0.98 without the hole and no floor cell of the room under a full wall |

The audit test is the regression net for any change to the cut rules. Captures for the seven view scenarios
(`eng/capture-scenarios.sh`) print occlusion metrics; all showed player visible 1.000 with and without the hole on
2026-12-17 (Apple M1 Pro, MoltenVK 1.4.2, .NET 10.0.405, 120 Hz). See
[build, test, gates](../tooling/build-test-gates.md).

## Code map

| File | Contents |
| --- | --- |
| `src/Isopixel.Modules.BuildingInteriors/StructureMap.cs` | `Building`, `StructureMap`: labelling, ownership |
| `src/Isopixel.Modules.BuildingInteriors/Cutaway.cs` | cut rooms, target edges, windows, runs, torus |
| `src/Isopixel.Modules.BuildingInteriors/ViewCut.cs` | covering test, hold, storey fade, remap |
| `src/Isopixel.Modules.BuildingInteriors.Render/CutawayWalls.cs` | `IWallCut` adapter |
| `src/Isopixel.Modules.BuildingInteriors.Render/ViewCutLevels.cs` | `ILevelCut` adapter |

Related articles: [character visibility](character-visibility/README.md), [fog of war](fog-of-war.md),
[chunk meshing and wall cut](../engine/render/chunk-meshing-and-wall-cut.md),
[sprites and shaders](../engine/render/sprites-and-shaders.md), [world](../engine/world.md),
[PZ references](character-visibility/pz-references.md), [ADR 0008](../adr/0008-engine-modules-samples-layout.md).
