# Regression baseline

The recorded outputs `eng/regression.sh` compares a build against. Why each gate exists and how to read a difference:
[build, test and gates](../../docs/tooling/build-test-gates.md).

Taken 2026-12-17 at be8e396 plus a whitespace-only fix of `HouseExitTests.cs`, after the visibility fixes (rounded cutaway
ends, wall caps, outlined openings, textured test sprites, wall thickness), which changed the audit lines and capture
hashes on purpose. Machine: Apple M1 Pro, MoltenVK 1.4.2, .NET 10.0.405, display awake (vsync 120 Hz).

## Commands that produced the files

| File | Command |
| --- | --- |
| `build.log` | `./build.sh` |
| `tour.log` | `CONFIG=Release eng/run.sh --tour` |
| `scenarios.log`, `captures.sha256` | `eng/capture-scenarios.sh <dir>` |
| `smoke-debug.log` | `eng/run.sh --smoke-frames 600 --smoke-resize --validation` |
| `smoke-rel.log` | `CONFIG=Release eng/run.sh --smoke-frames 600 --smoke-resize --validation` |
| `smoke-relTownWalk.log` | `CONFIG=Release eng/run.sh --smoke-frames 900 --town --walk --validation` |
| `smoke-relFly.log` | `CONFIG=Release eng/run.sh --smoke-frames 900 --fly --no-validation` |

## Recorded results

- `./build.sh`: green, 0 warnings, 272 tests (the suite has grown since; the gate requires at least 272).
- Tour and motion lines identical over 2 runs; audit lines and capture hashes identical over 2 runs.
- Validation errors and warnings 0.
- Steady allocations: Release resize 400 B in 1 frame (swapchain rebuild), `--town --walk` 0 B, `--fly` 56 B in 1 frame;
  Debug 417904 B over 370 frames (not a gate).

## Re-recording

Only when a change alters outputs on purpose: record the new files in their own commit and say why. Do not edit them by
hand.

Known state on 2026-12-20: `eng/regression.sh --quick` fails on `main` at the audit comparison (see the
[roadmap](../../docs/roadmap.md)).
