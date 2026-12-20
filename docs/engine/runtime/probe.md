# Engine probe: the debug port

A game started with `--probe` serves a small TCP port on the loopback interface. Tools use it to read state, drive
input and time, capture frames and call into live objects. This article covers the engine side; the command line tool
and the MCP server are in [probe client](../../tooling/probe-client.md).

## What it is

`Isopixel.Runtime.Probe` is a line protocol server inside the host, a registry of commands and named objects, and a few
hooks in the frame loop. A request is one line of JSON, a reply is one line of JSON, and every command runs on the main
thread between frames.

```sh
eng/run.sh --town --probe            # any game run; --probe-port N for another port (default 47811)
eng/probe.sh help                    # every command the running game offers, with arguments
```

## Why it exists

A running game was a black box for anything but a person at the keyboard. Scripted runs print a report at exit,
`--capture` writes one PNG and the overlay shows numbers only to whoever is looking. An agent or a script could start
the game but not look at it, ask it questions, press keys, freeze time or change a value while it ran. Synthetic OS key
events need accessibility access, which the development machine did not grant
([ADR 0012](../../adr/0012-engine-probe.md)).

With the probe, a new feature becomes debuggable by one `Expose` or `Command` line in the game's `Load`.

## Abstractions

| Type | Visibility | Responsibility |
| --- | --- | --- |
| `ProbeRegistry` (`GameContext.Probe`) | public | Commands, exposed roots, the tile registry, simulation and world |
| `ProbeCommand` | public | Name, summary, argument help, owner (host or game), handler |
| `ProbeArgs` | public | Typed reads of a call's JSON arguments |
| `ProbePending` | public | A reply that needs frames to pass |
| `ProbeException` | public | An error whose message the caller should read |
| `ProbeServer`, `ProbeCall` | internal | Socket, parsing, queue, timeouts |
| `ProbeDispatcher` | internal | Runs calls and polls pending replies on the main thread |
| `ProbeHost` | internal | Ties the pieces to the host loop |
| `HostCommands` | internal | The built-in commands |
| `ProbeInspector`, `ProbeJson` | internal | Reflection by path, JSON conversion |
| `ProbeClock`, `ProbeKeySource`, `ProbeLog` | internal | Time control, input injection, console capture |

The registry exists in every run, with or without `--probe`, so games register unconditionally. Nothing listens and
nothing is polled unless the flag is given.

## How it works

### Threading

```mermaid
sequenceDiagram
    participant C as client
    participant T as connection thread
    participant Q as queue
    participant M as main thread
    C->>T: one JSON line
    T->>Q: ProbeCall (parsed, not executed)
    T->>M: glfwPostEmptyEvent (wake)
    Note over M: top of loop, after PollEvents
    M->>M: poll pending replies
    M->>Q: drain
    M->>M: run handler, result to JsonNode
    M-->>T: completion
    T-->>C: one JSON line
```

- An accept loop hands each client to its own task. Connection threads only parse, queue and write; they never touch
  game state. Handlers therefore read and change anything without locks.
- `ProbeDispatcher.Pump` runs at the top of every loop iteration, before input and `game.Update`, so a command never
  sees a half-updated frame, and its allocations are outside the per-frame allocation count.
- Results are turned into JSON nodes on the main thread because they may point at live objects; the connection thread
  only serialises the detached tree.
- The wake call matters when the window is minimised: the loop sleeps in `WaitEvents`, and `glfwPostEmptyEvent` may be
  called from any thread.

### Protocol

```text
> {"id": 1, "cmd": "world.tile", "args": {"x": 20, "y": 39}, "timeoutMs": 15000}
< {"id": 1, "ok": true, "frame": 812, "result": {...}}
< {"id": 2, "ok": false, "frame": 813, "error": "missing argument 'x' (an integer)"}
```

- `id` is optional and echoed as sent. `cmd` is required. `args` is an object.
- `timeoutMs` defaults to 15 000 and is clamped to 1..600 000.
- `frame` is the host's frame count when the reply was made, or -1 for protocol errors, timeouts and shutdown.
- One connection is served sequentially: the next line is read after the previous reply is written. Use several
  connections to run something while a long call is pending.
- Unknown commands answer with close matches. Bad JSON and a missing `cmd` are reported as errors.
- A handler that throws `ProbeException` answers with its message; anything else answers with type, message and stack
  trace (`TargetInvocationException` unwrapped). The game keeps running.
- On shutdown, queued calls fail with "the game is shutting down".

### Replies that take frames

A handler may return `ProbePending.Until(poll)` or `ProbePending.When(done, result)`. The dispatcher polls it once per
loop iteration until it reports done. `step`, `wait`, `profile`, `screenshot` and the sample's `player.walk` work this
way. When the caller times out, the call is marked abandoned and the pending poll is dropped.

