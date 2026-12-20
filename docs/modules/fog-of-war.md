# Fog of war

`Isopixel.Modules.FogOfWar` remembers which cells have ever been seen. Its `.Render` half, `SightWindow`, turns that
memory and the current line of sight into the per-cell shade the sprite shader reads: lit, remembered, or never seen.

## What it is

- `SeenMemory` (headless, deterministic): a bounded bit set of seen cells per level.
- `SightWindow` (`Isopixel.Modules.FogOfWar.Render`): a 192x192 window of cell states around the player, animated into
  shades and packed for a GPU storage buffer.

Who can see what *now* is not decided here: that is `VisionField` in
[character visibility](character-visibility/README.md), which also writes into `SeenMemory`.

## Why it exists

Before M7.5 a character under a roof was simply hidden from outside, nothing showed what the player could see, and
there was no memory of explored ground. A top-down view shows everything around the character, so information that a
character should not have (who is behind a wall) has to be removed by the renderer, and already explored places
should still read as a map. Without this module the line of sight would only fade entities; the world itself would
look the same seen or unseen.

## Abstractions

| Type | Assembly | Responsibility | Produced / consumed by |
| --- | --- | --- | --- |
| `SeenMemory` | FogOfWar | `Mark`, `IsSeen`, `Clear`, `Version` | marked by `VisionField.Update`; read by `SightWindow` |
| `SightWindow` | FogOfWar.Render | states and shades per cell; `Update`, `Build`, `Animate`, `Disable`, `Mask` | driven by `VisibilitySystem`; uploaded by `SpriteRenderer.SetSight` |
| `SightMask` | Isopixel.Render | engine contract: packed data, version, origin, level | `SightWindow.Mask` returns it |

The split follows the module rule: memory is deterministic game state with no GPU dependency; the window is a
presentation buffer. `SightMask` is a `readonly ref struct` in the engine, so the renderer never names a module type
([ADR 0008](../adr/0008-engine-modules-samples-layout.md)). `FogOfWar.Render` references `CharacterVisibility` (for
`VisionField`) and `BuildingInteriors` (for `StructureMap`).

## How it works

### SeenMemory

Per level there are 8x8 **chunk slots**. A chunk (32x32 cells) maps to the slot given by its chunk coordinates modulo
8, and each slot is tagged with the chunk it holds. A slot is 16 `ulong` words, one bit per cell. Marking a cell of a
different chunk into an occupied slot clears it and retags it. The whole structure is 8 levels x 64 slots x 128 bytes =
64 KiB of bits, allocated once.

So the memory covers any 256x256 cell area per level without aliasing; walking further than that forgets the chunk
whose slot is reused. `Version` increases when a cell is seen for the first time.

### SightWindow: states

One byte per cell of a `SIDE` = 192 window: `UNSEEN` 0, `SEEN` 1, `VISIBLE` 2. The origin is the player's cell minus
96, snapped down to 16 cells, which keeps a margin of 80 to 96 cells on every side. At zoom 1 on a 3200x1800 screen
the corners are 53 cells from the player and roofs of higher storeys sit three cells further per level.

`Update(vision, seen, structure)` is called only when the vision field recomputed (and, above the ground, after a
relabel):

- if the origin and level are unchanged, only the previous vision square is demoted from visible to seen and the new
  visible cells are set;
- if the window moved, the level changed, or (above ground) the structure or the player's own building changed,
  `Build` refills the window from `SeenMemory` and the vision field, and shifts the existing shades with the origin.

### SightWindow: shades and fading

The shader reads a **shade** per cell, not the state: 0 never seen, 128 seen, 255 in sight. `Animate(dt)` moves each
shade toward its target over `FadeSeconds` (default 0.25 s from never seen to in sight, half that from seen to in
sight). Only a dirty rectangle of cells that can still move is visited, usually the vision square. `Version` changes
only when data changed, so the renderer uploads only then. The first build after `Disable` starts settled.

### SightWindow: other buildings

The buffer has two halves of 192x192 bytes. The first is the cell's own shade. The second starts as a copy and is
raised for buildings other than the player's, so that a building is shaded as a whole instead of cell by cell:

- every cell of the building takes the brightest shade on the ring of cells around it (diagonal corners excluded),
  so a roof is lit when a facade is;
