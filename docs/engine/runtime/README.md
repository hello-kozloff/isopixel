# Runtime: the app host

`Isopixel.Runtime` is the assembly that turns the engine libraries into a running program: it owns the window, the
Vulkan objects, the splash and the frame loop, and calls a game through one small interface, `IGame`. The other
runtime subsystems have their own articles: [content](content.md), [input](input.md),
[editor and menu](editor-and-menu.md) and the [debug probe](probe.md).

## What it is

A game built on isopixel is a C# console project with a `Program` that parses flags and calls
`GameHost.Run(game, options)`. From that call until the window closes, the host drives everything:

- initialises logging, GLFW, BRUTAL's Vulkan loader, ImGui, the window, the Vulkan device, the texture array, the
  sprite atlas and the `FrameRenderer`;
- shows the BRUTAL logo splash;
- runs the frame loop: events, probe, pacing, input, update, chunk streaming, scene build, ImGui, submit, present;
- records statistics, writes captures and screenshots, prints the smoke report;
- asks before quitting an interactive world;
- disposes everything in the order the GPU requires.

The game supplies content, simulation and the list of sprites to draw. It never creates a window or a swapchain.

The assembly references Core, World, Sim and Render. It references no module: modules are composed by the game. It is
the only assembly besides Render that may use GLFW (a source rule in the test suite enforces this).

## Why it exists

Before milestone E0 all of this lived inside the sample's `ClientApp.Run`, interleaved with demo logic. A second game
would have had to copy the loop, the splash (a licence obligation), the frame pacing, the chunk streaming, the capture
paths and the smoke report, and the copies would have drifted apart ([ADR 0009](../../adr/0009-app-host-and-splash.md)).
The engine is the product and games are clients, so the loop belongs to the engine.

Concretely, without a host:

- the BRUTAL licence requirements (logo before gameplay, credits, notices) would be every game's job to remember;
- the automation gates (tour, scripted captures, smoke runs) would test one sample's loop, not the engine's;
- performance decisions made once (own ImGui platform glue, frame pacing, streaming budget) would not be inherited.

## Abstractions

All types are in `Isopixel.Runtime` unless noted.

| Type | Responsibility | Implemented / consumed by |
| --- | --- | --- |
| `IGame : IDisposable` | The contract a game implements | Implemented by games, called by `GameHost` |
| `GameHost` | Static entry point: setup, loop, teardown | Called from the game's `Program` |
| `HostOptions` | Immutable record of host settings and developer flags | Built by `Program`, read by host and game |
| `HostSetup` | What must be sized before the GPU objects exist | Returned by `IGame.Configure` |
| `GameContext` | Services handed to the game once, at load | Created by the host |
| `GameFrame` | Read-only facts about the current frame | Passed to `Update`, `BuildScene`, `DrawTools` |
| `SceneOutput` | `ref struct` the game fills with sprites and the view | Written by `BuildScene`, read by the host |
| `CameraController` | Optional pan, drag and zoom over an `IsoCamera` | Created by games that want it |
| `FrameStats`, `WorldStats` | Fixed-size rolling measurements and counters | Host and game write, overlay and report read |

Internal helpers: `WorldStreamer`, `ImGuiPlatform`, `DebugOverlay`, `QuitDialog`.

### IGame

The members, in the order the host calls them:

- `Configure(HostOptions)` returns a `HostSetup(SpriteCapacity, AtlasPageSize = 2048, AtlasPages = 4)`. It runs before
  any window exists, so it can only parse its own flags and choose sizes.
- `Load(GameContext)`: GPU objects exist, the atlas holds only the splash logo. Load content, register input actions,
  build the world, register probe objects and commands.
- `Update(in GameFrame)`: input has been read; advance the simulation and the camera.
- `BuildScene(in GameFrame, ref SceneOutput)`: write sprite instances and set the view. The host has already started
  streaming chunks for this view.
- `ShowOverlay` (default interface member, `true`): whether the engine's debug overlay is drawn this frame.
- `DrawTools(in GameFrame)`: the game's ImGui windows, inside the host's ImGui frame.
- `WriteReport(TextWriter)`: extra lines printed after the loop ends.
- `Dispose()`: called before the renderer is destroyed, so game-owned GPU objects go first.

### GameContext

