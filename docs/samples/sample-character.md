# Sample.Character: the reference sample

`Sample.Character` is the executable that composes the engine and all modules into a walkable demo town, and
`Sample.Character.Sim` is its deterministic half. The sample is not a game: it exists to prove engine features, to be
driven by scripts, and to be measured by the regression gate.

## 1. What it is

Two projects under `samples/Sample.Character/` plus their content:

| Project | Kind | References | Holds |
|---|---|---|---|
| `Sample.Character.Sim` | library, deterministic, AOT compatible | Core, World, Sim, Modules.Items | terrain, demo town, scenarios, wanderers, item scatter |
| `Sample.Character` | executable | all of engine (Core to Runtime), all 9 module projects, `Sample.Character.Sim`, ImGui | game classes, input, camera glue, scripted runs |
| `assets/` | content | copied next to the executable as `assets/` | definitions, input bindings, placeholder sprites, one model |

Both projects use the root namespace `Sample.Character`. `Program` picks one of three `IGame` implementations:

- `CharacterGame` (default): the player in the generated world, the demo town or a builder map.
- `BuilderGame` (`--builder`): god mode over flat grass, used to author map files.
- `MenuGame` (`--menu`): a start menu that hands over to one of the two above.

### What each part proves

| File | Engine or module capability it exercises |
|---|---|
| `TerrainGenerator` | `ITerrainGenerator`: chunk content as a pure function of seed and coordinates, multi-level buildings, lamps |
| `DemoTown` | a fixed, known scene for visibility, camera and tour tests |
| `ViewScenarios` | reproducible viewpoints for captures and occlusion audits |
| `WandererBehaviour` | `IEntityBehaviour`, custom entity columns, behaviour without allocations |
| `ItemScatter` | `Modules.Items` and entities that are not actors |
| `FlatGround` | a second generator: the engine does not assume procedural terrain |
| `CharacterGame` | composition of host, world, sim, renderer and every module |
| `SimulationDriver` | fixed step simulation under a variable frame rate, input latching, visibility and camera glue |
| `PlayerInput` | input actions (ADR 0011) and the screen to world direction mapping |
| `DayClock` | scene light and entity light driven by time of day |
| `InventoryControls` | item actions and an ImGui window on top of the module |
| `TileSprites` | binding of content tile definitions to `ChunkMeshCache` |
| `TestScene` | raw sprite throughput, without world or streaming |
| `MotionTrace` | numeric camera smoothness, measured in device pixels |
| `BuilderGame`, `BuilderPlay`, `MapFile` | `WorldEditor`, `Persistence` (save and load), play testing |
| `MenuGame` | several games in one process behind one host |

## 2. Why it exists

The repository builds an engine (see [ADR 0006](../adr/0006-engine-not-game.md)). The accepted rules are that a
feature enters the core when at least two genres would need it, that a milestone is done only when a sample uses the
feature and headless tests cover it, and that each new genre gets its own sample. Without a sample:

- the public API of `Runtime`, `World`, `Sim` and the modules would have no consumer, so it would drift toward
  whatever the engine authors imagine;
- the regression gate would have nothing to run: the tour, the scenario captures and the smoke runs all execute this
  executable;
- game concepts would creep back into the engine. The prototype was framed as a survival game and that framing leaked
  into a closed `EntityKind` enum, a visibility system for exactly one player and a 571 line client. The sample is the
  place where such specifics now live.

The samples stay in the same repository as the engine because the engine API still changes often and the gates run
on the sample.

## 3. Abstractions

### Contracts the sample implements

| Type | Contract | Consumed by |
|---|---|---|
| `CharacterGame`, `BuilderGame`, `MenuGame` | `IGame` (`Isopixel.Runtime`) | `GameHost` |
| `TerrainGenerator`, `FlatGround` | `ITerrainGenerator` (`Isopixel.World`) | `WorldMap`, streamer |
| `WandererBehaviour` | `IEntityBehaviour` (`Isopixel.Sim`) | `EntitySimulation` |
| `BuilderGame.Thresholds` (private) | `IWallCut` | `ChunkMeshCache.Collect` |

