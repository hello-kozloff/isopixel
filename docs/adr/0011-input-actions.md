# 0011: Input actions owned by Isopixel.Runtime

Status: accepted (2026-12-17, decision 4 of docs/plans/E1-data-driven-content.md; implemented in E1)

## Context

Before E1 every control read GLFW keys itself: `PlayerInput`, `InventoryControls` and `DayClock` in the sample,
`CameraController`, `WorldEditor` and the Escape callback in the runtime, each with its own edge detection and ImGui capture
check. `GameContext` exposed the GLFW window, so any game could depend on GLFW.

## Decision

**The runtime owns input.** `Isopixel.Runtime.Input.InputMap` (`GameContext.Input`) holds named actions. A game registers
the actions it reads at load and keeps the handles: `InputButton Button(name)` (`Down`, `Pressed`), `InputAxis1
Axis1(name)` (prev, next: `Value`, `Step`), `InputAxis2 Axis(name)` (up, down, left, right: `X`, `Y`). Registering after
the first frame, an action without a binding or one bound as another kind is an error. The runtime updates every handle
once per frame, before the game's update; scroll is accumulated from the window event into `InputMap.Scroll`.

**Bindings are content.** `assets/input.json` (schema 1) maps action names to inputs: a list for a button,
`{ "axis": {...} }` or `{ "axis1": {...} }` for axes. Input names are the member names of GLFW's key enum (case sensitive)
and `MouseLeft`, `MouseRight`, `MouseMiddle`; an unknown name or an empty list is a `ContentException`.
`ContentLoader.LoadInput(context)` reads the file and has the map use it. The runtime's own actions have built-in defaults
equal to the old keys (`InputBindings.RuntimeDefaults`): `tools.pan`, `tools.drag`, `tools.paint`, `tools.erase`,
`tools.cycle`, `tools.brush1..9`, `tools.lamp`, `tools.bracket`, `tools.undo` (Z), `tools.command` (Cmd or Ctrl, held with `tools.undo`), `host.quit`; a game file may
rebind them (the builder binds `tools.paint` to the left mouse button in `builder-input.json`).

**Capture and edges.** A key binding reads neutral while ImGui wants the keyboard, a mouse binding while ImGui wants the
mouse. `Pressed` is "down now (not captured), and no bound input was held last frame", where last frame's state is taken
even while ImGui captured: the rule of the old hand-written checks of F and O. `Axis1.Step` is the value on the frame the
held directions leave 0 (comma and period, Q and E, brackets). **Automation runs** (`HostOptions.Automation`) read every
action neutral and scroll 0, so tours and scenarios stay hermetic; the sample's own automation rules are unchanged.

**The window stays inside the runtime.** `GameContext.Window` is internal; games get `ContentScale`, `FramebufferSize` and
`Close()`. Quit stays a key event (it works during the splash and in automation runs, as before) matched against the
`host.quit` binding. In an interactive world it opens a confirmation (`QuitDialog`: Enter quits, Escape again cancels); during
the splash and in smoke and automation runs it quits at once. The ImGui platform glue keeps raw GLFW. A source rule allows `Brutal.GlfwApi` and `GlfwKey` only in
`Isopixel.Runtime` and `Isopixel.Render` (the Vulkan surface needs the window); the sample dropped its direct GLFW package.
`InputMap` reads through an internal `IKeySource`, so tests drive it without a window. No allocation per frame.

BRUTAL APIs used are the ones the runtime already called: `GlfwWindow.GetKey`, `GetMouseButton`, `OnKey`, `OnScroll`, the
`GlfwKey` and `GlfwMouseButton` enums.

## Consequences

- Games and modules never see key codes; a rebinding is a content change.
- Small behaviour changes in interactive runs only: keys that ignored ImGui capture before (WASD and arrows for moving and
  panning, T, 1 to 9, brackets, Shift for erase) now read neutral while an ImGui text field has the keyboard; G and H take
  last frame's raw state for their edge (before: the captured state); holding both brackets no longer steps up.
- Deferred: a user bindings file over the game's, a rebinding UI and gamepads (E7).
