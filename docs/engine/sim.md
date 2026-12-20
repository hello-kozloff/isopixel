# Simulation (Isopixel.Sim)

The fixed 60 Hz entity simulation: a struct-of-arrays entity store, data-defined entity kinds, tile and wall collision,
stairs, locomotion and animation state. It is headless and deterministic; rendering only reads it.

## What it is

`Isopixel.Sim` (`src/Isopixel.Sim/`) is an engine assembly that references only `Isopixel.Core` and `Isopixel.World`. It owns
everything that moves in the world and advances it in whole ticks:

- `EntityStore`: a fixed-capacity pool of entities with generational ids, one array per property.
- `EntityDefRegistry`: entity kinds loaded from content (speeds, clips, body, behaviour name).
- `EntitySimulation`: the tick. Movement intent in; positions, levels, facing and animation clocks out.
- `IEntityBehaviour`: the hook through which a game or module puts its own rules into the tick.
- `AnimationSet`: named clips whose sprite timing is counted in ticks.
- `Facing8` and `WaypointWalker`: small deterministic helpers.

It does not render, read input, keep time or do I/O. Parsers take a JSON text and a source name; the caller reads files.

## Why it exists

A game loop that moves things by the frame delta behaves differently at 60 and at 144 FPS, lets a long frame push a
character through a wall, and cannot be replayed or tested. A fixed tick with explicit inputs gives:

- the same result for the same seed, world and intents, so headless tests can walk a whole town and assert where the
  walker ended up;
- collision behaviour that does not depend on the frame rate;
- a base for replays, lockstep multiplayer and turn-based play (see [principles](../overview/principles.md); the recorded
  command stream itself is not built yet).

The second reason is the engine boundary. Earlier the simulation knew about a player, wanderers and items
(`EntityKind`), with speeds and clip names as constants and the wander AI inside the tick. E0 and E1 turned all of that
into content and plug-ins, so a game adds a new kind of entity without editing the engine
([ADR 0010](../adr/0010-content-definitions.md)).

## Abstractions

| Type | Responsibility | Who implements or consumes it |
| --- | --- | --- |
| `EntityStore` | slot allocation, stable ids, per-slot columns, interpolation helpers | simulation writes; renderers, modules, probe read |
| `EntityId` (`Isopixel.Core`) | slot index plus generation; `EntityId.None` has index -1 | anyone keeping a reference across ticks |
| `EntityDefRegistry`, `EntityDef`, `EntityBody` | entity kinds by stable 16-bit id and by name | game loads; simulation and builders consume |
| `EntitySimulation` | `Tick`, spawn, intents, `IsBlocked`, `Standable`, `IsStairs` | the game's driver |
| `IEntityBehaviour` | `BeforeMove` and `AfterMove` for each live entity of a kind | the sample's `WandererBehaviour` |
| `AnimationSet`, `AnimationClip` | sprite frame names, ticks per frame, model clip, reference speed | simulation picks; builders draw |
| `Facing8` | maps an intent vector to one of 8 directions | simulation, render builders |
| `WaypointWalker` | steers an intent along a list of points | the sample's scripted tour, tests |

### EntityStore

The engine's columns, all public arrays of length `Capacity`:

| Columns | Meaning |
| --- | --- |
| `X`, `Y`, `Level`, `Lift` | position: tile units, level 0..7, progress up a staircase 0..1 |
| `PrevX`, `PrevY`, `PrevHeight` | the previous tick, for interpolation (height is `Level + Lift`) |
| `MoveX`, `MoveY`, `Speed`, `Running` | movement intent in world axes, walk speed, run flag |
| `Aiming`, `AimX`, `AimY` | face a direction independent of walking |
| `Facing`, `FaceX`, `FacingPending`, `FacingHeld` | 8-way facing, screen mirror for sprites, turn filter state |
| `Clip`, `AnimTicks`, `AnimTime`, `PrevAnimTime` | animation state |
| `Def` | the entity definition id of the slot |

Everything else is a **registered column**. `AddColumn<T>(name)` (unmanaged `T`) allocates an array of the store's capacity
and returns it; `Create` zeroes that slot in every registered column. Registration must happen before the first `Create`
and names must be unique. The Items module registers `items.item` and `items.amount`, the sample's wanderer registers
`wanderer.thinkAt`. `ColumnNames` and `GetColumn` give tools untyped access; the [probe](runtime/probe.md) uses them.

### EntityDefRegistry