The `IGame` lifecycle is `Configure` (before the GPU exists), `Load`, then per frame `Update`, `BuildScene`,
`DrawTools`, and at the end `WriteReport` and `Dispose`. The host side is described in
[runtime](../engine/runtime/README.md).

### Public and internal types of the sim half

- `DemoHouse` (record struct: `X`, `Y`, `Width`, `Depth`, `Floors`, `DoorX`) and `DemoTown` (`House(i)`, `Build`, `Tour`,
  start constants).
- `TerrainGenerator`: `Generate(Chunk)` and `PlaceHouse(world, x, y, width, depth, floors, doorX)`, the second used by
  the demo town to stamp hand placed houses with the same construction code.
- `ViewScenario` (`Name`, `X`, `Y`, `Level`, `Facing`, `Hour`) and `ViewScenarios.Get(name)`.
- `SampleSim.Create`: builds an `EntitySimulation`, binds the behaviour name `wanderer` and validates the definitions.
  The executable and the headless tests call the same method, so they simulate the same thing.
- `ItemScatter.Around`, `FlatGround`.

## 4. How it works

### 4.1 Startup

`Program` parses in two stages: `HostOptions.Parse(args, rest)` takes host flags and leaves the rest, in order, to
`SampleOptions.Parse(rest)`. The sample's `Automation` property (`--tour` or `--scenario`) then sets `NoSplash`,
`FixedStep` (1/120 s) and `Automation` on the host options, so the host never learns sample flags
([ADR 0009](../adr/0009-app-host-and-splash.md)).

```mermaid
flowchart TD
  P["Program"] -->|--menu| M["MenuGame"]
  P -->|--builder| B["BuilderGame"]
  P -->|otherwise| C["CharacterGame"]
  M -->|Player| C
  M -->|Builder| B
  B -->|P key| BP["BuilderPlay"]
  C --> H["GameHost: window, Vulkan, streaming, captures, smoke report"]
  B --> H
  M --> H
```

### 4.2 CharacterGame: load order

`Configure` only chooses the sprite capacity: 262144 for the world, or enough for the stress grid (at least 65536).

`Load` composes the engine in this order, which matters where noted:

1. Input bindings (`input.json`) and the sprite manifest (`sprites.json`). Manifest order fixes the atlas pages.
2. Tile definitions (`TileSprites.Load`), item definitions, atlas regions for item icons.
3. World: `TerrainGenerator`, or with `--map` a `SavedTerrain` over `FlatGround` (the map file must exist). With
   `--town` (and no map, no stress) `DemoTown.Build` stamps the block and moves the default start tile to (20, 39).
4. `ChunkMeshCache`, `context.UseWorld(world, meshes, evict)` so the host streams it. `world.Reserve(24)` and
   `meshes.Reserve(24, 2048)` fill pools so that walking into new ground does not allocate.
5. Animations, entity definitions (`person`, `wanderer`, `item_stack`), `EntityStore` with capacity
   `max(1024, entities + 16)`, `SampleSim.Create` (registers the wanderer column, so it must precede any entity),
   item columns, sprite builders, `Inventory` with 12 slots.
6. The skinned person: `GlbReader`, `AnimationPalette` at 30 fps, `ModelRenderer` (65536 instances),
   `ModelInstanceBuilder` and `EntityPose`.
7. `PlayerInput` (following is off under `--fly`), then `SpawnEntities`: preload the chunks, spawn the player with
   `SpawnNear`, place wanderers by hash within `--spread` tiles (default `max(24, 2 * sqrt(n))`). `ItemScatter` puts
   loot within 30 tiles of the start on 3 percent of cells.
8. `DayClock`, `EntityLight`, `SimulationDriver`, camera start, `CameraController`, `WorldEditor`,
   `VisibilityPanel`, and for the tour a `WaypointWalker` with a `MotionTrace`.