- the cells just south of the building (per column, south of its southernmost cell) take the brightest shade along
  that side, and likewise east per row. Walls standing there are one facade. Per column and per row, not per bounds,
  so the notch of an L-shaped building is shaded as one too.

Above the ground, other buildings are **exempt**: their cells on the player's storey count as in sight. Seen from an
upper window they would otherwise show as black bands across the town while the ground below stayed lit.

### What the shader does with it

`sprite.vert` reads the shade for the cell each sprite stands on. In short: a wall reads the facade half on its own
cell and also takes the cell across its edge (a stub seen from inside stays lit); floors and roofs above the player's
level read the facade half; anything below the player's level reads the cell above it on the player's level, at least
128 (seen through open air, never black). Shade 255 is unchanged light; 128 is light x0.45 with 80 percent grey; 0 is
x0.08 and fully grey; linear between. The mesh cache is never rebuilt for this. Details:
[sprites and shaders](../engine/render/sprites-and-shaders.md).

## Why this approach

**Bits in a tagged torus, not per-chunk storage or a growing set.** Bounded memory, no allocation, no bookkeeping with
chunk streaming. The price is forgetting beyond 256 cells and nothing surviving a restart. Saving was deferred to the
prototype's M9 milestone, now part of persistence ([persistence](../engine/persistence.md)).

**Shade in the sprite shader from a storage buffer, not baked into meshes.** Line of sight changes on almost every
step; baking it would rebuild chunk meshes constantly. Project Zomboid B42 draws visibility polygons for the same
reason (see [references](character-visibility/pz-references.md)); a per-cell buffer was chosen here. Inferred: it
matches the engine's per-instance cell id and needs no geometry pass.

**The CPU stores exactly the bytes the GPU reads.** M7.7 removed a per-frame repack.

**Window of 192, not 128.** With 128 cells the margin was 48 to 64 cells and remembered ground at the screen corners
went black in a hard square at zoom 1. Growing the window cost about +0.08 ms until animation was limited to changed
cells (2026-12-11).

**Fade cell shades.** Without it the cone edge, door frames and turning flickered cell by cell (added in M7.6).

**Animate on the CPU.** Inferred: it keeps one buffer and no time input in the shader; no source states the
alternative.

## Invariants, limits and known debts

- One viewer, one memory, no factions; per-faction fog is roadmap work ([roadmap](../roadmap.md), E2).
- Memory is not saved, and `SeenMemory.Clear` and `Version` have no caller today: loading another world in the same
  process does not clear memory by itself.
- Only cells on the player's level are marked. Lower levels are shaded from the column above them, not remembered
  separately.
- Cells outside the window read as never seen.
- The shader holds one sight window; several viewers need a different buffer layout.
- Never seen ground is nearly black, so a fresh start shows mostly black around the first view cone. This is intended
  (the reference game behaves the same).
- Constructor runs `Pack`, `ShiftShade` and `Animate` once so their fully optimised code is compiled at load, not
  inside a frame (1 to 2 ms each otherwise).

Measured costs (Release, `--walk` smoke, 2026-12-10 and 2026-12-11; machine not stated in the reports): sight window
avg 0.05 ms in M7.5 and 0.086 to 0.062 ms (max 1.48 to 0.30 ms) across the M7.7 change.

## Tests and verification

`tests/Isopixel.Tests/Modules/FogOfWar/SightWindowTests.cs`: incremental updates equal a full rebuild over a 40 step
walk; the window reaches the screen corners at zoom 1; shades settle on their states after moving and shifting; an
L-shaped building shades its notch facade as one; a roof takes the brightest shade around its building.

`SeenMemory` is exercised through `tests/Sample.Character.Tests/World/VisionFieldTests.cs` (seen cells survive turning
away; levels are separate). The slot retag behaviour has no dedicated test.

## Code map

| File | Contents |
| --- | --- |
| `src/Isopixel.Modules.FogOfWar/SeenMemory.cs` | tagged chunk-slot bit torus |
| `src/Isopixel.Modules.FogOfWar.Render/SightWindow.cs` | states, shades, facade pass, packing |
| `src/Isopixel.Render/SightMask.cs` | engine contract the renderer consumes |
| `src/Isopixel.Render/Shaders/sprite.vert` | reads and applies the shade |

Related articles: [character visibility](character-visibility/README.md),
[building interiors](building-interiors.md), [sprites and shaders](../engine/render/sprites-and-shaders.md),
[persistence](../engine/persistence.md).
