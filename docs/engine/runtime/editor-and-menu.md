# World editor, tile palette, start menu and desktop shortcut

The runtime ships a small in-game tile editor (brush, levels, undo, palette with icons). The sample composes it into a
builder mode and a start menu, and a script turns the menu into a macOS desktop app.

## What it is

Three engine types in `Isopixel.Runtime` form the editor: `WorldEditor` (brush input, undo history, hover outline,
palette window), `TilePalette` (groups of tiles) and `TileIcons` (tile pictures for ImGui). Everything that turns them
into a product lives in the sample: `BuilderGame` (`--builder`), `BuilderPlay` (walk the map being built), `MapFile`,
`MenuGame` (`--menu`) and `eng/make-shortcut.sh`.

This is a test tool for the engine (above all for buildings), not a general level editor.

## Why it exists

Buildings are hard to judge from hand-written terrain code: wall edges, corners, doors, windows, stairs and roofs need
to be placed, looked at and walked through quickly. The editor gives that loop without a separate application, which
matches the project's code-first rule that tools are ImGui windows inside the running game.

## Abstractions

| Type | Responsibility | Consumers |
| --- | --- | --- |
| `WorldEditor` | Turns input actions into world edits; `Selected`, `Level`, `ShowAbove`, undo and redo | Games |
| `TilePalette`, `TilePaletteGroup` | Named tile groups with pre-encoded labels | `WorldEditor` |
| `TileIcons : IDisposable` | One ImGui texture holding a cropped picture per tile | `WorldEditor` |

The editor needs a `GameContext`, a `WorldMap`, a `TileRegistry` and `WorldStats`. It registers the `tools.*` actions, so
it must be created during `Load` ([input](input.md)). The game calls `Update(camera)`, `DrawHover(camera)` and
`DrawPalette()`, and reads `Level` and `ShowAbove` when building the scene: these are view settings the editor stores but
does not apply.

## How it works

### Picking

The window cursor is scaled to device pixels, converted to art pixels with `IsoCamera.DeviceToWorld` and projected to
world coordinates at the edit level with `IsoProjection.ToWorld`. The floor of that is the cell. Inside the cell,
`fy < fx` (fractions of the cell) selects the north edge, otherwise the west edge. Walls in isopixel live on the north
and west edges of a cell, so these two cover every wall (see [world](../world.md)).

### Brushes and strokes

- `tools.brush1..9` select tile ids 1 to 9; `tools.cycle` steps through all ids, skipping gaps; `tools.bracket` moves the
  edit level within 0 to 7.
- While `tools.paint` is down, the brush is applied every frame at the cursor. A wall-shaped brush calls
  `WorldMap.SetWall` on the chosen edge, anything else `SetTile` on the cell. With `tools.erase` held the value is empty,
  so erasing with a wall brush removes walls and with a floor brush removes cells.
- A change is recorded only when the setter reports that something changed. Releasing paint closes the stroke.
- `tools.lamp` toggles a warm point light (colour 255, 190, 110, radius 8) on the cell, as its own undo step.

### Undo and redo

```mermaid
stateDiagram-v2
    [*] --> Idle
    Idle --> Stroke: paint down, first real change
    Stroke --> Stroke: further changes
    Stroke --> Idle: paint released, push stroke, clear redo
    Idle --> Idle: undo moves a stroke to redo
    Idle --> Idle: redo moves it back
```

A change stores kind (tile, wall, lamp), position, edge, value before and value after. Undo applies the `before` values in
reverse order; redo applies the `after` values forward; lamps are toggles and ignore both. The history holds 256
strokes. The keys are `tools.undo` with `tools.command` (Cmd or Ctrl), plus `tools.erase` (Shift) for redo. Every applied
change, including undo and redo, counts into `WorldStats.Edits`, which games use as the "unsaved" marker.
`ClearHistory` exists for the case where the world is replaced under the editor.

Only the editor's own edits are recorded. Changes made through the probe or by game code cannot be undone.

