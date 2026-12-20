# Character camera

`Isopixel.Modules.CharacterCamera` moves the camera with one character: locked on them by default, or a spring follow
with look-ahead, plus a pan toward the cursor while aiming.

## What it is

One class, `CameraRig`, that writes the centre of the engine's `IsoCamera` each frame. It is headless, deterministic,
allocation free and references only `Isopixel.Core`. It knows nothing about entities: the game passes points and
velocities in art pixels.

## Why it exists

The camera of a character game is a feel decision, not an engine invariant: an RTS wants a free camera with edge
scrolling. The engine therefore owns the pixel-perfect camera and free panning, and following one character is an
opt-in module ([ADR 0006](../adr/0006-engine-not-game.md)).

The first follow camera (prototype M3) was a plain exponential smoothing with no view ahead of the walker and none
toward the cursor. M7.5 replaced it with this rig and M7.6 tuned it after playtests.

## Abstractions

| Member | Meaning |
| --- | --- |
| `Follow(camera, anchor, walk, pan, dt)` | one frame: smooths the walk velocity, updates look-ahead and pan, moves the camera |
| `Step(camera, target, dt)` | one spring step toward a target |
| `Snap(camera, target)` | jump there at rest, clearing look-ahead and pan (start, teleport, follow switched back on) |
| `Spring(position, velocity, target, omega, dt)` | static: one exact critically damped step |
| `LookAhead(velocity)` | `LookAheadSeconds` ahead, at most 64 art px |
| `AimPan(cursor, viewport)` | static: cursor offset from screen centre to pan, in device pixels |
| `Locked`, `Frequency`, `LookAheadSeconds` | settings (default: locked, 14 1/s, 0.35 s) |
| `Lead`, `Pan` | the offsets applied in the last `Follow` |

| Constant | Value |
| --- | --- |
| `DEFAULT_FREQUENCY` | 14 1/s |
| `LOOK_AHEAD_SECONDS` / `LOOK_AHEAD_MAX` | 0.35 s / 64 art px |
| `LOOK_AHEAD_FREQUENCY` | 5 1/s |
| `VELOCITY_SMOOTHING` | 0.2 s |
| `AIM_FREQUENCY` | 8 1/s |

## How it works

### Coordinates

Everything the rig handles is in **art pixels** of the iso screen space, except `AimPan`'s input, which is device pixels
relative to the screen centre (the caller divides the result by the zoom). See [core](../engine/core.md) for the
projection.

### The spring

A critically damped spring never overshoots. Each step is the exact solution for a target held during the step, so any
frame time is stable:

```
offset = position - target
decay  = exp(-omega * dt)
temp   = (velocity + omega * offset) * dt
velocity' = (velocity - omega * temp) * decay
position' = target + (offset + temp) * decay
```

The error falls to 1 percent in about 6.6 / omega seconds: under half a second at the default 14.

### One frame of Follow

1. Non-finite walk or pan input (a cursor outside the window) counts as zero.
2. The walking velocity goes through an exponential average with a 0.2 s time constant, so a key tap barely moves it.
3. The look-ahead target (0.35 s of that velocity, capped) and the aim pan each run through their own springs, slower
   than the follow spring (5 and 8 per second).
4. **Locked** (default): the camera is set to anchor plus pan; no spring and no look-ahead.
   **Unlocked**: the follow spring moves toward anchor plus look-ahead plus pan.
5. If the camera or an offset became non-finite, `Snap` to the anchor.

`AimPan` does nothing while the cursor is within min(w, h) / 3 of the centre, then rises smoothly (smoothstep) to a pan
of min(w, h) / 2 when the cursor is that far or farther.

### How the sample wires it

`SimulationDriver.Advance` runs after the fixed ticks:

```mermaid
flowchart LR
  A[interpolated position and height] --> B[camera.Anchor = feet on screen]
  B --> C[Rig.Follow: anchor lifted to the chest, walk velocity, aim pan]
  C --> D[camera.SnappedOrigin]
```

- The followed point is the chest, 20 art px above the feet, using height (level plus stair lift) so stairs are smooth.
- Walking velocity is the last tick's displacement projected to screen.
- The settings come from `VisibilityTuning` each frame (`CameraLocked`, `CameraFrequency`, `LookAheadSeconds`), edited in
  the [visibility panel](character-visibility/README.md).
- Starting to follow calls `Snap`. Turning follow off (F) clears `Anchor` and leaves the camera to the runtime's
  `CameraController` (pan and drag); see [input](../engine/runtime/input.md).
- While following, scroll zoom is about the screen centre: zooming about the cursor would be pulled back at once.
- Fixed scenarios start already settled on the chest, so frame N does not depend on convergence.