`assets/defs/entities.json`, schema 1. `body` is required: `model` (skinned 3D), `sprite`, or `none` (the engine builders
skip it and a module draws it). `mobile` defaults to true. A mobile definition needs `speed`, `clips.idle` and
`clips.walk`; `runSpeed` defaults to `speed`, `jog` to `walk`, and a jog clip requires `jogFrom`, the wanted speed from
which it plays. An immobile definition may not have speeds, clips or a behaviour. Ids follow the tile rules: stable,
1..65534, gaps allowed, a missing id is the previous one plus one. Unknown properties, duplicates and a wrong schema
version are `ContentException`s that name the file and entry (see [content](runtime/content.md)).

The sample ships three definitions: `person` (walk 1.5, run 3.5, jog from 2.6 tiles per second), `wanderer` (the same
plus `"behaviour": "wanderer"`) and `item_stack` (immobile, no body).

## How it works

### Coordinates

Positions are continuous tile units; the tile holding an entity is `floor(X), floor(Y)`. One tile is about 1 m, so a
speed of 1.5 is a walking pace. `Level` is the storey, `Lift` is non-zero only on stairs, and the drawn height is
`Level + Lift`. Screen projection lives in [core](core.md).

### Slots and ids

`Create` pops the free list (most recently freed first) or takes the next never-used slot, and throws when the store is
full. It resets every engine column and clears every registered column. `Destroy` bumps the slot's generation and pushes it
on the free list, so an old `EntityId` fails `IsAlive` even after the slot is reused. `HighWater` is one past the highest
slot ever used and never shrinks. Consumers iterate `0..HighWater` and skip dead slots. Create and destroy never allocate.

### Building the simulation

`new EntitySimulation(world, tiles, defs, animations, store, seed)` converts content into flat lookup tables so the tick
never compares strings or walks definition objects:

- per definition id: mobile flag, spawn speed, run speed, jog threshold, idle, walk and jog clip indices, behaviour. An
  unknown clip name fails here, naming the definition;
- per tile id: `solid`, standable (`!solid && walk` and shape `Floor` or `Stairs`), is stairs, climb direction, step index
  and step count of a flight.

The game then calls `BindBehaviour(name, behaviour)` for each behaviour name its definitions use and `Validate()`, which
throws a `ContentException` for any definition whose behaviour is unbound. Binding an unused name or binding twice is an
error.

### The tick

`TICK_RATE` is 60 and `TICK_SECONDS` its inverse. `Tick()` walks the slots in index order:

```mermaid
flowchart TD
    A[live slot] --> B[PrevX, PrevY, PrevHeight = current]
    B --> C{definition mobile?}
    C -- no --> Z[next slot]
    C -- yes --> D[behaviour.BeforeMove: may set intent]
    D --> E[Move: per axis, corner assist, turn]
    E --> F{aiming?}
    F -- yes --> G[turn toward the aim]
    F -- no --> H[behaviour.AfterMove]
    G --> H
    H --> I[Animate: clip, AnimTicks, AnimTime]
    I --> Z
```

`TickNumber` increases after the loop, so behaviours see 0 during the first tick. Immobile entities get their previous
position written and nothing else. The tick allocates nothing.

Intents enter through `SetIntent` (length clamped to 1), `SetRunning` and `SetAim`, all ignoring stale ids. Behaviours
write the columns directly.

### Movement and collision

The step is `Move * speed * TICK_SECONDS`, where speed is the definition's run speed when `Running`, else the per-entity
`Speed`. X and Y are applied separately, so a diagonal into a wall slides along it.

The body is a square of half width `RADIUS` = 0.25. `IsBlocked(x, y, level)` is true when:

1. any overlapped cell is in an unloaded chunk or holds a solid tile;
2. the body overlaps a solid wall edge. Walls live on cell edges (the north and west edge of each cell) and collide as
   thin slabs of half thickness `WALL_HALF_THICKNESS` = 0.06 centred on the edge line. A non-solid wall (a door) passes;
3. the cell under the body's centre is not standable (no floor or stairs there). Only the centre is tested, so a body may
   overhang a ledge by its radius.

Body and wall together keep the centre 0.31 tiles off a wall line, so a one-tile doorway gives the centre 0.19 tiles of
play to either side of the middle.

An entity that is already blocked (the world was edited onto it) may move anywhere until it is free; otherwise it would
freeze for ever.

**Corner assist.** If one axis was blocked and the input is mostly along it (the other component below 0.35), `Nudge` probes
side offsets in 7 steps up to `NUDGE_REACH` = 0.35 tiles, nearest first, the negative side first on a tie. It takes the first
lane where both the sideways position and the blocked step from there are free (and a staircase edge allows it), then
moves sideways by at most `NUDGE_SPEED` = 0.7 of the blocked step. Walking into a door frame therefore slides into the
doorway, while the middle of a long wall still stops the walker.