### Built-in commands

| Group | Commands |
| --- | --- |
| Introspection | `help {grep?}`, `ping`, `info`, `stats {history?}`, `profile {frames?}`, `log {since?, lines?, grep?}` |
| Time | `pause`, `resume`, `step {frames?, dt?}`, `timescale {value}`, `wait {frames?}` |
| Input | `input.actions`, `press`, `hold`, `release`, `mouse {x, y, space?}` |
| Camera | `camera`, `camera.set`, `pick {x, y, space?, level?}` |
| World | `world.tile`, `world.set`, `world.region`, `world.chunks`, `tiles {grep?}` |
| Entities | `entities`, `entity {index}`, `entity.set`, `entity.spawn`, `entity.destroy` |
| Reflection | `inspect`, `set`, `invoke` |
| Window and capture | `window`, `screenshot {path?, ui?, maxWidth?}`, `quit` |

Details worth knowing:

- `info` reports process, frame, window, GPU, validation counts, host options, exposed roots and held inputs.
- `stats` gives average, p99, max and last over the last 240 frames; `history: true` adds the period and CPU series.
- `profile` records the next N frames (default 120, at most 100 000) and returns percentiles, the five worst frames,
  allocations and GC counts.
- `world.region` renders a rectangle (default 32, at most 128 per side) as text rows with a legend. `.` is empty, a
  space is a chunk not loaded. `top: true` takes the highest tile per cell; `walls: true` lists walls (about 1 000).
- `world.set` takes a tile by name or id (`"empty"` clears) and an optional `edge` of `north` or `west`; a change counts
  into `WorldStats.Edits`.
- `entity` and `entity.set` cover every per-slot array of `EntityStore` plus registered columns. Setting `X`, `Y` or
  `Level` also sets the previous position, so the entity teleports instead of sliding.

World, tile and entity commands need what the game handed over (`UseWorld`, `UseTiles`, `UseSimulation`) and say so
otherwise.

The sample adds `player` and `player.walk {right, down, frames}` (character game), `map.info`, `map.save`,
`builder.play`, `builder.walls`, `map.clear` (builder) and `menu.choose {mode}` (start menu).

### Reflection by path

A path is `root` followed by `.Member` and `[index]` parts. `inspect` without a path lists the roots.

- Host roots: `camera`, `frameStats`, `worldStats`, `renderer`, `input`, `options`, `quitDialog`, plus `world`, `tiles`,
  `sim` and `store` when registered. The character sample adds `game`, `sampleOptions`, `tuning`, `driver`,
  `visibility`, `playerInput`, `dayClock` and `editor`; the builder adds `game`, `editor` and `saved`.
- Members are properties and fields, matched exactly and then ignoring case. `all: true` includes private ones.
- Indexes work on arrays, lists, dictionaries (keys converted to the key type) and other sequences; negative indexes
  count from the end.
- `inspect` renders to `depth` (default 1, 0..6). Collections show a window (`offset`, `count` up to 256) with
  `$count`. Objects carry `$type`. A getter that throws shows `<error: ...>`.
- `set` converts the JSON value to the member's type and writes modified structs back into their parents. Read-only
  fields and private setters need `all: true`.
- `invoke` picks, by parameter count and conversion, an overload of a non-generic method; optional parameters may be
  omitted.

### Time control

`ProbeClock` sits between the frame pacer and the game. Paused, the game receives a zero time step while frames keep
rendering and input keeps being read. `step` pauses and then delivers a fixed step (1/120 s unless `dt` is given, 0..1)
for N frames, replying after they ran; the game stays paused. `timescale` (0..16) multiplies the delta. Only the delta
is affected: anything a game times from the wall clock (`SecondsSinceWorldStart`) keeps running.

### Input injection

`ProbeKeySource` wraps the window's key source, so injected input goes through the same actions as the keyboard.
`press` holds an action (with `dir` for axes) or a raw `key` for N frames, 1 by default; frames are counted after
`InputMap.Update` read them, so a press of N frames is seen for exactly N updates. `hold` keeps it until `release`.
While anything is injected, ImGui's capture flags read false, so the input reaches the game even when a tool window has
focus. Automation runs ignore injected input.

`mouse` sends a mouse position event to ImGui until the real mouse moves. The scroll wheel cannot be injected.

### Console log

`ProbeLog` wraps `Console.Out` and `Console.Error` in a tee before the logger is initialised and keeps the last 4 000
lines with sequence numbers, which includes logger and validation output written through the managed console. `log`
returns the lines since a number, filtered by `grep`, and `next` for the following call. Inferred: text written by
native libraries straight to the process's file descriptors is not captured.