It exposes `Options`, `Input`, `ContentScale` (device pixels per window point, 2 on Retina), `FramebufferSize`,
`Vulkan`, `Renderer`, `Atlas`, `Masks`, `Camera`, `FrameStats`, `WorldStats`, `Probe`, `Frames` (finished frames,
splash not counted) and `Captures`, plus `Close()`, `Focus()` and the static `ContentPath(relative)`, which resolves to
`assets/<relative>` next to the executable. The GLFW window is internal: games read input actions, not keys
([ADR 0011](../../adr/0011-input-actions.md)).

`UseWorld(world, meshes, evict)` is how a game opts into streaming. It creates a `WorldStreamer` and exposes the world
to the probe. A game without a chunk world never calls it and nothing streams.

### SceneOutput

`Sprites` is a span over the mapped GPU instance buffer of the current frame in flight, so the game writes directly
into memory the GPU reads. The game reports how many it wrote with `SetSpriteCount(count, total)` (`total` is what was
in view before any capacity drop), sets `View` (origin and zoom), optionally `SetSight(SightMask)` for the character
visibility shader input, and `AuditLine`: a non-null line asks the host to capture this frame and finish (see below).
Being a `ref struct`, it cannot be stored past the call, which is what makes handing out mapped memory safe.

## How it works

### Startup and teardown

`GameHost.Run` does, in order:

1. If `ProbePort` is above 0, install `ProbeLog` before the logger takes the console writers, so the probe can read
   everything printed from then on.
2. Initialise BRUTAL logging, then GLFW.
3. Touch `Vulkan.GetInstanceProcAddr`. GLFW cannot find BRUTAL's Vulkan loader by itself; referencing the binding
   loads it first.
4. Create the ImGui context; run the loop; destroy the context and terminate GLFW in a `finally`.

Inside the run: `game.Configure`, probe server (a busy port becomes an error that suggests `--probe-port`), window
with no client API, key source and `InputMap`, scroll and quit callbacks, `VulkanContext`, `ImGuiPlatform`,
`TextureArray`, `SpriteMasks`, `SpriteAtlas`, logo, `FrameRenderer`, stats, `IsoCamera`, `GameContext`, `game.Load`.

The declaration order is the disposal order reversed, and it matters: the window is disposed last because everything
renders to its surface; the atlas texture outlives the renderer whose frames sample it; the probe stops before GLFW
terminates because its connection threads call `glfwPostEmptyEvent`; the game is disposed in a `finally` before the
renderer. `Run` returns 0, or 1 if the Vulkan validation layer reported any error.

### One frame

```mermaid
flowchart TD
    A[Glfw.PollEvents] --> B[probe.Pump: run queued commands]
    B --> C{window iconified?}
    C -- yes --> C1[WaitEvents] --> A
    C -- no --> D[renderer.BeginFrame: fence, acquire]
    D -- swapchain out of date --> A
    D --> E{splash running?}
    E -- yes --> E1[draw logo, submit] --> A
    E -- no --> F[pace dt, apply probe pause/step]
    F --> G[input.Update]
    G --> H[game.Update]
    H --> I[WorldStreamer.Update for this view]
    I --> J[game.BuildScene into the mapped sprite buffer]
    J --> K[ImGui: overlay, game.DrawTools, quit dialog]
    K --> L[renderer.EndFrame: record, submit, present]
    L --> M[stats, smoke, capture writes]
    M --> A
```

Points the order encodes:

- The probe runs first, between frames, on the main thread, before the game reads input. A command never observes or
  mutates half-updated state, and its allocations fall outside the per-frame allocation count.
- `BeginFrame` comes before pacing and update: it waits for the frame-in-flight slot, so the mapped sprite buffer is
  safe to write, and returns `false` when there is nothing to draw (zero size, out-of-date swapchain).
- Streaming sits between update and scene build. It asks the camera for `SnappedOrigin`, a pure function, so it gets
  the same origin the game will build the scene at. The streamer is read every frame, not cached before the loop,
  because a start menu registers its world after the loop has begun.
- Platform input for ImGui is fed after the scene is built and before `ImGui.NewFrame`.

### Time step

The delta passed to the game is `FramePacer.Step(period)` (in `Isopixel.Core`, see [core](../core.md)) capped at 0.1 s.
The pacer snaps measured periods that fall within 15% of one to four refresh intervals to the exact multiple, learns
the interval itself (no display query) and pays the accumulated difference back at 1% per frame. The cap stops a
debugger pause or a stall from teleporting entities. With `FixedStep` the delta is exactly 1/120 s. The probe can then
scale it, zero it or replace it with a step (see [probe](probe.md)).