9. Probe registration (section 4.11).

The default zoom is the integer zoom step nearest to `1.5 * max(1, contentScale)`, so a Retina display gets 3.
Scripted runs start the camera already centred on the player's chest (`PlayerOccluder.CHEST_HEIGHT`), so frame N does
not depend on how a follow camera converged.

### 4.3 CharacterGame: one frame

```mermaid
sequenceDiagram
  participant H as GameHost
  participant G as CharacterGame
  participant D as SimulationDriver
  H->>G: Update
  G->>G: day clock, camera keys, scripted steering (walk, tour, probe)
  G->>D: Advance (fixed 60 Hz ticks, camera follow)
  G->>G: fly, motion trace, editor, scripted edits
  H->>H: stream chunks at the snapped camera origin
  H->>G: BuildScene
  G->>D: UpdateVisibility (ViewCut)
  G->>G: chunk meshes, entities, items, SceneView, audit, sight mask
  H->>G: DrawTools (visibility panel, inventory)
```

Points that are not obvious from the diagram:

- All scripted movement goes through `PlayerInput.Scripted`, a pair of screen directions (right, down). The tour
  converts its world steering vector with `((x - y) / 2, (x + y) / 2)` and closes the window when the walker is done.
- Under automation there is no camera input, no mouse aim (the mouse position passed to the driver is NaN), no
  editor and no inventory keys.
- `BuildScene` collects chunk meshes with a `ViewCutLevels` (hidden storeys per building) and `CutawayWalls` (lowered
  walls). Entities and items are cut per building through the view cut, so their level limit is the top level.
- `SceneView` carries the origin, zoom, depth bias around the camera centre, day light, the see-through hole from
  `SimulationDriver.Occluder()`, the level above which the scene is dimmed, the aim cursor and wall thickness.
- The sight mask is set only when the visibility sight stage is enabled.

See [character visibility](../modules/character-visibility/README.md), [building interiors](../modules/building-interiors.md),
[fog of war](../modules/fog-of-war.md) and [chunk meshing](../engine/render/chunk-meshing-and-wall-cut.md) for the stages themselves.

### 4.4 SimulationDriver and PlayerInput

The simulation ticks at 60 Hz (`EntitySimulation.TICK_SECONDS`). The driver accumulates frame time, runs at most 8
ticks per frame and drops the rest of a backlog, so a stall does not turn into a spiral of catch-up ticks. A key
tapped between two ticks is latched so the next tick still sees it. `Alpha` is the interpolation factor used by the
builders. Before each tick the driver sets the player's intent, running flag and aim. It also runs the visibility
system while the camera follows (disabled in free camera), produces the see-through occluder at chest height and moves
the camera through the character camera module ([character camera](../modules/character-camera.md)): snap when follow
is switched on, then follow with velocity, plus aim pan.

`PlayerInput` reads the actions `move`, `run`, `aim`, `follow` and `occlusion` and maps screen directions to world axes:
screen right is world (+x, -y), screen down is world (+x, +y). `F` toggles follow: with follow off the player stands
still and the movement keys pan the camera. Under automation no key is read and intent comes only from `Scripted`.

### 4.5 Terrain generator

`TerrainGenerator` is a pure function of seed and tile coordinates. Chunks therefore come out identical whatever
order they are generated in, and an evicted chunk can be rebuilt exactly. The generator once scattered solid blocks over
the ground; they were removed after a playtest, where they read as grey and yellow bumps (M7.6).

| Layer | Rule |
|---|---|
| Ground | value noise at scale 1/12 (bilinear, smoothstep): below 0.28 dirt, above 0.72 stone, else one of three grass variants by hash |
| Lakes | second noise at scale 1/22: water below 0.30, sand below 0.345 |
| Dry spawn | no water for x and y in [-24, 48), and none within 3 tiles of a house |
| Houses | one candidate per 40 x 40 lot, 40 percent of lots; lot (0, 0) stays empty |
| House size | width 6 to 10, depth 5 to 8, 1 or 2 floors, door position hashed |