### Screenshots

`screenshot` uses the renderer's capture: the scene only, or, with `ui: true`, the frame after the ImGui pass
(`FrameRenderer.RequestOverlayCapture`). The default file is under the temp directory in `isopixel-probe/`. `maxWidth`
shrinks by an integer box filter after cropping to a multiple of the factor. Captured frames are left out of the
steady-state allocation statistics.

### Adding to a game

```csharp
var probe = context.Probe;
probe.UseTiles(tiles);                 // world.* names, tiles
probe.UseSimulation(sim);              // entities, entity.*
probe.Expose("doors", _doors);         // inspect/set/invoke root (no '.' or '[' in the name)
probe.Command("doors.wait", "Replies once every door is shut.", "",
    _ => ProbePending.When(() => _doors.AllShut, () => new { shut = true }));
```

A handler returns anything JSON can serialise, or a `ProbePending`. A second command with the same name is an error;
exposing a root name again replaces it.

## Why this approach

**The game opens a port; tools live outside.** ADR 0012 weighed three alternatives. An MCP server inside the game would
couple the engine to one tool protocol and die with the game, so it could not report a crash. Scripting inside the game
would add Roslyn, a large dependency, to the runtime. OS automation had no access and cannot read state. Engines with
strong tooling (debug widgets, remote control, profiler connections) use the same split.

**A line of JSON over TCP.** Any language can speak it, and a shell client is trivial. The cost is no streaming: watching
a value means polling.

**Main thread only.** No locking anywhere in engine or game. The cost: a command waits for the next loop iteration, and
a stalled game answers nothing.

**Commands plus reflection.** Commands give stable, shaped answers for common questions; reflection covers everything
else without writing code. Reflection allocates and is slow, which is acceptable because it runs only on request.

**Opt in, costs almost nothing.** Without the flag the loop does one null check per hook. ADR 0012 records that the
regression gate passed with identical capture hashes.

## Invariants, limits and known debts

- **Security.** Loopback only, opt in per run, no authentication. Any local process can drive a game started with
  `--probe`, including writing files through `screenshot` and calling methods through `invoke`. Never ship a build that
  accepts the flag; release packaging should reject it (E7).
- Public reflection reads only members declared on the object's own type: inherited public members need `all: true`
  (and the error message then calls them private). `invoke` does see inherited public methods.
- `mouse` moves ImGui's mouse position only. The sample's aim reads that; `CameraController` and `WorldEditor` read the
  window cursor, so `mouse` cannot drag the camera or place tiles. Use `world.set` for edits.
- Injected keys do not trigger `host.quit`, which is a key event. Use `quit`; if a person's Escape left the quit dialog
  open, `invoke path=quitDialog.Cancel`.
- A follow camera moves itself back after `camera.set`; press `follow` first to free it.
- A call that timed out while still queued runs anyway when the main thread reaches it; only pending polls are dropped.
- During the splash and while minimised, commands run but frames do not advance, so `step`, `wait` and `screenshot`
  wait or time out.
- A `timeoutMs` that is not a number closes the connection without a reply (from the code, not exercised by a test).
- Line length is not limited.
- Deferred: watch expressions sampled every frame, a command stream recorder for replays (E4), drawing debug markers into
  the scene, content hot reload through the probe (E8).

## Tests and verification

`tests/Isopixel.Tests/Probe/ProbeTests.cs` covers argument reading, the inspector (read, set through structs, invoke),
a real loopback server whose calls run on the pumping thread (including pending replies, errors and timeouts), injected
keys lasting exact frames and bypassing capture, the clock, the log ring and registry rules. `HostCommands` needs a
window and has no unit tests; it is exercised by using the probe.

## Code map

| File (in `src/Isopixel.Runtime/Probe/`) | Contents |
| --- | --- |
| `ProbeServer.cs` | Socket, request parsing, queue, timeouts, port |
| `ProbeDispatcher.cs`, `ProbePending.cs` | Main thread execution and deferred replies |
| `ProbeHost.cs` | Wiring to the host |
| `ProbeRegistry.cs`, `ProbeArgs.cs`, `ProbeException.cs` | Public surface for games |
| `HostCommands.cs` | Built-in commands |
| `ProbeInspector.cs`, `ProbeJson.cs` | Reflection and serialisation |
| `ProbeClock.cs`, `ProbeKeySource.cs`, `ProbeLog.cs` | Time, input, console |

Related: [probe client](../../tooling/probe-client.md), [runtime](README.md), [input](input.md),
[sample](../../samples/sample-character.md), [ADR 0012](../../adr/0012-engine-probe.md).