`GameFrame` carries `Index`, `DeltaSeconds`, `PeriodMs` (the raw wall period), `Framebuffer`, `ContentScale`,
`SecondsSinceWorldStart` (wall clock, read at the moment of the call) and `AuditFrame` (true on the frame
`--capture-frame` names).

### Splash

The logo is loaded from `assets/brand/LOGO_BRUTAL_WHT.png`, box-downscaled by 4 (the source is wider than an atlas
page) and added to the atlas before the game loads, so game sprites always follow it in the same pages. For 2.5 s of
wall time the host draws it centred on black at the largest integer zoom that keeps it within 60% of the framebuffer
width, through the ordinary sprite pipeline, with an empty ImGui frame on top. No input is read and the game is not
updated. When it ends, the clear colour is restored and the run clock restarts, so warmup and the game's clock begin
with the world. The splash is skipped by `NoSplash` and by smoke runs (they measure the world). An architecture test
checks that the runtime owns the splash and that only `NoSplash` skips it.

### World streaming

`WorldStreamer` keeps the chunks around the view loaded (chunk layout is described in [world](../world.md)):

1. Project the four corners of the visible rectangle (art pixels) onto level 0 world tiles and take the bounding box.
2. Convert to a `ChunkRect` and expand by `LOAD_MARGIN` = 1 chunk.
3. When that rectangle changes: first unload chunks outside a rectangle two chunks larger (`KEEP_MARGIN` = 3 in
   total) that have not been modified, and let `ChunkMeshCache.Retain` drop their meshes. Evicting first puts the
   chunks into the pool for the ones generated next.
4. Generate missing chunks nearest to the centre first (Manhattan distance, insertion sort over a short list), stopping
   after `GENERATE_BUDGET_MS` = 1.0 ms of work. At least one chunk is generated per frame; the rest waits.

A still camera with everything loaded does no work. In automation runs the budget is off (`unbounded`), so which chunks
exist at frame N does not depend on machine speed.

### Camera controller

`CameraController` is a tool camera, not a game camera: follow behaviour lives in a module
([character camera](../../modules/character-camera.md)). It registers `tools.pan` (a 2D axis) and `tools.drag` (a
button), so it must be created at load. Each update it:

- converts the cursor to device pixels (window cursor times framebuffer width over window width);
- accumulates scroll and applies whole steps through `IsoCamera.ZoomBy` (zoom levels 1, 2, 3, 4, 6, 8), about the
  cursor, or about the centre when `ZoomAtCentre` is set; scroll is discarded while ImGui wants the mouse;
- pans by the cursor delta while `tools.drag` is held;
- if `KeyPan` is set, pans at 900 device pixels per second along the axis.

It works in device pixels because the camera snaps to device pixels; see [render](../render/README.md).

### Quit dialog

The `host.quit` binding (Escape by default) is handled as a GLFW key event, not polled, so it also works during the
splash and in automation runs, where it closes the window at once. In an interactive world (not automation, not a smoke
run) the first press opens a modal "Quit?" with "Quit (Enter)" and "Cancel (Esc)". A second press of the quit key
closes the dialog instead of confirming; only Enter or the button quits. A press while an ImGui text field wants text
stays with the field. The modal captures keyboard and mouse, so the game reads neutral input behind it. It was added
on 2026-12-20 because one stray Escape ended a session.

### Statistics and the debug overlay

`FrameStats` keeps 240 samples per series in `RollingSamples` ring buffers (no allocation after construction): period,
CPU work (platform + UI + scene + record), fence wait, acquire, present, record, submit, platform, scene, UI. The scene
timer starts before pacing, so it includes `game.Update`, streaming and `BuildScene`. `WorldStats` holds the world side:
generation, tick, collect, visibility, vision and sight times and chunk, entity and mesh counters.

Allocation accounting uses `GC.GetAllocatedBytesForCurrentThread` around the frame. A frame counts as steady state
only if it starts more than 2 s after the world started, no audit capture is pending and no probe screenshot is being
taken. The warmup is time based because JIT tier-up allocations scale with wall time, not frame count: in M0
(2026-12-10, Apple M1 Pro) about 14 KB appeared over 60 frames after a 120-frame warmup and disappeared both with
tiered compilation off and with a 2 s warmup. The first eight allocating steady frames are remembered by number.