A house is built the same way whether it comes from the lot rule or from `PlaceHouse`:

- wooden floors on levels 0 to `Floors` (the roof is a floor on the top level);
- stairwell cells left open on the level they climb to;
- switchback flights along the north wall: flight k lies on row `Y+1+k` over `X+1..X+3`, climbing +x for even k and -x
  for odd k; each flight rises one storey (2.45 m) over three cells;
- north and south walls with the door on level 0 and windows where `offset % 3 == 2`, never next to the door;
- a non solid corner post at the south east, a special brick head at the north west;
- a partition wall with a door for houses 8 tiles wide or more;
- one warm lamp per storey in the middle of the house.

`PlaceHouse` accepts 1 to 6 floors and throws `ArgumentOutOfRangeException` when the footprint cannot hold the stairs
(width at least `max(floors + 4, 7)`, depth at least `max(4, floors + 1)`). The stamped cells are written as edits
of generated chunks, which the streamer never evicts, so hand placed houses stay loaded.

### 4.6 Demo town

A 3 x 3 block of nine houses inside the empty spawn lot, with a pitch of 12 tiles starting at tile (2, 2). Storey
counts are `2 4 1 / 3 1 4 / 2 3 2` in row order, widths 8 to 10, depths 7 to 8, every door in the south wall. The
player starts at (20, 39), south of the block. The mix of heights is what gives the visibility code something to do:
tall houses stand between the camera and streets behind them.

### 4.7 Wanderers and items

`WandererBehaviour` keeps one column `wanderer.thinkAt` (the tick of the next decision), registered in its
constructor, so it must be created before the first entity. Each decision picks one of 12 options from
`Hashing.Hash2(index, tick, seed ^ salt)`: eight compass directions or standing still (4 of 12). The next decision
comes 0.5 to 3 s later. A wanderer that wanted to move but did not rethinks on the next tick. No
`System.Random` is involved (it is a banned symbol in deterministic projects, see
[build, test, gates](../tooling/build-test-gates.md)).

`ItemScatter.Around(sim, columns, items, cx, cy, radius, percent, seed)` walks a square of cells; a hash below `percent`
picks level 0 or else level 1 if it is standable and free, then an item id and an amount from the same hash. Loot
exists only around the start, not per streamed chunk. See [items](../modules/items.md).

### 4.8 Day clock

`DayClock` turns real time into an hour of day: a full day takes `--day-seconds` (600 by default, 0 freezes), the start
is `--hour` (9), and holding `T` runs 2 game hours per second. The hour drives `SceneLight.AtHour` for the scene and
`EntityLight` for entities. It is a presentation clock: not saved, not replayed, and independent of simulation ticks
(a code comment defers moving it into world state to milestone M9).

### 4.9 View scenarios

Seven fixed viewpoints in the demo town. Facing is a `Facing8` index (0 is +x, 1 is +x+y, 2 is +y, 6 is -y).

| Name | Tile, level, facing | Situation |
|---|---|---|
| `inside` | (19, 30), 0, 1 | inside house 7 |
| `upper` | (19, 30), 1, 1 | upper floor of the same house |
| `behind4` | (30, 12), 0, 1 | street behind the 4 storey house 5 |
| `street` | (20, 24), 0, 1 | between houses |
| `doorway` | (19, 33), 0, 6 | in front of house 7's door, facing in |
| `stairs` | (15, 27), 0, 0 | at the foot of a flight |
| `peek` | (16, 33), 0, 6 | looking in from outside the south wall |

All run at hour 12. `--scenario NAME` forces town mode, no wanderers, that tile and facing, a frozen clock, zoom 2
(unless `--zoom` is given) and automation. An unknown name throws.

### 4.10 Scripted tour and motion metrics