### Hover and palette window

`DrawHover` uses ImGui's background draw list (over the scene, under windows): a filled cell diamond for floors, or the
wall plane on the chosen edge for walls, white, or red while erasing. It draws nothing while the cursor is over a window.

`DrawPalette` draws the "Builder" window: brush name, cell, level and edge, a level slider, "Show levels above",
undo and redo buttons with the step count, key help and one collapsing header per palette group. The group holding the
brush is opened once. With `Icons` set, each row is twice the text line height with the picture before the name.

### Palette

`TilePalette.Parse` reads `{"schema":1,"groups":[{"name","tiles"}]}`. An unknown tile or a tile listed twice is a
`ContentException`. Tiles in no group are collected into a last group "Other", so a newly added tile never disappears
from the editor. Without a file the palette is built `ByShape`: floors, walls, stairs. Labels are encoded once to
null-terminated UTF-8. Inferred: this keeps the window from allocating strings every frame.

### Tile icons

`TileIcons.Load` decodes each tile's sprite PNG again (for walls, the north sprite), crops it to its opaque bounding
box, packs the pictures into a square sheet with `ShelfPacker` (256 px, doubling up to 4096, else it throws), shares
pictures used by several tiles, and uploads one `UiTexture` registered through `FrameRenderer.AddUiTexture`. `Draw` fits
and centres a picture in a square. `Dispose` waits for the GPU, removes the descriptor and destroys the texture.

The second texture exists because the sprite atlas is a 2D array image, which ImGui's shader cannot sample.

### The sample's builder

`--builder` runs `BuilderGame`: flat grass, a free camera, no player. It loads `builder-input.json` (left mouse paints,
right and middle drag, F5 saves, P plays, V switches the wall view), the sprites, the tiles, the palette file and icons.
The world is `WorldMap(SavedTerrain(FlatGround, saved))`: generated flat ground overlaid with saved chunks
([persistence](../persistence.md)). Sprite capacity is 262 144.

- **Map file.** `maps/builder.ipxmap` relative to the working directory, or `--map PATH`. Saved with F5 or the button,
  and automatically on quit when there are unsaved edits, so closing the window does not lose work. Save errors are
  reported in the window.
- **Wall view.** V cuts every wall of the edited level to threshold height, showing the floor plan with door and window
  outlines. It reuses the building interiors cutaway type through a small `IWallCut` that cuts everything
  ([building interiors](../../modules/building-interiors.md)).
- **Clear map.** A confirmed button empties the saved chunks, regenerates loaded chunks and drops the undo history. The
  file changes only on the next save.
- **Play test.** P drops a character on the free cell nearest the screen centre on the edited level
  (`BuilderPlay.Enter`), with the sample's movement, follow camera, visibility and 3D person at noon. P returns, leaving
  the editor on the level where the player stood. The simulation is created fresh on each entry over the builder's own
  world, so what was built is what is walked. The editor is not updated while playing.
- **Probe.** `map.info`, `map.save`, `map.clear`, `builder.play`, `builder.walls`, plus the roots `game`, `editor`,
  `saved` ([probe](probe.md)).

`--map PATH` without `--builder` loads the same map into the character game.

### Start menu

`--menu` runs `MenuGame`, an `IGame` that stands in for the real game until one is chosen:

```mermaid
sequenceDiagram
    participant H as GameHost
    participant M as MenuGame
    participant G as chosen game
    H->>M: Configure
    M->>G: Configure all three, take the largest sprite capacity
    H->>M: Load (splash already set up)
    H->>M: DrawTools: buttons set a choice
    H->>M: next Update
    M->>H: Input.ReopenRegistration
    M->>G: Load
    H->>M: Update, BuildScene, DrawTools are forwarded
```

The choices are Player (Demo town, or "My map", disabled until a map file exists), Builder and Quit. Splash, window and
GPU objects are set up once. The choice made inside the ImGui frame is applied at the start of the next update, not in
the middle of drawing. Until then the menu sets an empty view and hides the debug overlay (`ShowOverlay`). Only the
loaded game is disposed. There is no way back to the menu; the probe command `menu.choose` picks an entry.