`DebugOverlay` is an ImGui window with GPU, frame, scene, world (only with a streamer) and allocation sections, swapchain
controls (present mode can be changed at run time) and a Credits section carrying the BRUTAL copyright notice that the
licence requires. It is written to draw without allocating.

### Captures, smoke runs and audit lines

Three automation paths share the renderer's capture (a copy of the swapchain image after the scene pass, before ImGui,
read back after the fence; capture frames are slow by design):

| Flag | Effect |
| --- | --- |
| `--capture PATH` with `--capture-frame N` (120) | The game sets `AuditLine` on that frame; write PNG, print, quit |
| `--capture-dir DIR` with `--capture-every N` (30) | Write every Nth frame as `DIR/frame_NNNNN.png` |
| `--smoke-frames N` | Run N frames, print the smoke report, quit |

`--smoke-resize` resizes the window to 1280x720 halfway through a smoke run to exercise swapchain recreation. The
report lists GPU, Vulkan version, validation counts, swapchain, frame and CPU timings, sprite counts and drops, world
lines (only when chunks are loaded), submit and wait timings, steady-state allocations and GC collections, followed by
whatever the game's `WriteReport` prints. How the gates use these is in
[build, test and gates](../../tooling/build-test-gates.md).

### Host flags

`HostOptions.Parse` consumes its own flags and passes every other argument, in order, to `rest` for the game:
`--smoke-frames`, `--smoke-resize`, `--present fifo|immediate|mailbox` (anything else throws), `--stock-imgui-platform`,
`--capture`, `--capture-frame`, `--capture-dir`, `--capture-every`, `--probe` (port 47811), `--probe-port`,
`--no-splash`, `--validation`, `--no-validation`. Parsed options have validation on in Debug builds. Defaults are title
"Isopixel", window 1600x900 and FIFO presentation. `FixedStep` and `Automation` have no flag: the game sets them when
one of its own scripted modes is requested.

### ImGui platform glue

`ImGuiPlatform` creates BRUTAL's `GlfwBackend` (its callbacks stay installed) but replaces its `NewFrame` with its own:
display size, framebuffer scale, a monotonic delta time, and a cursor shape update only when it changes. BRUTAL's
version cost about 1.1 ms per frame on macOS with a p99 of 4 to 10 ms. Measured in M1 with 100 000 sprites on Apple
M1 Pro: 1.06 ms became 0.003 ms, CPU work fell by about 0.9 ms and the IMMEDIATE frame period from 5.5 to 4.5 ms. Not
replicated: monitor refresh, `WantSetMousePos`, mouse passthrough, gamepads. `--stock-imgui-platform` restores the
original for comparison. See [ADR 0005](../../adr/0005-imgui-platform-glue.md).

## Why this approach

**A host that calls the game, not a library the game assembles.** Chosen: `IGame` callbacks. The alternative is what
existed before E0, each game owning its loop. The cost is that a game cannot reorder the frame or add a pass between
two steps without a new hook; hooks such as `ShowOverlay` were added when a sample needed them.

**Sizes declared up front.** `Configure` returns sprite capacity and atlas size before any GPU object exists, so
buffers are allocated once. Inferred: growing them at run time would mean recreating buffers that frames in flight use.
The cost shows in the start menu, which must configure every game it might start and take the largest capacity
([editor and menu](editor-and-menu.md)).

**Automation decided by the game, not by the host.** The sample's `Program` sets `NoSplash`, `FixedStep` and
`Automation` for its tour and scenario flags. The host does not know those flags exist. This also means automation is
hermetic by one switch: input reads neutral and streaming has no time budget. The need was concrete: during E0 a tour
run was disturbed by window-switching keys held during the run (Shift is run), and it produced 3 431 frames instead of
6 253.

**Splash in the host, skippable only by one option.** The licence asks for the logo before gameplay, so it cannot be a
game's courtesy.

**Time-budgeted streaming on the main thread.** Chunk generation is spread across frames rather than moved to jobs.
In M7.6 (2026-12-11) this, with pooled chunks and meshes, took the worst per-frame generation from 15.3 ms to 0.9 ms
(1.2 to 7.8 ms in runs where the JIT compiled at start). Job-based generation is left to the scale milestone. The cost:
a fast camera can see chunks appear a few frames late.