`DemoTown.Tour` is a route of 22 waypoints at cell centres: through house 7's front door, into the east room, through
the partition door into the west room, up the stairs, around the upper floor, back down and out, then along the street
behind house 5. `--tour` walks it with `Isopixel.Sim.WaypointWalker` (arrival radius 0.12 tiles; a waypoint not reached
within 2 s of no progress is skipped and counted). The run starts at (19, 36), at noon, without wanderers, at zoom 2.

`MotionTrace` records per frame the snapped view origin and the player's screen position in device pixels. Jerk is the
second difference of a position: 0 for constant velocity. The report gives camera jerk p50, p99 and max, the number
of direction reversals, player on screen jerk, the largest distance of the player from screen centre, and the frames
of the first eight spikes above 4 px:

```
tour: done at waypoint 22, skipped 0 (), 6253 frames, ...
motion: spikes [] frames 6253, camera jerk px p50 1.00 p99 1.41 max 2.24, reversals 9; player on screen jerk
px p50 0.00 p99 0.00 max 0.00; player off centre max 40 px
```

(Recorded 2026-12-17 on an Apple M1 Pro, MoltenVK 1.4.2, fixed step 1/120 s; each report line is a single line.)
A residual jerk of about 1 px is expected: the world scrolls about 2.6 px per frame and is snapped to whole pixels.

History behind the metric: the first walker run reached 20 of 21 waypoints with player jerk p99 32.58 px (max
100.12). Height interpolation on stairs brought it to 1.69 (max 17.38), and the camera and stair rework to 22 of 22
waypoints with p99 1.41 (max 5.10); the remaining 4 to 5 px spikes came at the start and end of a climb.

### 4.11 Audit line and probe

On the audit frame (`--capture`) the game emits one line:

```
audit scenario=.. player=.. player_nohole=.. probes=.. probe_count=.. cut=.. hidden=.. upper=.. collapsed=.. sprites=..
```

| Field | Meaning |
|---|---|
| `player`, `player_nohole` | visible share of the player's silhouette with and without the see-through hole |
| `probes`, `probe_count` | average visible share of imaginary people on standable cells of a grid from -4 to 4 in steps of 2; one the visibility rules would hide counts 0 |
| `cut` | sprites drawn cut down or partly transparent (`OcclusionAudit.CountCut`) |
| `hidden` | instances of on-screen chunks left out for being above the draw level |
| `upper` | drawn sprites whose cell level is above the player's level |
| `collapsed` | buildings collapsed by the view cut |
| `sprites` | sprites in the batch |

With `--probe` the sample exposes `game`, `sampleOptions`, `tuning`, `driver`, `visibility`, `playerInput`, `dayClock` and
`editor`, registers tiles and simulation, and adds the commands `player` (state) and `player.walk` (walk screen
directions for N frames, default 60, reply when done). The builder adds `map.info`, `map.save`, `map.clear`,
`builder.play` and `builder.walls`; the menu adds `menu.choose`. See [probe](../engine/runtime/probe.md).

### 4.12 Builder mode and map file

`BuilderGame` runs on `FlatGround` (level 0 is all `grass_a`) with no player, NPCs or visibility, a free camera, noon
light and its own bindings (`builder-input.json`). The runtime's `WorldEditor` does the editing
([editor and menu](../engine/runtime/editor-and-menu.md)); the sample supplies the palette (`defs/palette.json`), tile
icons and the initial brush `wall_brick`.

Persistence works like this ([persistence](../engine/persistence.md)):

1. `MapFile.Load(path, tiles, mustExist)` returns `SavedChunks`, empty when the file is absent (the builder) or throws
   `FileNotFoundException` when it is required (`--map`).
2. The world's generator is `SavedTerrain(FlatGround, saved)`: saved chunks are laid over generated ground, so an
   evicted chunk comes back from the snapshot.
3. Save runs `StoreModified(world)` and `WorldSave.WriteFile` (through a temporary file). It happens on `F5`, the Save
   button, the probe command and on quit when there are unsaved edits.
