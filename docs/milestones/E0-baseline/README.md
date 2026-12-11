# E0 baseline (before any E0 change)

Taken 2026-12-11 on `main` at 9f60045 (branch `e0/engine-sample-split` created from it, no code change yet).
Machine: Apple M1 Pro, MoltenVK 1.4.2, Vulkan 1.3.357, .NET 10.0.405, display awake (vsync 120 Hz).
Raw outputs are the `*.log` files next to this one.

## Commands

| Log | Command |
| --- | --- |
| `build.log` | `./build.sh` |
| `tour.log` | `CONFIG=Release eng/run.sh --tour` |
| `scenarios.log` | `eng/capture-scenarios.sh <dir>` (PNG hashes in `captures.sha256`) |
| `smoke-debug.log` | `eng/run.sh --smoke-frames 600 --smoke-resize --validation` |
| `smoke-rel.log` | `CONFIG=Release eng/run.sh --smoke-frames 600 --smoke-resize --validation` |
| `smoke-relTownWalk.log` | `CONFIG=Release eng/run.sh --smoke-frames 900 --town --walk --validation` |
| `smoke-relFly.log` | `CONFIG=Release eng/run.sh --smoke-frames 900 --fly --no-validation` |

## Results

- `./build.sh`: green, 0 warnings, **245 tests** passed.
- `--tour` (identical in 4 of 5 runs, including 2 runs of a build with deterministic streaming):
  ```
  tour: done at waypoint 22, skipped 0 (), 6253 frames, 0 captures, reached at frames 153 393 571 639 799 1051 1125 1435 1587 1659 1837 1999 2077 2229 2541 2693 3085 3317 3557 3989 5821 6253
  motion: spikes [] frames 6253, camera jerk px p50 1.00 p99 1.41 max 2.24, reversals 9; player on screen jerk px p50 0.00 p99 0.00 max 0.00; player off centre max 40 px
  ```
  The first run (`tour-run1-keyboard-disturbed.log`, 3431 frames) is invalid: the owner switched windows with Cmd+Shift
  shortcuts while it ran, and the tour reads live keys (Shift = run). Phase 0 of the E0 plan makes automation runs ignore
  live input.
- Occlusion audit, identical over 2 runs, PNG captures bit-identical over 2 runs (`captures.sha256`):
  ```
  audit scenario=inside player=1.000 player_nohole=1.000 probes=0.333 probe_count=24 cut=50 hidden=429 upper=1208 collapsed=1 sprites=5618
  audit scenario=upper player=1.000 player_nohole=1.000 probes=0.333 probe_count=15 cut=52 hidden=227 upper=729 collapsed=1 sprites=6095
  audit scenario=behind4 player=1.000 player_nohole=1.000 probes=0.458 probe_count=24 cut=39 hidden=370 upper=1482 collapsed=1 sprites=5353
  audit scenario=street player=1.000 player_nohole=1.000 probes=0.333 probe_count=24 cut=77 hidden=429 upper=1401 collapsed=2 sprites=5759
  audit scenario=doorway player=1.000 player_nohole=1.000 probes=0.294 probe_count=24 cut=38 hidden=263 upper=1278 collapsed=1 sprites=5674
  audit scenario=stairs player=1.000 player_nohole=1.000 probes=0.235 probe_count=24 cut=13 hidden=263 upper=1553 collapsed=0 sprites=6032
  audit scenario=peek player=1.000 player_nohole=1.000 probes=0.458 probe_count=24 cut=38 hidden=263 upper=1292 collapsed=1 sprites=5786
  ```
- Smoke runs, validation errors 0, warnings 0 in every run with validation:

| Run | Steady allocations | Note |
| --- | --- | --- |
| Debug, resize | 312184 B over 371 frames | Debug codegen allocates (known since M1); not a gate |
| Release, resize | 400 B in 1 frame (301) | the swapchain rebuild of the resize (known since M1) |
| Release, `--town --walk` | **0 B** over 670 frames | |
| Release, `--fly` | 56 B in 1 frame (282) | known since M7.6 |

## Gate rule for E0

After every phase: `./build.sh` green with 245 tests (more only if a phase adds architecture tests); `--tour` lines and
every `audit` line byte-identical to the above; capture PNG hashes identical (atlas layout and draw order unchanged);
Release smoke allocations equal to the table (0 B for `--town --walk`); validation errors and warnings 0.
