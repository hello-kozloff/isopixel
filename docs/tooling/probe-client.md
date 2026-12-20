# Probe client: command line and MCP server

`tools/Isopixel.Probe` talks to a game's debug port. It is a command line tool for people and scripts and an MCP server
for agents, and it can build, launch and stop the sample game itself.

## What it is

One console program, `isopixel-probe`, run through `eng/probe.sh`. The protocol it speaks, the game's commands and the
security notes are in [engine probe](../engine/runtime/probe.md).

```sh
eng/probe.sh launch --town           # build, start with the probe, wait until it answers
eng/probe.sh status                  # up (info), or "down" plus the last lines of the launch log
eng/probe.sh stats
eng/probe.sh stop
```

## Why it exists

A raw socket is enough to reach the probe, but not to work with it. A client has to find and build the game, wait for it
to come up, keep its output after a crash, turn screenshots into files or images, and offer all this to an agent as
tools. It lives outside the game so that it survives the game: after a crash it still reports the exit code and the log.

## Abstractions

| Type | Responsibility |
| --- | --- |
| `Program` | Command line: options, subcommands, argument parsing, exit codes |
| `ProbeClient` | One request over one TCP connection; `IsUpAsync` |
| `ProbeUnavailableException` | No game answers |
| `GameLauncher` | Start `eng/run.sh` with the probe, wait, log tail, stop or kill |
| `McpServer` | JSON-RPC over stdio, the seven tools |

The project references no engine assembly; an architecture test enforces it. The wire protocol is the only contract.

## How it works

### The wrapper script

`eng/probe.sh` locates the .NET SDK (`eng/dotnet-env.sh`), builds the tool in Release when the binary is missing or any
`.cs` or `.csproj` is newer, sends build output to stderr so that stdout stays clean for MCP, exports
`ISOPIXEL_ROOT` and runs the binary.

### Command line

| Form | Effect |
| --- | --- |
| `CMD [key=value ...]` or `call CMD ...` | One probe command, result printed as JSON; bare `call` runs `help` |
| `shot [--ui] [--max-width N] [--out PATH]` | Screenshot; prints the PNG path |
| `launch [game args]` | Build and start (default `--town`), wait up to 240 s |
| `stop` | Ask the game to quit |
| `status` | `info`, or `down (port N)` with the last 20 log lines |
| `wait-ready [seconds]` | Poll until the probe answers (default 120) |
| `mcp` | MCP server over stdio |

Options may appear anywhere: `--port N` (or `ISOPIXEL_PROBE_PORT`), `--timeout MS` (default 15 000; raise it for long
`step`, `wait`, `profile`), `--pretty`, `--config Debug|Release` (for `launch`, default Debug). The tool consumes
these, so they never reach the game.

Arguments are `key=value` pairs, where a value is read as JSON when it parses (`3`, `true`, `[1,2]`) and as text
otherwise, or a single JSON object.

Exit codes: 0 ok, 1 command error or timeout while launching, 2 no game, 64 usage.

```sh
eng/probe.sh help                              # every command the running game offers
eng/probe.sh profile frames=300                # percentiles and the worst frames over 300 frames
eng/probe.sh player                            # the sample's player
eng/probe.sh player.walk right=1 frames=120    # walk right on screen, reply where it ended
eng/probe.sh world.region x=8 y=28 w=40 h=24 top=true    # the map as text with a legend
eng/probe.sh world.tile x=20 y=39              # one cell: every level, walls, lights
eng/probe.sh world.set x=20 y=39 tile=stone    # edit
eng/probe.sh entities x=20 y=39 radius=8
eng/probe.sh entity.set index=5 X=22.5 Y=40.5  # teleport
eng/probe.sh pause; eng/probe.sh step frames=10; eng/probe.sh resume
eng/probe.sh press action=follow               # or: press action=move dir=up frames=30, press key=F5
eng/probe.sh inspect                           # the exposed roots
eng/probe.sh inspect path=tuning depth=2       # any object by path; all=true for private members
eng/probe.sh set path=tuning.HoleRadius value=90
eng/probe.sh invoke path=camera.SetZoom 'args=[4]'
eng/probe.sh shot --ui --max-width 1600
eng/probe.sh log grep=error                    # console lines, validation messages included
```

### Requests

`ProbeClient` opens a new connection per request, with a 2 s connect timeout and a read timeout of the request's
`timeoutMs` plus 5 s, so the game's own timeout message normally arrives first. A refused connection, a closed one or
silence becomes `ProbeUnavailableException`. "Is it up" is a `ping` with a 3 s limit.

