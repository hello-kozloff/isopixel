# Engine probe (debug port)

Read and drive a running isopixel game from the command line, scripts or Claude (MCP). Design: [ADR 0012](../adr/0012-engine-probe.md).

## Start

```sh
eng/run.sh --town --probe            # any game run; --probe-port N for another port (default 47811)
eng/probe.sh launch --town           # or let the client build, start (log in $TMPDIR/isopixel-probe/) and wait
eng/probe.sh status                  # up? (info), or the last lines of the launch log
eng/probe.sh stop                    # quit
```

Claude Code picks up the MCP server from `.mcp.json` (`eng/probe.sh mcp`): tools `isopixel_launch`, `isopixel_stop`,
`isopixel_status`, `isopixel_commands`, `isopixel_call`, `isopixel_screenshot` (returns the image), `isopixel_log`.

## Command line

```sh
eng/probe.sh help                              # every command the running game offers, with arguments
eng/probe.sh stats                             # frame timings, sprites, allocations, GC, world numbers
eng/probe.sh profile frames=300                # percentiles and the worst frames over the next 300 frames
eng/probe.sh player                            # the sample's player (game command)
eng/probe.sh player.walk right=1 frames=120    # walk right on screen for 120 frames, reply where it ended
eng/probe.sh world.region x=8 y=28 w=40 h=24 top=true    # the map as text with a legend
eng/probe.sh world.tile x=20 y=39              # one cell, every level, walls, lights
eng/probe.sh world.set x=20 y=39 tile=stone    # edit
eng/probe.sh entities x=20 y=39 radius=8       # who is around
eng/probe.sh entity.set index=5 X=22.5 Y=40.5  # teleport
eng/probe.sh pause; eng/probe.sh step frames=10; eng/probe.sh resume
eng/probe.sh press action=follow               # tap an input action (press action=move dir=up frames=30, key=F5, key=MouseLeft)
eng/probe.sh inspect                           # the exposed roots
eng/probe.sh inspect path=tuning               # any object by path; depth=2, all=true for private members
eng/probe.sh set path=tuning.HoleRadius value=90
eng/probe.sh invoke path=camera.SetZoom 'args=[4]'
eng/probe.sh shot --ui --max-width 1600        # PNG path of the next frame (scene, or with the ImGui overlay)
eng/probe.sh log grep=error                    # console lines (validation messages land here)
```

Arguments are `key=value` (values parsed as JSON when they parse: `3`, `true`, `[1,2]`) or one JSON object.
Options: `--port N` (or `ISOPIXEL_PROBE_PORT`), `--timeout MS` (long `step`, `wait`, `profile`), `--pretty`.
Exit codes: 0 ok, 1 command error, 2 no game.

## Protocol

TCP on 127.0.0.1, one JSON object per line each way:

```
> {"id": 1, "cmd": "world.tile", "args": {"x": 20, "y": 39}, "timeoutMs": 15000}
< {"id": 1, "ok": true, "frame": 812, "result": {...}}
< {"id": 2, "ok": false, "frame": 813, "error": "missing argument 'x' (an integer)"}
```

Commands run on the main thread between frames, in arrival order. `frame` is the host's frame count when the reply was made.

## Paths (inspect, set, invoke)

`root.Member.Member[index]`: roots are what the host and the game exposed (`inspect` with no path lists them:
`camera`, `frameStats`, `worldStats`, `renderer`, `input`, `options`, `quitDialog`, `world`, `tiles`, `sim`, `store`, and in the
character sample `game`, `tuning`, `driver`, `visibility`, `playerInput`, `dayClock`, `editor`, `sampleOptions`).
Members are properties and fields (public; private ones with `all: true`), indexes work on arrays, lists and dictionaries
(`store.X[0]`, `store.X[-1]`). `set` converts the JSON value to the member's type (numbers, booleans, strings, enum names,
records) and writes modified structs back into their parents. `invoke` picks the overload that takes the arguments.

## Adding to a game

```csharp
public void Load(GameContext context)
{
    var probe = context.Probe;
    probe.UseTiles(tiles);                 // world.* names, tiles
    probe.UseSimulation(sim);              // entities, entity.*
    probe.Expose("doors", _doors);         // inspect/set/invoke path root
    probe.Command("doors.open", "Opens every door of a building.", "building: id", a =>
    {
        var opened = _doors.OpenAll(a.GetInt("building"));
        return new { opened };             // anything JSON-serialisable
    });
    probe.Command("doors.wait", "Replies once every door is shut.", "", _ =>
        ProbePending.When(() => _doors.AllShut, () => new { shut = true }));
}
```

Handlers run on the main thread; throw `ProbeException` for an error the caller should read.

## Notes

- Pause keeps rendering and reading input; the game gets a zero time step. `step` pauses and runs N frames of 1/120 s.
- Automation runs (`--tour`, `--scenario`) read input neutral, injected input included: they stay hermetic.
- A follow camera moves itself back after `camera.set`; press `follow` (F) first to free it.
- `mouse` moves ImGui's mouse position (what the game reads) until the real mouse moves over the window.
- Loopback only and no authentication: never ship a build that accepts `--probe`.
