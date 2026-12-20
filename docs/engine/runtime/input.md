# Input actions

Games read named actions, not keys. Bindings come from JSON over runtime defaults, and `InputMap` updates the action
handles once per frame before the game's update.

## What it is

The input layer is three small types in `Isopixel.Runtime.Input`: `InputBindings` (what is bound to what), `InputMap`
(registered actions and their per-frame state) and an internal `IKeySource` (where raw state comes from). A game loads
its bindings, asks for handles at load and reads `Down`, `Pressed`, `Value`, `Step`, `X`, `Y` during the frame.

## Why it exists

Before E1 every control read GLFW itself: player input, inventory controls, the day clock, the camera controller, the
world editor and the Escape handler. Each had its own edge detection and its own check for ImGui capture, so keys leaked
into text fields in some places and not others, nothing could be rebound, scripted runs could be disturbed by the
keyboard, and the window had to be exposed to the game
([ADR 0011](../../adr/0011-input-actions.md)).

## Abstractions

| Type | Responsibility | Consumers |
| --- | --- | --- |
| `InputBindings` | Parsed, immutable map of action name to inputs; `RuntimeDefaults` | `InputMap`, `ContentLoader` |
| `InputBinding(Name, Kind, Codes)` | One action; `Codes` has one list per direction | |
| `InputActionKind` | `Button`, `Axis1` (prev, next), `Axis2` (up, down, left, right) | |
| `InputMap` (`GameContext.Input`) | Registration, per-frame update, scroll | Game, camera, editor |
| `InputButton` | `Down`, `Pressed` | |
| `InputAxis1` | `Value` (-1, 0, 1), `Step` (value on the frame it leaves 0) | |
| `InputAxis2` | `X` (right minus left), `Y` (down minus up), in screen directions | |
| `IKeySource` (internal) | `IsDown(code)`, `KeyboardCaptured`, `MouseCaptured` | GLFW, tests, probe |

Implementations of `IKeySource`: `GlfwKeySource` (the window and ImGui's capture flags), `ProbeKeySource` (a decorator
that adds injected input, see [probe](probe.md)) and a fake in the tests.

## How it works

### Binding files

```json
{ "schema": 1,
  "actions": {
    "run":  ["LeftShift", "RightShift"],
    "slot": { "axis1": { "prev": ["Comma"], "next": ["Period"] } },
    "move": { "axis": { "up": ["W"], "down": ["S"], "left": ["A"], "right": ["D"] } } } }
```

Input names are the case sensitive member names of GLFW's key enum plus `MouseLeft`, `MouseRight` and `MouseMiddle`.
Numbers are rejected even though `Enum.TryParse` would accept them. Unknown names, empty lists, missing directions and
duplicate actions are `ContentException`s (see [content](content.md)). Keys keep their GLFW code; mouse buttons are
offset by `MOUSE_BASE` = `1 << 16`, so one integer identifies any input.

### Precedence and defaults

The runtime's own actions are a JSON literal inside `InputBindings.RuntimeDefaults`, parsed by the same parser:

| Action | Default |
| --- | --- |
| `tools.pan` | WASD and arrows |
| `tools.drag` | left or middle mouse |
| `tools.paint` | right mouse |
| `tools.erase` | Shift |
| `tools.cycle` | Q / E |
| `tools.brush1` to `tools.brush9` | 1 to 9 |
| `tools.bracket` | `[` / `]` |
| `tools.lamp`, `tools.undo` | L, Z |
| `tools.command` | Cmd or Ctrl |
| `host.quit` | Escape |

A game's binding for an action replaces the default for that action only. So a game that says nothing about tools still
has them, and one that needs a different scheme rebinds what it must: the sample's builder moves `tools.paint` to the
left button and `tools.drag` to right and middle in `builder-input.json`.

### Registration

`Button`, `Axis1` and `Axis` return the same handle for every call with the same name. Registration fails fast:

- unbound action: `ContentException` naming the file and "has no binding (the game reads this action)";
- bound as another kind than requested: `ContentException`;
- same name already registered as another kind: `InvalidOperationException`;
- new name after the first `Update`: `InvalidOperationException`.

`ReopenRegistration()` lifts the last rule until the next `Update`. The start menu uses it to load a game after the
loop has begun. It does not forget handles or bindings already registered, so it supports loading one game, not
swapping games.