### Stairs and level changes

A stairs tile carries a climb direction, its step index (0 at the low end) and the step count of its flight. A flight
climbs exactly one level. While the centre is on stairs,

    Lift = (step + along) / steps        along = fraction of the cell in the climb direction, 0..1

so height rises continuously from 0 to 1 over the flight.

Crossing into another cell, `TryStep` tries up to three levels in order:

- `level + 1`, if the cell left is the top step of a flight climbing toward the new cell;
- `level - 1`, if the new cell is not standable here and the cell below it is a top step facing back to the old cell
  (walking down into a stairwell);
- the current level.

The first candidate that is free and passes `StairsAllow` wins. `StairsAllow` makes the sides of a flight act as rails:

| Situation | Allowed |
| --- | --- |
| leaving a flight cell | only along the climb axis |
| stepping up from a flight cell | from the top step the level must rise by one, from another step it stays |
| stepping down from the low end | same level, or onto the top of a flight right below |
| entering at the low step | from the same level going up, or from the top of the flight right below (one level up) |
| entering at the top step | from above, walking down |
| inside a flight | cell by cell, to the neighbouring step only |

### Facing

`Facing8` maps a vector to index 0..7 (index k points at yaw k * 45 degrees from world +x) by comparing normalised
components with sin 22.5 degrees, with no trigonometry. A 45 degree change counts only after it has been asked for
`FACING_COMMIT_TICKS` = 5 ticks (83 ms); larger turns are immediate. This stops the facing (and the view cone that follows
it) from ending on whichever key of a diagonal was released last. While aiming, the entity faces the aim and movement
does not turn it, so it can walk backwards. `FaceX` is the screen mirror, from the sign of `x - y`. Smooth turning of the
3D model is render-only (`EntityPose`, see [models](render/models.md)).

### Animation

The clip is chosen from what happened: idle if the position did not change, jog if the **wanted** speed
(`speed * |intent|`) reaches `jogFrom`, else walk. Using wanted speed keeps a slower tick (a slide, a nudge) from
flickering between walk and jog. Two clocks run:

- `AnimTicks` counts ticks in the clip and drives sprite frames: `ticks / TicksPerFrame % frames`, where
  `TicksPerFrame = max(1, round(tickRate / fps))`;
- `AnimTime` is in seconds and drives the 3D clip. Each tick it advances by `TICK_SECONDS * movedSpeed / refSpeed` (factor 1
  for clips with no `refSpeed`), so feet do not skate when a walker slides along a wall.

Both reset on a clip change. `PrevAnimTime` allows interpolation.

`AnimationSet` parses `{ "schema": 1, "clips": [ { "name", "fps", "frames", "modelClip"?, "refSpeed"? } ] }`; `fps` must be
above 0 and at most the tick rate, and `frames` non-empty.

### Behaviours

`IEntityBehaviour` has two calls, `BeforeMove` (set intent) and `AfterMove(moved)` (react). One instance serves every
entity of the definitions that name it; per-entity state belongs in registered columns. Implementations must not allocate
and may depend only on simulation state, `TickNumber` and `Seed`.

The sample's `WandererBehaviour` shows the pattern: it registers `wanderer.thinkAt`, and when the tick reaches it, hashes
(entity index, tick, seed) into one of 8 compass directions or standing still (4 chances in 12), then waits 30 to 179
ticks. A blocked move sets `thinkAt` to now, so it picks again on the next tick.

### Spawning and waypoints

`SpawnNear(def, x, y, level, searchRadius = 8)` searches square rings of tile centres for a free spot, sets `Speed` from
the definition and applies stair lift. It returns `EntityId.None` when nothing is free. `EntityStore.Create` is the raw
form: no search, speed 0.

`WaypointWalker.Steer(x, y, dt, speed)` returns an intent toward the next point, eases off within the last two ticks so it
does not orbit, counts a point as reached within `ARRIVAL` = 0.12 tiles, and skips (recording it in `Skipped`) a point after
`STUCK_SECONDS` = 2 without movement. The sample's `--tour` and the headless walk test use it.

### How the sample drives and interpolates it

The engine does not decide when to tick. The sample's `SimulationDriver` does:

1. Read input, and compute the aim vector from the player to the cursor's ground point at the player's height.
2. Latch a freshly pressed direction, so a tap shorter than a tick still moves one tick. Held keys are not latched, so a
   release stops at the next tick.
3. Add the frame time to an accumulator and run whole ticks, setting intent, run and aim before each. At most 8 ticks per
   frame; when the cap is hit the backlog is dropped, so a stall never spirals.