4. Clear map (with a confirmation) empties the saved chunks, regenerates the loaded ones and drops undo history; the
   file changes only at the next save.

The default path `maps/builder.ipxmap` is relative to the working directory and ignored by git.

The wall view (`V`) passes an `IWallCut` that lowers every wall of the edited level to the threshold stub, which shows
the floor plan. `P` starts `BuilderPlay`: a fresh `EntityStore` and simulation, the player spawned near the camera
centre on the edited level, 3 x 3 chunks preloaded, follow camera and visibility, no wanderers, items or clock. `P`
again returns to the builder. All input actions, including the play ones, are registered at load because the host
accepts no new actions once frames run.

`eng/run.sh --map PATH` walks a saved map in `CharacterGame` instead: flat ground plus the saved chunks, no demo town.
Edits made there with the debug editor are not saved.

### 4.13 Menu

`MenuGame` creates all three games during `Configure` and reports the largest sprite capacity of them, since GPU
buffers are sized once. The screens are Player (Demo town, My map: disabled while `maps/builder.ipxmap` is missing,
Back), Builder and Quit. The chosen game loads at the start of the next `Update`, after
`context.Input.ReopenRegistration()` so it can register its actions. The debug overlay stays off until a game is
loaded. `eng/make-shortcut.sh` builds a macOS desktop application that launches the menu.

### 4.14 Controls

| Keys | Character sample | Builder |
|---|---|---|
| WASD, arrows | walk (follow) or pan (free) | pan |
| Shift | run | erase with left mouse |
| Space | aim | (play test) aim |
| F, O | follow camera, see-through hole | (play test) same |
| T | run time fast | |
| G, H, comma, period | pick up, drop, previous and next slot | |
| left or middle drag, wheel | pan (free), zoom in whole steps | right or middle drags, wheel zooms |
| mouse edit | right button places, Shift erases | left button places, Shift erases |
| 1 to 9, Q, E, [, ], L | brush, cycle, level, lamp | same |
| Cmd or Ctrl + Z (Shift) | undo (redo) | same |
| F5, P, V | | save, play, wall view |

Tool actions such as painting and zooming come from the runtime defaults; see [input](../engine/runtime/input.md).

### 4.15 Command line flags

Host flags (`--smoke-frames`, `--smoke-resize`, `--present`, `--validation`, `--no-validation`, `--no-splash`, `--capture`,
`--capture-frame`, `--capture-dir`, `--capture-every`, `--stock-imgui-platform`, `--probe`, `--probe-port`) belong to
`HostOptions`. Sample flags:

| Flag | Default | Effect |
|---|---|---|
| `--town` | off | demo town, start south of it |
| `--seed S` | 1 | terrain, wanderer and item seed |
| `--entities N` | 24 | wanderers |
| `--spread T` | grows with N | wanderer spawn radius; small values make a crowd |
| `--start-tile X,Y` | 16,16 | player and camera start |
| `--zoom Z` | by content scale | zoom step |
| `--hour H`, `--day-seconds S` | 9, 600 | clock |
| `--entity-sprites` | off | 2D sprites instead of 3D models |
| `--keep-chunks` | off | never evict, so far entities keep simulating |
| `--walk` | off | loop up, right, down, left, 1.5 s each |
| `--fly` | off | camera flies diagonally to stress streaming |
| `--edits N` | 0 | N random tile edits per frame, to stress mesh rebuilds |
| `--stress N`, `--stack S` | off, 1 | synthetic sprite grid, no streaming |
| `--scenario NAME`, `--tour` | off | automation runs |
| `--builder`, `--map PATH`, `--menu` | off | modes |

Conflicts throw `ArgumentException`, as does any unknown argument: `--builder` with `--tour`, `--scenario` or
`--stress`; `--map` with those or `--town`; `--menu` with any mode flag.

### 4.16 Content files