### Per frame

The host calls `Update` once, after the probe and before `game.Update`. For each button it asks the key source about
every bound code:

```text
raw     = any bound input held
down    = any bound input held whose device is not captured by ImGui
pressed = down and not raw_last_frame
```

The edge is computed against the raw state. If a key is held while ImGui has the keyboard and capture then ends, no
false "pressed" fires. An axis combines its buttons; `Step` fires only on the frame the axis leaves zero. With both
directions held the axis reads 0, so releasing one of them counts as leaving zero. Scroll wheel events are accumulated
by a window callback and published as `Scroll` for one frame.

Keyboard bindings follow `WantCaptureKeyboard`, mouse bindings follow `WantCaptureMouse`, so typing in a tool window
does not move the player and clicking a button does not paint a wall.

Nothing is allocated per frame: handles live in three arrays that are only resized at registration.

### Automation

With `HostOptions.Automation`, every action reads neutral and `Scroll` is 0. Scripted tours and captures cannot be
disturbed by whatever the person at the machine is doing. Injected probe input is ignored too.

### Quit is an event

`host.quit` is not read through a handle. The host's key callback asks `InputMap.IsBound(QUIT, key)` on each press, so
it works during the splash and in automation runs. It only considers button actions and key codes: a mouse button
cannot quit, and an injected probe key press does not either (the probe has its own `quit` command). See the quit
dialog in [runtime](README.md).

### The sample's actions

`assets/input.json` binds `move`, `run`, `aim`, `follow`, `occlusion`, `time`, `grab`, `drop` and `slot`.
`assets/builder-input.json` binds `tools.paint`, `tools.drag`, `map.save` (F5), `builder.play` (P), `builder.walls` (V)
and the movement and play actions.

## Why this approach

**Actions with handles, not string lookups or events.** A handle is resolved once; reading it is a field access with no
allocation. Events would need ordering rules relative to the frame. The cost is the registration window.

**Fail at load.** A missing or mistyped binding stops the game at startup with the file name, not at the first time
someone presses the key.

**Runtime defaults written as JSON.** The defaults go through the same parser and validation as game files, and they
document the format in place.

**Capture handled once.** Moving the check into `InputButton` changed behaviour on purpose: controls that previously
ignored capture now read neutral while a text field has the keyboard. Two related changes came with E1: the edges of
grab and drop use last frame's raw state, and pressing both brackets no longer steps the level up.

**Deferred.** A user bindings file over the game's, a rebinding UI and gamepads are part of the UI milestone (E7).

## Invariants, limits and known debts

- One `Update` per frame; handle values are stable for the whole frame.
- No chords or modifiers in bindings. Combinations are written in code (the editor reads undo together with
  `tools.command` and `tools.erase`).
- Two actions may share a key; nothing detects conflicts. In the builder, Shift is both `run` and `tools.erase`, which is
  harmless because the editor is not updated while playing.
- Reading `Cursor` position is not part of the action layer; camera and editor read it from the window.
- The key behaviour was verified by unit tests and smoke runs. The E1 report records that an interactive key-by-key
  check was not performed, because synthetic key events needed accessibility access that was not granted.

## Tests and verification

`tests/Isopixel.Tests/Input/InputMapTests.cs` uses a fake key source: parsing and rejection, the shipped files covering
the sample's actions, unbound and wrong-kind errors, the pressed edge, captured keys, mouse versus keyboard capture, axis
combination and step, neutral automation, scroll, quit binding and game precedence, reopened registration and a
zero-allocation frame.

## Code map

| File | Contents |
| --- | --- |
| `src/Isopixel.Runtime/Input/InputBindings.cs` | Format, parser, defaults, code and name mapping |
| `src/Isopixel.Runtime/Input/InputMap.cs` | `InputButton`, `InputAxis1`, `InputAxis2`, `InputMap` |
| `src/Isopixel.Runtime/Input/GlfwKeySource.cs` | GLFW and ImGui capture |
| `src/Isopixel.Runtime/Probe/ProbeKeySource.cs` | Injected input |
| `samples/Sample.Character/assets/input.json`, `builder-input.json` | Sample bindings |

Related: [runtime](README.md), [content](content.md), [editor and menu](editor-and-menu.md), [probe](probe.md),
[ADR 0011](../../adr/0011-input-actions.md).
