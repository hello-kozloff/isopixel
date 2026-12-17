# Visibility baseline (gate for E1)

Taken 2026-12-17 on branch `vis/visibility-fixes` at be8e396 plus the whitespace fix of `HouseExitTests.cs` (no code change).
It replaces `docs/milestones/E0-baseline/` as the regression reference: the visibility fixes (rounded cutaway ends, wall caps,
outlined openings, textured test sprites, wall thickness) change the audit lines and the capture hashes on purpose.
Machine: Apple M1 Pro, MoltenVK 1.4.2, .NET 10.0.405, display awake (vsync 120 Hz).
Raw outputs are the `*.log` files next to this one. The commands are the same as in `../E0-baseline/README.md`; `eng/regression.sh`
diffs against this directory.

## Results

- `./build.sh`: green, 0 warnings, **272 tests** passed.
- `--tour`: byte-identical over 2 runs and unchanged against the E0 baseline:
  ```
  tour: done at waypoint 22, skipped 0 (), 6253 frames, 0 captures, reached at frames 153 393 571 639 799 1051 1125 1435 1587 1659 1837 1999 2077 2229 2541 2693 3085 3317 3557 3989 5821 6253
  motion: spikes [] frames 6253, camera jerk px p50 1.00 p99 1.41 max 2.24, reversals 9; player on screen jerk px p50 0.00 p99 0.00 max 0.00; player off centre max 40 px
  ```
- Occlusion audit and PNG captures identical over 2 runs (`captures.sha256`). Against E0: fewer probes hidden (the cutaway
  opens more of what stands behind walls), different cut counts, a few sprites more or less (wall caps):
  ```
  audit scenario=inside player=1.000 player_nohole=1.000 probes=0.208 probe_count=24 cut=53 hidden=429 upper=1208 collapsed=1 sprites=5617
  audit scenario=upper player=1.000 player_nohole=1.000 probes=0.200 probe_count=15 cut=53 hidden=227 upper=729 collapsed=1 sprites=6092
  audit scenario=behind4 player=1.000 player_nohole=1.000 probes=0.247 probe_count=24 cut=41 hidden=370 upper=1482 collapsed=1 sprites=5350
  audit scenario=street player=1.000 player_nohole=1.000 probes=0.122 probe_count=24 cut=81 hidden=429 upper=1401 collapsed=2 sprites=5760
  audit scenario=doorway player=1.000 player_nohole=1.000 probes=0.085 probe_count=24 cut=12 hidden=263 upper=1278 collapsed=1 sprites=5675
  audit scenario=stairs player=1.000 player_nohole=1.000 probes=0.120 probe_count=24 cut=15 hidden=263 upper=1553 collapsed=0 sprites=6034
  audit scenario=peek player=1.000 player_nohole=1.000 probes=0.205 probe_count=24 cut=15 hidden=263 upper=1292 collapsed=1 sprites=5788
  ```
- Smoke runs, validation errors 0, warnings 0 in every run with validation:

| Run | Steady allocations | Note |
| --- | --- | --- |
| Debug, resize | 417904 B over 370 frames | was 312184 B in E0; Debug is not a gate |
| Release, resize | 400 B in 1 frame (301) | swapchain rebuild, unchanged |
| Release, `--town --walk` | **0 B** over 671 frames | unchanged |
| Release, `--fly` | 56 B in 1 frame (281) | unchanged |

## Gate rule for E1

Same as E0, against this directory: `./build.sh` green with at least 272 tests; `--tour` and every `audit` line
byte-identical; capture PNG hashes identical unless a step changes the atlas or draw order on purpose and says so (then a
new baseline is recorded in its own commit); Release smoke allocations equal to the table; validation clean.
