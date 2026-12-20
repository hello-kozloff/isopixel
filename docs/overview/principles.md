# Principles

The rules every subsystem follows, why each exists, and what enforces it. A rule without an enforcement decays, so most
of these fail the build or a gate when broken.

## 1. Genre rules live in modules or games, never in the core

The core knows cells, entities, component columns and views. It does not know a player, a survivor or a faction's goals.
A feature reaches the core only when at least two genres need it.

- **Why:** one genre assumption in the core (the prototype's single player) spread into the simulation, the renderer and
  the shaders, and had to be removed contract by contract in E0 and E1.
- **Cost:** contracts and adapters where a direct call would be shorter.
- **Enforced by:** separate assemblies and `tests/Isopixel.Tests/ArchitectureTests.cs`
  ([ADR 0006](../adr/0006-engine-not-game.md), [ADR 0008](../adr/0008-engine-modules-samples-layout.md)).

## 2. The simulation is deterministic

World and simulation code run on a fixed tick, take intent as input and never read wall-clock time, `System.Random`,
`Guid`, `Parallel` or LINQ.

- **Why:** replays, lockstep networking and turn-based play need the same input to give the same state. Retrofitting
  determinism into an engine is far more expensive than keeping it.
- **Cost:** explicit loops, an own seeded random source, parallelism only through jobs with an ordered merge.
- **Enforced by:** `eng/BannedSymbols.Deterministic.txt`, applied at compile time to projects that set
  `IsopixelDeterministic`. `Isopixel.Persistence` is exempt until E6.

## 3. Presentation never mutates the simulation

The renderer reads world and entity state. Smoothing, fades and interpolation are render-side only.

- **Why:** frame rate must not change what happens in the world, and headless tests must be able to run the rules.
- **Enforced by:** dependency direction (the simulation cannot reference the renderer).
- **Known exception:** the sample applies pick up and drop from `BuildScene`, outside the tick. A command stream (E4) is the
  place to move it.

## 4. Zero steady allocations in hot paths

Frames, ticks and streaming allocate nothing after warm-up.

- **Why:** a garbage collection inside an 8.3 ms frame is a visible hitch. It is cheaper to never allocate than to tune
  the collector.
- **Cost:** pools, spans, caller-owned buffers, struct contracts instead of closures and LINQ.
- **Enforced by:** allocation tests and the `steady-state allocations` line of the smoke runs
  ([build, test and gates](../tooling/build-test-gates.md)).

## 5. Content is data

Tiles, entities, items, animations, sprites and input bindings are versioned JSON with stable ids; art is PNG and glb.
Content is listed by manifests, never found by scanning folders.

- **Why:** a game adds content without touching engine code; a saved map stays readable after definitions are reordered;
  atlas order is explicit, so captures stay reproducible.
- **Enforced by:** schema checks that reject unknown properties, `SourceRulesTests`
  ([content](../engine/runtime/content.md), [ADR 0010](../adr/0010-content-definitions.md)).

## 6. Every rule has a headless test

Everything except the GPU path is testable without a window. The GPU path is checked by smoke runs, frame captures,
an occlusion audit and Vulkan validation layers.

- **Why:** a rendering rule that can only be judged by eye regresses silently. The wall cut has a CPU mirror of the
  shader maths for exactly this reason.

## 7. Measured gates

A milestone is done when what works, what was measured, what was deferred and the risks are written down, and a sample
uses the new feature. Behaviour that is not meant to change stays byte-identical against a recorded baseline
(`eng/regression.sh`).

## 8. Small, verifiable steps

Each milestone stops for review before the next one starts.