### Pixel stability (engine side)

The rig produces fractional positions. Stability comes from the engine: `IsoCamera` has integer zoom steps (1, 2, 3, 4,
6, 8) and snaps its origin to whole device pixels. With `Anchor` set, the origin is derived from the rounded anchor, so
a character followed at a steady distance stays on the same screen pixel while the world scrolls in whole pixels.
`FramePacer` snaps frame periods to the refresh interval so timing jitter does not reach the springs
([core](../engine/core.md)). The sample's default zoom is the step nearest 1.5 x the content
scale (3 on Retina; it was 2 until a playtest found the view too far out).

## Why this approach

**Critically damped spring instead of exponential smoothing.** It carries velocity, so direction changes are smooth,
and it cannot overshoot. The exact per-step solution avoids instability on long frames.

**Locked by default.** A playtest reported that the camera chased the player jerkily and should stick to the centre.
The spring follow remains a panel toggle. With the lock, the tour measures 0.00 px of player jerk on screen. Project
Zomboid follows hard as well ([references](character-visibility/pz-references.md)).

**Separate springs for look-ahead and pan.** With one spring, a key tap or a wall bump swung the view. Now a tap moves
the lead under 2 px, walking leans in over about half a second, and stopping glides back.

**Look-ahead from an averaged velocity, capped.** Same reason; the cap keeps fast movement from pushing the character
far off centre.

**Integer zoom only.** Project Zomboid zooms in smooth percentages; Isopixel keeps whole steps so art pixels stay
square and do not shimmer ([ADR 0004](../adr/0004-sprite-batching-and-shaders.md)).

**Module depends only on Core.** It takes points, not entities, so any game object can be followed and the rig is
testable without a world.

## Invariants, limits and known debts

- One target; no camera bounds, no edge scroll, no rotation. A camera mode contract (follow, free strategy camera) and
  a decision on rotation are roadmap E2 ([roadmap](../roadmap.md)). Open recommendation from the E1 review: an
  `ICameraMode` contract in the runtime, camera settings leaving `VisibilityTuning`, no rotation for now.
- The chest height is a separate constant in `SimulationDriver` (`PLAYER_CHEST_HEIGHT`) that equals
  `SeeThroughHole.CHEST_HEIGHT` by hand.
- Vertical speed on stairs is not part of the walk velocity fed to the look-ahead.
- Remaining screen spikes of 4 to 5 px at the start and end of a climb (measured with the spring follow, M7.6), where
  vertical screen speed changes by a level per cell.
- `IsoCamera.SnappedOrigin` with an anchor allocates 72 B per call in unoptimised (Debug) builds; Release is 0 B.

Motion metrics, `--tour` (Release, fixed 1/120 s step, zoom 2, 3200x1800, device pixels, 2026-12-11):

| Run | player on screen jerk p50 / p99 / max | world scroll jerk p50 / p99 / max |
| --- | --- | --- |
| before height interpolation | 0.00 / 32.58 / 100.12 | 0.00 / 1.41 / 2.83 |
| M7.6, spring follow | 0.00 / 1.41 / 5.10 | 1.00 / 2.24 / 2.83 |
| baseline of 2026-12-17, locked (M1 Pro) | 0.00 / 0.00 / 0.00 | 1.00 / 1.41 / 2.24 |

A 1 px scroll jerk is the whole-pixel scroll at 2.6 device px per frame (2, 3, 3, 2, ...).

## Tests and verification

| Test file | What it pins |
| --- | --- |
| `tests/Isopixel.Tests/Modules/CharacterCamera/CameraRigTests.cs` | settles within 0.5 s without overshoot, stable on long frames, look-ahead bounded, aim dead zone and limit, zoom on steps |
| `tests/Isopixel.Tests/Modules/CharacterCamera/CameraFeelTests.cs` | key tap, lean and glide back, locked camera, pan easing and bad input, anchored walker keeps its pixel, frame pacer |

The regression gate compares the `--tour` motion line byte for byte ([build, test, gates](../tooling/build-test-gates.md)).

## Code map

| File | Contents |
| --- | --- |
| `src/Isopixel.Modules.CharacterCamera/CameraRig.cs` | springs, look-ahead, aim pan |
| `src/Isopixel.Core/Iso/IsoCamera.cs` | zoom steps, anchoring, snapped origin |
| `src/Isopixel.Runtime/CameraController.cs` | free pan, drag, zoom |
| `samples/Sample.Character/Sample.Character/SimulationDriver.cs` | wiring to the player |

Related articles: [core](../engine/core.md), [character visibility](character-visibility/README.md),
[input](../engine/runtime/input.md), [sample character](../samples/sample-character.md).