4. `Alpha = accumulator / TICK_SECONDS`. Draw everything at `lerp(previous, current, Alpha)` through `RenderX`, `RenderY`,
   `RenderHeight`; the model clock is interpolated the same way. The follow camera uses the same values.

Rendering is therefore up to one tick behind the simulation. Discrete state (`Level`, `Facing`, `Clip`) is not
interpolated. The tour runs with a fixed 1/120 s frame step, which makes its tick sequence reproducible.

### Determinism

The inputs of a tick are the seed, the tick number, the world tiles and walls, the behaviours and the columns set before
it. What protects this:

- the project sets `IsopixelDeterministic`, so `eng/BannedSymbols.Deterministic.txt` fails the build on wall clock,
  `Stopwatch`, `System.Random`, `Guid.NewGuid`, `Parallel` and LINQ;
- randomness is hashing of explicit values (`Hashing.Hash2`);
- iteration order is slot order, and slot reuse order is defined by the free list;
- facing uses no trigonometry; presentation smoothing lives outside the assembly;
- definition speeds parsed from JSON are bit-identical to the float literals they replaced (pinned by a test).

Inferred: positions are `float`, so equality can be claimed for the same build on the same machine only.
Cross-architecture lockstep has not been tested.

## Why this approach

**Fixed tick at 60 Hz.** The prototype started at 20 Hz with interpolation. M7.6 raised it: input reached the screen in
about 25 ms instead of about 75, and a released key stopped the walker within 0.06 tiles instead of 0.35. The cost is
three times as many ticks. A variable step was not an option for a deterministic core.

**Struct of arrays with generational ids.** Chosen in M3, where the alternative on the table was a small ECS. The plain
pool has no per-entity objects, no allocation and cache-friendly loops. The costs: fixed capacity, and every system scans
up to `HighWater` and filters.

**Registered columns instead of per-module stores.** E1 rejected stores keyed by `EntityId`: hash lookups in hot loops and
two sources of truth for liveness. The cost: every column is allocated at full capacity even if few slots use it, and all
registration has to precede the first entity.

**Definitions as content, not an enum.** `EntityKind { Player, Wanderer, Item }` forced an engine edit for every new kind.
Resolving names into id-indexed arrays at construction keeps the tick as cheap as the enum version.

**Behaviours bound by name, two calls.** E0 moved the wander AI out of the tick by calling the hook at the exact places of
the old checks, which kept results byte-identical. E1 binds by name from the definition. Ordered systems were deferred to
E5 (turn scheduling), where order starts to matter. The cost: a behaviour cannot run between other stages, or across
entities in a declared order.

**Unloaded chunks are solid.** The simplest rule that keeps entities inside the loaded area (M3). It also freezes
entities near the border, accepted until distant simulation exists. A test artefact follows from it: near the edge of
the loaded area a walkable doorway looks blocked (M4).

**Walls as thin slabs on edges.** A wall does not use up a floor cell, and each wall has exactly one owner cell (M4).

**Corner assist.** A doorway leaves the centre only 0.19 tiles of play, so passing needed near exact alignment from the
keyboard. The assist solves that without letting bodies cut into walls (M7.6).

**Rails on flights, three-cell flights.** Stepping off the side of a staircase could jump the height by up to a level, so
flights are entered and left only at their ends (M7.6). A one-cell flight was 68 degrees steep, so a storey (2.45 m) now
rises over three cells, and houses got landing cells between flights.

**Walk 1.5 tiles/s, run 3.5.** The character first walked at 3.5 tiles/s. A playtest asked for much slower walking, so
walking took the walk clip's own 1.5 m/s and Shift took over the faster pace (M7.6).

**Animation clock from distance walked.** A time-based clip skates against walls. The jog clip was added because the walk
clip played at 2.33x looked wrong (M7.6).

## Invariants, limits and known debts

Invariants:

- Register columns before the first `Create`; bind behaviours before spawning, then call `Validate`.
- A stale `EntityId` never reaches a reused slot; index with `id.Index` only after `IsAlive`.
- Behaviours allocate nothing and are deterministic.
- Presentation code does not write the store (one exception in the sample: see [items](../modules/items.md)).

Limits and debts, read from the code:

- No entity-to-entity collision and no spatial index; every query is a linear scan.
- Collision tests the destination only (no sweep). Speeds are not clamped; above about 37 tiles per second a step
  (over 0.62 tiles) could jump a wall.
