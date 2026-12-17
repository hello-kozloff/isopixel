# 0012: Engine probe, a debug port for tools and Claude

Status: accepted (2026-12-17, owner asked for a mechanism that gives Claude full control over the running engine: read state,
drive it, debug it)

## Context

Until now a running game was a black box for anything but a human at the keyboard: automation runs (`--tour`, `--scenario`,
`--smoke-frames`) print a report at exit, `--capture` writes one PNG, and the ImGui overlay shows numbers only to the person
looking. Claude could start the game but could not look at it, ask it questions, press keys, freeze time or change a value
while it runs. Synthetic OS key events need accessibility access, which this machine does not grant (see the E1 report).

Options weighed: an MCP server inside the game process (couples the engine to one tool protocol and dies with the game, so
it cannot report a crash); scripting inside the game (Roslyn: a large dependency for the runtime); OS automation (no
access, and it cannot read state). Game engines with good tooling (RAGE's rag/bank widgets, Unreal's remote control, Unity's
profiler connection) do the same thing: the game opens a small debug port, the tools live outside.

## Decision

**The engine serves a debug port; the tools live outside it.**

1. **In the runtime** (`src/Isopixel.Runtime/Probe/`): with `--probe` (port 47811) or `--probe-port N` the host listens on
   **127.0.0.1 only** and speaks one line of JSON per request and per reply:
   `{"id", "cmd", "args", "timeoutMs"}` to `{"id", "ok", "frame", "result" | "error"}`. Connection threads only parse and
   queue; **every command runs on the main thread** at the top of the loop (after events, before input and the game's update),
   so handlers may read and change any game state without locks. A command that needs frames to pass (screenshot, step, wait,
   profile, player.walk) returns a `ProbePending` the host polls once per loop iteration; a caller that times out abandons it.
   A handler that throws replies with the error; the game keeps running.
2. **One registry, always present**: `GameContext.Probe` (`ProbeRegistry`). The host registers its built-in commands; a game
   adds its own (`Command(name, summary, args, handler)`), names objects for reflection (`Expose(name, object)`) and hands
   over the engine's registries (`UseTiles`, `UseSimulation`; `UseWorld` comes from `GameContext.UseWorld`). Registering
   costs nothing per frame, so games do it unconditionally; without `--probe` nothing listens.
3. **Built-in commands** (`HostCommands`): `help`, `ping`, `info`, `stats`, `profile`, `log`; `pause`, `resume`, `step`,
   `timescale`, `wait`; `input.actions`, `press`, `hold`, `release`, `mouse`; `camera`, `camera.set`, `pick`; `world.tile`,
   `world.set`, `world.region`, `world.chunks`, `tiles`; `entities`, `entity`, `entity.set`, `entity.spawn`, `entity.destroy`;
   `inspect`, `set`, `invoke` (reflection by path over the exposed objects, private members with `all`); `screenshot` (scene
   only, or with the ImGui overlay through the new `FrameRenderer.RequestOverlayCapture`); `window`, `quit`.
4. **Control hooks in the host loop**, all absent without `--probe`: `ProbeClock` (pause gives the game a zero time step
   while frames keep rendering; step runs N frames of a fixed step; a time scale), `ProbeKeySource` (injected keys and mouse
   buttons over the real ones, through the same `InputMap` actions as the keyboard, ImGui capture bypassed while injecting;
   automation runs still read neutral), `ProbeLog` (a tee of stdout and stderr installed before the logger, numbered lines).
5. **The client is a separate tool** (`tools/Isopixel.Probe`, run by `eng/probe.sh`): a command line (`eng/probe.sh stats`,
   `eng/probe.sh world.tile x=20 y=39`, `eng/probe.sh shot --ui`, `launch`, `stop`, `status`) and an **MCP server over stdio**
   (`eng/probe.sh mcp`, registered in `.mcp.json`). The MCP tool list is fixed and small (`isopixel_launch`, `_stop`,
   `_status`, `_commands`, `_call`, `_screenshot`, `_log`): `_call` forwards any command and `_commands` lists what the
   running game offers, so the tools never go stale when the engine or a game adds commands. The server launches the game
   itself (output to a log file), so after a crash it still answers with the exit code and the log tail. It references no
   engine project (an architecture rule): it speaks only the wire protocol.

## Consequences

- Claude (and any script) can see frames, read and change any exposed state, drive input and time deterministically, and
  read the console, while the game runs; a new game feature becomes debuggable by one `Expose` or `Command` line.
- The gate is unchanged: without `--probe` the loop does the same work (one null check per hook), and the capture refactor
  records the same commands for scene captures (`eng/regression.sh` PASS, hashes identical).
- **Security**: loopback only, opt-in per run, no authentication. Any local process can drive a game started with `--probe`
  (including writing files through `screenshot` and calling methods through `invoke`). Never enable it in shipped builds;
  a release packaging step should reject the flag (E7).
- Reflection (`inspect`, `set`, `invoke`) allocates and is slow; it runs only on request, between frames.
- Deferred: watch expressions sampled every frame, a command stream recorder for replays (E4), drawing debug markers into the
  scene, hot reload of content through the probe (E8).