The menu needed four runtime changes, each small and general: the streamer is read every frame, input registration can
be reopened, the window can be focused (an app started by a launcher can open behind others) and the overlay can be
turned off.

### Desktop shortcut

`eng/make-shortcut.sh [directory]` (macOS) writes `Isopixel.app`, by default on the Desktop. Its launcher script records
the repository path, prepends the Homebrew directories to `PATH` (Finder gives apps a short one and the build needs
`glslangValidator`), runs `CONFIG=Release eng/run.sh --menu --no-validation`, logs to `~/Library/Logs/Isopixel.log` and
shows an alert on failure. The icon is made from a sample block sprite with `sips` and `iconutil`. An existing bundle is
replaced only if its identifier shows this script made it. The app runs whatever is checked out and builds on every
start; rerun the script after moving the repository.

## Why this approach

**Editor in the runtime, builder in the sample.** Placing tiles with undo and a palette is useful to any game, so it is
engine code. Flat ground, saving policy, play testing and the menu are choices of one game.

**Strokes, not single cells, as undo steps.** One drag is one intent. Storing before and after values is cheap for tile
edits and avoids chunk snapshots. The cost is that only edits going through the editor are covered.

**A separate icon sheet instead of teaching ImGui array textures.** It costs a second decode of the PNGs at load and a
little GPU memory, and leaves BRUTAL's ImGui backend untouched.

**A menu that is itself an `IGame`.** The alternative, restarting the process per choice, would show the splash and
rebuild the device again. The cost is the registration reopening and configuring games that may never load.

**Shell script app bundle.** Inferred: the shortcut only has to start a checkout of a development project, so a bundle
around `eng/run.sh` is enough; a packaged, self-contained build is a different task.

## Invariants, limits and known debts

- Create the editor at load; dispose `TileIcons` before the renderer goes (the host disposes the game first).
- The editor reads the OS cursor from the window. The probe's `mouse` command moves only ImGui's mouse position, so it
  does not steer the brush.
- Number keys assume ids 1 to 9 exist. With a gap in that range a brush key could select an undefined id and the next
  lookup would throw. The sample's tiles are contiguous there.
- No rectangle fill, brush preview sprite, stair run brush or selection tools. A fuller map editor (rooms, buildings,
  entities, lights) is planned with the tools milestone (E8).
- After leaving a play test the probe still refers to the previous simulation until the next entry.
- The window title stays "Isopixel" when the builder is chosen from the menu.
- The launcher hard-codes the repository path and is macOS only.

## Tests and verification

- `TilePaletteTests` checks grouping, errors and that the sample's palette leaves no tile in "Other".
- Persistence round trips are covered by the persistence tests; the menu and builder are verified by running them, most
  conveniently through the [probe](probe.md) commands above.
- There are no automated tests of `WorldEditor` or `TileIcons`; both need a window and a device.

## Code map

| File | Contents |
| --- | --- |
| `src/Isopixel.Runtime/WorldEditor.cs` | Brush, undo, hover, palette window |
| `src/Isopixel.Runtime/TilePalette.cs` | Groups and labels |
| `src/Isopixel.Runtime/TileIcons.cs` | Icon sheet |
| `samples/Sample.Character/Sample.Character/BuilderGame.cs` | Builder mode |
| `samples/Sample.Character/Sample.Character/BuilderPlay.cs` | Play test |
| `samples/Sample.Character/Sample.Character/MenuGame.cs`, `MapFile.cs` | Start menu, map path |
| `samples/Sample.Character/assets/builder-input.json`, `defs/palette.json` | Builder content |
| `eng/make-shortcut.sh` | macOS desktop app |

Related: [runtime](README.md), [input](input.md), [persistence](../persistence.md),
[sample](../../samples/sample-character.md), [probe](probe.md).