**Own frame pacer.** Frame time jitter turned into camera jerk. The investigation in M7.6 compared default settings,
MoltenVK with asynchronous submits, mailbox presentation and both together: the period p99 stayed at 13 to 17 ms in all
four while CPU work averaged 0.55 ms. The missed vsyncs were outside the frame's work, so the fix is to smooth the
delta the simulation sees rather than to chase the presentation path. A related finding from M0: with MoltenVK's
synchronous queue submits the drawable wait happens inside `vkQueueSubmit` (5.4 ms of an 8.3 ms frame), which is why
submit is timed separately from CPU work.

**Deviations kept from the E0 design.** `GameFrame` is passed by `in` and `SceneOutput` by `ref` to avoid copies and to
hand out mapped memory. ADR 0009 mentions that `GameContext` exposed the GLFW window; ADR 0011 removed that.

## Invariants, limits and known debts

- Input actions must be registered during `Load` (or after `ReopenRegistration`); see [input](input.md).
- `game.Dispose` runs while the device and renderer still exist. Do not keep GPU objects anywhere else.
- One window, one world streamer. A second `UseWorld` replaces the streamer.
- Streaming considers level 0 only. Tall content shifts up the screen (8 levels is up to 48 tiles) and the 1 chunk
  margin may not cover it.
- Modified chunks are never evicted, so heavy editing grows memory until the world is saved and reloaded.
- A minimised window blocks in `WaitEvents`: no updates happen (the probe can still wake the loop for commands).
- The overlay is not yet generic: its window title still says "Isopixel M5", and its world section prints the sample's
  key help and visibility numbers. Module and game tool registration is the intended fix (tools milestone, E8).
- Debug builds allocate per frame. After E0 they allocated 288 B per frame more than before, 144 B of it traced to
  `IsoCamera.SnappedOrigin` returning a tuple unoptimised. Judge allocations on Release only.
- Release steady-state allocations measured after E0, again on 2026-12-17 (Apple M1 Pro, MoltenVK, 120 Hz vsync):
  resize smoke 400 B (one frame, swapchain rebuild), town walk 0 B, fly 56 B (one frame). E1 timings for
  `--town --walk`: tick 0.031 ms, collect 0.033 ms, scene build 0.126 ms.
- The end to end host has only been run on macOS; there is no Windows run in CI.

## Tests and verification

The loop needs a window and a GPU, so it is verified by runs rather than unit tests:

- `tests/Isopixel.Tests/QuitDialogTests.cs` covers the dialog state machine.
- Architecture and source-rule tests check that only Runtime and Render use GLFW and that the splash is the runtime's.
- `eng/regression.sh` runs the tour twice and compares `tour:` and `motion:` lines, takes scripted captures with audit
  lines and hashes, and runs smoke runs in Release and Debug
  ([build, test and gates](../../tooling/build-test-gates.md)).
- At run time the [probe](probe.md) gives stats, profiling and screenshots of the live host.

## Code map

| File | Contents |
| --- | --- |
| `src/Isopixel.Runtime/GameHost.cs` | Setup, teardown, frame loop, splash, captures, smoke report |
| `src/Isopixel.Runtime/IGame.cs` | The game contract |
| `src/Isopixel.Runtime/HostOptions.cs`, `HostSetup.cs` | Flags and GPU sizing |
| `src/Isopixel.Runtime/GameContext.cs` | Services for the game, content paths, `UseWorld` |
| `src/Isopixel.Runtime/GameFrame.cs`, `SceneOutput.cs` | Per-frame input and output |
| `src/Isopixel.Runtime/WorldStreamer.cs` | Chunk streaming |
| `src/Isopixel.Runtime/CameraController.cs` | Tool camera |
| `src/Isopixel.Runtime/ImGuiPlatform.cs` | ImGui platform glue |
| `src/Isopixel.Runtime/DebugOverlay.cs`, `FrameStats.cs`, `WorldStats.cs` | Overlay and measurements |
| `src/Isopixel.Runtime/QuitDialog.cs` | Quit confirmation |

Related: [content](content.md), [input](input.md), [editor and menu](editor-and-menu.md), [probe](probe.md),
[render](../render/README.md), [sample](../../samples/sample-character.md),
[architecture](../../overview/architecture.md), [ADR 0009](../../adr/0009-app-host-and-splash.md).