- The "already blocked" escape skips every check, including walls, stair rails, holes and unloaded chunks.
- `Tick` does not call `Validate`; without it an unbound behaviour is silently never called.
- `EntityStore.Create` does not check the definition id; an id above `defs.Count` fails in the next tick.
- While an entity stands still the turn filter keeps its counter, so two short 45 degree taps can add up to a turn.
- `Running` uses the definition's run speed and ignores a per-entity `Speed` override.
- Facing is 8-way in the simulation; sprites only mirror left and right.

Open and deferred work:

- A per-chunk walkability cache: every tile lookup goes through a dictionary (noted in M4).
- All wanderers think on tick 0 (`thinkAt` starts at 0); staggering spawns would flatten the spike (M3).
- Distant entity simulation and level of detail; a client/simulation thread split.
- Roadmap: navigation on tile `cost` (E3), an order queue and recorded command stream (E4), ordered systems and turns
  (E5), saving entities (E6), jobs for thousands of units (E9), lockstep (E10). See [roadmap](../roadmap.md).
- Open questions: should `WaypointWalker` follow pathfinder output, and should a flight be one navigation edge between
  two levels (both suggested yes in M7.6); should a faction be a registered column (suggested in E1).

### Measurements

All on an Apple M1 Pro, Release.

| When and scenario | Entities | Tick time |
| --- | --- | --- |
| 2026-12-10, M3, 20 Hz, 3200x1800, chunks kept | 10001 | avg 2.58, p99 14.8, max 16.4 ms |
| same | 50001 | avg 8.44, p99 75.3 ms (startup spike not separated) |
| 2026-12-10, M4, after wall and floor checks were added | 3000 | avg 2.34 ms (0.88 ms before them) |
| M7.6 prototype report, 60 Hz, `--town`, 1500 frames, 3 runs | town crowd | avg 0.09 to 0.11 ms |
| 2026-12-17, E1, `--town --walk`, single run | town crowd | 0.031 ms |

The stair interpolation fix shows in the tour's motion metric: per-frame jerk of the player on screen went from p99 32.58
and max 100.12 device pixels to 1.69 and 17.38 (M7.6, fixed 1/120 s step, zoom 2).

## Tests and verification

| Test file | Covers |
| --- | --- |
| `tests/Isopixel.Tests/Sim/EntityTests.cs` | ids, full store, speed, sliding, unloaded chunks, spawn, clips, facing, sprites |
| `tests/Isopixel.Tests/Sim/EntityColumnTests.cs` | zeroing on create and reuse, registration rules, 0 B create and destroy |
| `tests/Isopixel.Tests/Sim/EntityDefTests.cs` | parsing, defaults, float speeds, unknown clip, jog threshold, immobile |
| `tests/Isopixel.Tests/Sim/EntityBehaviourTests.cs` | call order, validation, binding errors, 0 B tick |
| `tests/Sample.Character.Tests/Sim/LocomotionTests.cs` | tour with stairs, flights, corner assist, facing filter, anim clock, aim |
| `tests/Sample.Character.Tests/Sim/WandererTests.cs` | seed determinism, stays out of walls, 0 B with 10,000 entities |

`tests/Isopixel.Tests/ArchitectureTests.cs` pins the references and the determinism flag. The regression gate compares the
`--tour` output with a baseline byte for byte (see [build, test, gates](../tooling/build-test-gates.md)). A running game can
be inspected and stepped through the [probe](runtime/probe.md).

## Code map

| File | Contents |
| --- | --- |
| `src/Isopixel.Sim/EntityStore.cs` | pool, columns, ids, render interpolation |
| `src/Isopixel.Sim/EntitySimulation.cs` | tick, collision, nudge, stairs, facing, animation, spawn |
| `src/Isopixel.Sim/EntityDefRegistry.cs` | `EntityBody`, `EntityDef`, parser |
| `src/Isopixel.Sim/IEntityBehaviour.cs` | the behaviour hook |
| `src/Isopixel.Sim/AnimationSet.cs` | clips and parser |
| `src/Isopixel.Sim/Facing8.cs` | 8-way facing |
| `src/Isopixel.Sim/WaypointWalker.cs` | waypoint steering |
| `samples/Sample.Character/Sample.Character/SimulationDriver.cs` | accumulator, latching, aim, interpolation, camera |
| `samples/Sample.Character/Sample.Character.Sim/SampleSim.cs` | creates, binds, validates |
| `samples/Sample.Character/Sample.Character.Sim/WandererBehaviour.cs` | sample behaviour |

Related articles: [world](world.md), [core](core.md), [persistence](persistence.md), [models](render/models.md),
[sprites and shaders](render/sprites-and-shaders.md), [items](../modules/items.md),
[sample](../samples/sample-character.md), [ADR 0008](../adr/0008-engine-modules-samples-layout.md),
[ADR 0010](../adr/0010-content-definitions.md).