| File (under `assets/`) | Content |
|---|---|
| `sprites.json` | the atlas manifest: every PNG in `test/` in a fixed order, and the model `person` |
| `input.json`, `builder-input.json` | action bindings |
| `defs/tiles.json` | tiles up to id 85; ids 26 to 85 are tiles derived from Kenney textures; walls name their west, corner and post sprites |
| `defs/palette.json` | builder palette groups |
| `defs/entities.json` | `person` (walk 1.5, run 3.5 tiles per second, jog from 2.6), `wanderer` (same, with behaviour), `item_stack` (immobile, no body) |
| `defs/animations.json` | `person_idle`, `person_walk`, `person_jog` clips with reference speeds |
| `defs/items.json` | apple, plank, can, key with stack sizes |
| `models/person.glb` | rigged placeholder person |
| `test/*.png` | generated placeholder sprites |

PNG files and the model are produced by the generators in `eng/` (see
[build, test, gates](../tooling/build-test-gates.md)). Schema rules are in [content](../engine/runtime/content.md) and
[ADR 0010](../adr/0010-content-definitions.md).

## 5. Why this approach

| Decision | Chosen | Rejected or alternative | Cost |
|---|---|---|---|
| Sample split | Sim library plus executable, mirroring modules | one executable | two projects; the gain is that headless tests reference the simulation without Vulkan and the bans on nondeterminism apply |
| Location | samples in the engine repository | a separate repository | the sample cannot lag behind, but sample churn is in engine history |
| World and scenarios | procedural terrain plus a hand placed town built by the same house code | a hand authored map | town content lives in C#; moving it to JSON was deferred to the editor milestone (E8), because a hand written town would churn twice and risk the byte identical gate |
| Scripted walk | `DemoTown.Tour` run by the engine's walker | a manual keyboard walk-through | the route must be maintained with the town; a headless test walks it |
| Hermetic automation | no live input, fixed step, streaming without time budget | read input during scripted runs | needed because a tour disturbed by window switching once took 3431 frames instead of 6253 (the tour read live keys and Shift meant run) |
| 3D people, 2D world | skinned model as default, `--entity-sprites` as alternative | pre-rendered directional sprites | a second renderer path; chosen for a Project Zomboid style look |
| Day clock in the sample | presentation only | part of world state | not saved or replayed |
| Loot | scattered once around the start | per chunk generation | per chunk loot belongs with persistence |
| Builder | a sample mode over flat ground with a map file | an engine editor application | a test tool for buildings; no rectangle fill |

Inferred: `MenuGame` composes existing `IGame` classes and delegates to them, instead of adding scene switching to the
host, because it needs no new engine API. The price is that all modes are constructed up front and input registration
has to be reopened.

## 6. Invariants, limits and known debts

Invariants:

- Generation depends only on seed and coordinates.
- `WandererBehaviour` is registered before the first entity.
- Automation reads no live input. A new input read in `CharacterGame` must be guarded by `Automation`, or captures and
  the tour stop being reproducible.
- Call order in `Load` and `Update`, atlas order and report text are observed by the gate: changing them changes the
  baseline.
- Every definition file has schema version 1 and unknown properties are errors.

Limits and debts:

- Single player, one see-through hole, one visibility viewer. Multiple viewers and factions are open questions for the
  next milestone.
- The day clock is not part of saved state. Maps save tiles, walls and lamps only: no entities, items or time.
- `CharacterGame` has no save path, so edits there (including on `--map`) are lost.
- `CharacterGame` carries an orphaned XML comment about PNG load order above `Audit` (that code moved to
  `ContentLoader`).
- The XML comment of `TerrainGenerator` lists only part of the required tile names (it lacks head, window, the `-x`
  stairs, sand and water).
- The XML comment of `SampleOptions` describes `--menu` and `--map` in one garbled sentence.
- The demo town's house 7 and house 5 coordinates are repeated in scenarios, tour and tests; moving the town means
  updating all of them.
- Scripted gates do not press real keys. The by-hand key check after input actions replaced raw keys (E1) was still
  outstanding when that milestone closed.