### Launching

`GameLauncher` finds the repository (`ISOPIXEL_ROOT`, else the nearest parent holding `Isopixel.slnx`) and runs
`eng/run.sh` with the given arguments plus `--probe-port`, with `CONFIG` set, stdin closed and all output redirected to
`isopixel-probe/game-{port}.log` under the temp directory. It works from the repository root, so relative `--map` paths
resolve there. `eng/run.sh` builds and then `exec`s the game, so the process the launcher holds is the game itself and
its exit code is real. It polls every 500 ms; if the process exits first, the error carries the exit code and the last
40 log lines.

`launch` from the command line returns once the probe answers and leaves the game running.

### MCP server

`.mcp.json` registers the server as `isopixel` with command `eng/probe.sh mcp`. It speaks newline delimited JSON-RPC
2.0 (`initialize`, `ping`, `tools/list`, `tools/call`; protocol versions 2025-06-18, 2025-03-26, 2024-11-05), accepts
batches, dispatches requests concurrently with serialised writes, and writes only JSON-RPC to stdout.

| Tool | Arguments (default) | Result |
| --- | --- | --- |
| `isopixel_launch` | `args` (`--town`), `config` (Debug), `timeoutSec` (240) | Starts the game, returns a one line summary |
| `isopixel_stop` | | Quits; kills a game it launched after 10 s |
| `isopixel_status` | `logLines` (60) | Frame, fps, validation counts, roots; or exit code and log tail |
| `isopixel_commands` | `grep` | The live command list, host then game |
| `isopixel_call` | `cmd`, `args`, `timeoutMs` (15 000) | `frame N:` and the JSON result |
| `isopixel_screenshot` | `ui`, `maxWidth` (1280), `path` | The PNG as an image block, plus size and path |
| `isopixel_log` | `lines` (80), `since`, `grep` | Console lines; from the launch log once the game is down |

Failures come back as tool results marked as errors, with a note about the dead game and its log when relevant. When the
session ends (stdin closes), a game the server launched is asked to quit and killed after 5 s. A game started by someone
else is only ever asked to quit, and only through `isopixel_stop`.

The repository also has an agent skill, `.claude/skills/isopixel-probe/SKILL.md`, with a debugging loop: reproduce and
look, freeze (`pause`, `step`), drive, read, change, measure with `profile`, check `log`, stop.

## Why this approach

**A fixed, small MCP tool list.** `isopixel_call` forwards any command and `isopixel_commands` lists what the running
game offers, so the tools never go stale when the engine or a game adds commands (ADR 0012). The cost: argument checking
happens in the game, not in the tool schema.

**One binary for both uses.** The command line works where MCP is not set up, and both share the client and launcher.

**No engine reference.** The tool builds quickly, cannot drift into using engine internals and keeps working when the
engine does not compile into a running game.

**Launch through `eng/run.sh`.** The script already builds and sets up the macOS library path for Vulkan layers.
Inferred: going through `/bin/bash` makes the launcher Unix only.

**A connection per request.** Simple and stateless; the overhead is irrelevant at debugging rates.

## Invariants, limits and known debts

- One game per port. `launch` refuses when something already answers; use `--port` for a second game.
- Debug is the default configuration (validation on) and Debug builds allocate per frame: judge allocations with
  `--config Release`.
- Game arguments that collide with the tool's options (`--port`, `--timeout`, `--pretty`, `--config`) are consumed by
  the tool.
- No Windows launcher.
- No automated tests of the client; the engine side of the protocol is tested.

## Tests and verification

The architecture test lists `Isopixel.Probe` with no allowed references. The protocol is covered on the server side by
`ProbeTests` (see [engine probe](../engine/runtime/probe.md)). The client is verified by use: `launch`, `status`, a few
commands, `stop`.

## Code map

| File | Contents |
| --- | --- |
| `tools/Isopixel.Probe/Program.cs` | Command line |
| `tools/Isopixel.Probe/ProbeClient.cs` | TCP client |
| `tools/Isopixel.Probe/GameLauncher.cs` | Launch, logs, stop |
| `tools/Isopixel.Probe/McpServer.cs` | MCP server and tools |
| `eng/probe.sh`, `eng/run.sh`, `.mcp.json` | Wrapper, game launcher, MCP registration |

Related: [engine probe](../engine/runtime/probe.md), [build, test and gates](build-test-gates.md),
[ADR 0012](../adr/0012-engine-probe.md).
