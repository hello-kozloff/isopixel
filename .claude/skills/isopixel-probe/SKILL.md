---
name: isopixel-probe
description: Read, drive and debug a running isopixel game through the engine probe (MCP tools isopixel_* or eng/probe.sh). Use when you need to see the game, check state, reproduce a bug, measure performance, press keys, step time or change values in a live run.
---

# isopixel probe

The engine serves a debug port with `--probe` (ADR 0012, docs/engine/runtime/probe.md). Two ways in:

- **MCP** (from .mcp.json): `isopixel_launch` {args: ["--town"]} builds and starts the game and waits;
  `isopixel_commands` lists live commands; `isopixel_call` {cmd, args}; `isopixel_screenshot` {ui, maxWidth} returns the image;
  `isopixel_status` (exit code and log tail after a crash); `isopixel_log`; `isopixel_stop`.
- **Shell** (works without MCP): `eng/probe.sh launch --town` (or `eng/run.sh --town --probe` awaited with a short timeout so it
  moves to the background), then `eng/probe.sh CMD key=value ...`; `eng/probe.sh shot --ui` prints a PNG path to Read.

## Debugging loop

1. Reproduce: launch with the flags of the report (`--town`, `--builder`, `--map PATH`, `--entities N`). Look first:
   screenshot, `player`, `camera`, `stats`.
2. Freeze: `pause`, then `step frames=N` for exact, repeatable time; `timescale value=0.25` for slow motion.
3. Drive: `player.walk right=1 down=0 frames=60`, `press action=follow`, `press action=move dir=up frames=30`, `key=MouseLeft`.
4. Read: `world.region ... top=true` (map as text), `world.tile`, `entities`, `entity index=N`, `inspect path=...`
   (`inspect` alone lists roots, `all=true` shows private fields like `game._driver`).
5. Change: `set path=tuning.HoleRadius value=90`, `entity.set index=0 X=20.5 Y=39.5`, `world.set`, `invoke path=editor.Undo`.
6. Measure: `profile frames=300` (percentiles, worst frames, allocations), `stats history=true`.
7. Check the console: `log grep=error`, `log since=N` for new lines; Vulkan validation goes there.

## Rules

- Follow the repo rules: no long dashes; screenshots of the game window only (the probe's captures are).
- Debug builds allocate about 1.1 KB per frame on their own (baseline): judge allocations on Release (`config: "Release"`).
- Stop the game you launched when done (`isopixel_stop` / `eng/probe.sh stop`).
- New engine or game state worth reading: add `context.Probe.Expose` or `Command` in the game's Load, not a one-off print.