## 7. Tests and verification

`tests/Sample.Character.Tests` runs headless (it includes the CPU atlas built from the real manifest):

| Tests | What they pin |
|---|---|
| `World/*` (world, buildings, structure map, view cut, vision, flat ground) | generation is deterministic and order independent, lakes never flood spawn or houses, every generated door and staircase is walkable |
| `World/ViewScenarioTests` | all seven viewpoints are standable and inside or outside as claimed |
| `Sim/LocomotionTests` | the tour walks without skips, flights are entered only by their ends, height interpolates on stairs |
| `Sim/WandererTests` | same seed gives the same run, nobody ends inside a solid, 10000 wanderers allocate nothing |
| `Sim/ItemTests` | inventory, pickup, drop, deterministic scatter |
| `Render/RoomOcclusionAuditTests` | in every room cell of every house, on every storey and all 8 facings the player is at least 98 percent visible without the hole (11,696 views when introduced, of which 6,660 failed before the cutaway fix) |
| `Render/HouseExitTests`, `PresentationTests`, `VisibilitySystemTests` | cutaway on leaving, turn and fade timing, the pipeline including 0 B while walking |
| `Render/SpriteManifestTests` | manifest order equals the earlier ordinal file order, each PNG listed once |

End to end, the gate runs the tour twice, the seven scenario captures and four smoke runs (see
[build, test, gates](../tooling/build-test-gates.md)).

## 8. Code map

All paths are under `samples/Sample.Character/`.

| File | Content |
|---|---|
| `Sample.Character.Sim/TerrainGenerator.cs` | noise ground, lakes, houses, stairs, lamps |
| `Sample.Character.Sim/DemoTown.cs` | nine houses, start tiles, tour route |
| `Sample.Character.Sim/ViewScenarios.cs` | the seven viewpoints |
| `Sample.Character.Sim/WandererBehaviour.cs` | wanderer AI |
| `Sample.Character.Sim/SampleSim.cs` | simulation factory shared with tests |
| `Sample.Character.Sim/ItemScatter.cs` | loot around a point |
| `Sample.Character.Sim/FlatGround.cs` | flat grass generator |
| `Sample.Character/Program.cs` | option parsing and mode choice |
| `Sample.Character/CharacterGame.cs` | composition, frame, audit, probe, spawn |
| `Sample.Character/SampleOptions.cs` | flags |
| `Sample.Character/SimulationDriver.cs` | fixed step, visibility, camera glue |
| `Sample.Character/PlayerInput.cs` | actions to intent |
| `Sample.Character/TileSprites.cs` | tile definitions to sprite regions and meshes |
| `Sample.Character/DayClock.cs` | hour of day |
| `Sample.Character/InventoryControls.cs` | grab, drop, inventory window |
| `Sample.Character/MotionTrace.cs` | jerk metrics |
| `Sample.Character/TestScene.cs` | stress grid |
| `Sample.Character/BuilderGame.cs`, `BuilderPlay.cs`, `MapFile.cs` | builder, play test, map path and load |
| `Sample.Character/MenuGame.cs` | start menu |
| `assets/` | content, see section 4.16 |

Related articles: [runtime](../engine/runtime/README.md), [content](../engine/runtime/content.md),
[input](../engine/runtime/input.md), [editor and menu](../engine/runtime/editor-and-menu.md),
[probe](../engine/runtime/probe.md), [world](../engine/world.md), [sim](../engine/sim.md),
[persistence](../engine/persistence.md), [render](../engine/render/README.md),
[character camera](../modules/character-camera.md), [items](../modules/items.md),
[build, test, gates](../tooling/build-test-gates.md), [ADR 0006](../adr/0006-engine-not-game.md),
[ADR 0008](../adr/0008-engine-modules-samples-layout.md), [ADR 0011](../adr/0011-input-actions.md),
[ADR 0012](../adr/0012-engine-probe.md).
