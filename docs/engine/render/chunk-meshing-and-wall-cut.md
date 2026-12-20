# Chunk meshing and wall cut

How world tiles become sprite instances that are cached per chunk, how the view hides upper storeys, how wall corners
join, and how the screen-space wall cutaway is shaped.

## 1. What it is

`ChunkMeshCache` turns each loaded `Chunk` (32x32 cells, 8 levels) into a block of `SpriteInstance`s once, and each
frame copies the blocks that touch the viewport into the frame's instance span. While copying, it applies two optional
cuts: a level cut (hide or fade storeys above the player) and a wall cut (lower walls to stubs inside a screen window).
It is pure CPU code on sprite regions, so it runs in tests without a GPU.

## 2. Why it exists

Generating instances for every tile every frame would cost work proportional to the loaded world, although tiles rarely
change. Without the cache, a still camera would pay for thousands of projections, depth keys and light lookups each
frame. Without the cuts, an indoor player is hidden behind the front walls and the roof.

## 3. Abstractions

All in `Isopixel.Render` unless noted.

| Type | Responsibility | Who implements, who consumes |
| --- | --- | --- |
| `ChunkMeshCache` | Cache, rebuild, collect | built by a game from atlas regions; called every frame |
| `ILevelCut` | `Enabled`, `Level`, reveal fade, `HiddenTouches`, `Alpha(slot, x, y, level)` | `NoLevelCut` here; `ViewCutLevels` in the building interiors render adapter |
| `IWallCut` | `Active`, `Level`, `CornerRadius`, `Touches`, `CutAt(slot, x, y)` | `NoWallCut` here; `CutawayWalls` in the adapter |
| `WallCutState`, `WallCut` (`Isopixel.World`) | Stub height and window ends of one edge; `FULL = 100` means uncut | produced by the cut, consumed here |
| `WallSlot` (`Isopixel.World`) | None, North, West, Post | mesh metadata, instance, shader |
| `TileDef` (`Isopixel.World`) | Sprites per edge, `SpriteCorner`, `SpritePost`, `Post`, `Opening`, `Layer`, `OffsetY`, tags | content |
| `LightField` (`Isopixel.World`) | Lamp colour per cell, occluded by walls | used during rebuild |

Both `Collect` cut parameters are generic with a `struct` constraint. The policy of which walls to cut lives in the
[building interiors](../../modules/building-interiors.md) module; the renderer only draws what the cut answers.

## 4. How it works

### Mesh layout

A mesh holds the instance array, the chunk version and two stamps it was built from, and:

- `LevelEnd[level]`: instances are emitted level by level, so "everything up to level L" is a prefix;
- `RowStart` and `RowBox`: the first instance and screen box of each row (level times 32 plus local y);
- `Cell`: 16 bits per instance with local x and y, wall slot, a door bit and a joint bit, so the cuts can find walls
  without reading the world again.

The array only grows (count plus a quarter plus 16), because meshes are pooled across chunks. `Reserve` pre-creates
spare meshes and `Retain` returns meshes of unloaded chunks to the pool.

### When a mesh is rebuilt

A mesh is rebuilt on first use, or when any of these differ:

| Trigger | Covers |
| --- | --- |
| `Chunk.Version` | tile, wall and light edits in this chunk |
| `LightField.Stamp` | lamps added or removed in the 3x3 chunks around |
| join stamp | versions of the west and north chunks, whose walls can add a corner post on this chunk's edge rows |

Changing the sun does not rebuild anything: only lamp light and sky openness are baked in.

### Rebuild

1. If lamps are near, `LightField.Compute` floods each lamp through open edges (solid walls and blocks stop it,
   doorways let it through), with a radius of at most 12 cells and a squared falloff, into a per-cell colour.
2. The highest tile per column is found; a cell at or above it has open sky.
3. Instances are counted, then emitted: the floor or block tile, the north wall, then the west wall or a joint post.
   Position comes from `IsoProjection.ToScreen` plus `TileDef.OffsetY`, depth from `DepthKey` with the tile's layer,
   and the light, cell and opening words are filled in.

### Collect

```mermaid
flowchart TD
  C[for each chunk] --> B{screen bounds touch view?}
  B -- no --> C
  B -- yes --> M[get or rebuild mesh]
  M --> L[levels below viewer: block copy of visible rows]
  L --> V{viewer level: fading or cut?}
  V -- yes --> P[CopyPatched]
  V -- no --> R[block copy]
  P --> U{upper levels touched by the level cut?}
  R --> U
  U -- no --> R2[block copy]
  U -- yes --> A[per instance alpha: copy, fade or skip]
```

Chunk bounds are deliberately generous (sprites up to 128 high and 64 wide). Inside a chunk, rows whose box misses the
view are skipped and neighbouring rows are merged into one copy. The output is mapped GPU memory and is written strictly
in order. Untouched runs are block copies; only patched instances are copied through a local. `total` counts
everything that wanted a slot, so a full buffer shows up as dropped sprites. `LastHidden` counts what the level cut
left out.

Overloads without a level cut take a `maxLevel` and draw every level up to it. A disabled level cut falls back to them.

### Level cut

With the cut enabled, levels up to the viewer's are copied whole (the darkening of lower floors happens in the shader).
Higher levels are filtered per instance by `levels.Alpha(slot, x, y, level)`: ownership is by building, so the south and
east walls and posts of a house go with that house. An alpha below 1 is written into the tint alpha, keeping the colour,
and the shader dithers it. A reveal fade on the viewer's level goes through the same patch path.

### Wall joins

Walls live on the north and west edge of a cell, so two walls can leave a corner wrong:

- Inner corner (north and west wall in one cell): the north slab owns the corner square, the west wall draws its
  `SpriteCorner`, the slab without that square.
- Outer corner (a north wall ends here from the west, a west wall ends here from the north, the cell has neither): the
  mesher adds the `SpritePost` as a joint post. The north wall's post wins, then the west wall's. Neighbours across a
  chunk border are read through the world, which is why the join stamp exists. Hand-placed posts and walls without
  joint sprites join nothing, and a joint post carries no opening and is never a door.

The world has no wall on the post's edge, so the cut has nothing to ask about it. `JointCut` derives it: the post is
cut only if both walls it joins are cut, with the higher stub and the union of their windows; beside a standing wall it
stays whole.

### The wall cut shape

The cut is defined in screen space, per wall edge, by a stub height `h` and a window `left..right` in art pixel x, with
a corner radius. Inside the window the wall keeps only `h` art pixels above the base of its front face; outside it
stands whole. At the window ends the cut line rises through a quarter circle to a vertical edge. This is the look of the
Project Zomboid cutaway, computed analytically.

The base of the front face, relative to the anchor (bottom centre of the sprite minus 32), is a line with slope +0.5
for north walls, -0.5 for west walls and a V for posts, shifted down by `CUT_BASE_OFFSET = 1.6` (the slab depth,
0.05 tiles). The removed region is a signed distance:

```text
q = (min(x - left, right - x), height - stub)
w = (r, r) - q
d = length(max(w, 0)) + min(max(w.x, w.y), 0) - r      // negative = removed
```

Three details make the result read as a solid wall:

- Cap: just inside the removed region, a band as deep as the slab is drawn lit (brightness 1.3) with a dark back edge
  (0.7). It is the laid-open top along the cut line, and the end face on the one side the camera can see (left end of a
  north slab, right end of a west slab, both for a post).
- Front edge: the first pixel of kept wall under the line is darkened (0.75).
- Openings: a window or doorway keeps a pale 1 pixel outline where the cut removed the wall, except over the player's
  body box, so it never strikes through the character.

While collecting, `CopyPatched` writes `Cut` (stub, slot, rim bit, radius) and `CutSpan` into the copy; the cached mesh
stays whole. Doors need special handling. A door slab that lies completely inside the window (shrunk by the radius) is
dropped when it has no opening, because its two jambs alone looked like slivers; with an opening it is cut to the floor
without a cap, leaving the outline. A door at a window end is cut to the floor and keeps the rounded rise.

The shader applies the rule per art pixel. `SpriteInstance.CutDistance`, `CutCap`, `CutPixelAt` and `OpeningOutline`
repeat it on the CPU, returning kept, removed or outline, so occlusion audits can measure what stays visible.

### Wall thickness

`SceneView.WallThickness` can draw walls thicker or thinner than their art. When it differs from 1.6, the fragment shader
redraws the top face of north and west walls from the slab geometry, sampling the art's top at the same share of its
depth, and the cap takes the same depth.

### Who decides the windows

The producer is `Cutaway` in building interiors: rooms in view get a window from their leftmost to rightmost corner,
narrowed per edge to the run of cut edges. Today the stub is 10 pixels, the radius 8 and the cut applies in the same
frame, with no animation. See [building interiors](../../modules/building-interiors.md).

## 5. Why this approach

### Cache per chunk, patch in the copy

The cut state changes with every step of the player; meshes do not. Writing cuts only into the frame copy keeps the
cache valid. Cost: a per-instance loop over the viewer's level wherever a cut touches the chunk.

### Block copies with row culling

Row boxes cut the sprites submitted in an indoor scene from 10454 to 5691 when they were introduced, without giving up
block copies. Cost: 33 row starts and boxes per level per mesh.

### Struct generics for the cut contracts

The cache once named the cut classes directly. Moving them into optional modules needed an engine contract; generic
struct parameters let the JIT specialise `Collect` per pair, so there is no interface dispatch and no boxing on a hot
path. The port was verified byte-identical. Timing runs were too noisy to show a difference; fly collect may be slightly
slower (0.150 against 0.173 ms), and a microbenchmark was suggested before adding more cuts.

### Posts added by the mesher

Before, maps needed hand-placed head or post tiles at corners. Deriving them from the two walls removes that chore.
Cost: the join stamp, a second count path and the `JointCut` rule. The first version forgot the cut: inside a house the
front walls dropped to stubs while the added post stayed whole.

### A screen-space window instead of per-cell height changes

The first cutaway lowered each wall edge separately to a stub, animated over 0.2 s, with square ends and a 2 pixel rim.
It was replaced by windows with rounded ends, a cap and instant switching. Project Zomboid does this with a mask texture
chosen by cut flags and a stencil shader; isopixel uses a distance formula instead.

Inferred: a formula needs no mask assets per corner case, works for any window width, and can be repeated exactly on the
CPU for audits.

### Light baked, sun not

Lamp light depends on walls and needs a flood fill, so it is computed when a chunk changes. The sun is one push constant.
An early version allocated 280 bytes per frame by enumerating lights through an interface; exposing the `List` fixed it.

## 6. Invariants, limits and known debts

- A cache instance is single-threaded: it owns scratch buffers, and `LightField` does too.
- A wall cut applies to one level at a time.
- A disabled level cut takes the path of the overload without one, so both give the same instances.
- A wall or block edit in a neighbour chunk can change how far a lamp reaches into this chunk, but the light stamp only
  tracks lamp changes, and the join stamp only the west and north chunks. Inferred from the code: stale lamp light is
  possible after such an edit until something else rebuilds the mesh.
- `Chunk.HighestLevel` never drops after removals, so culling stays conservative.
- Sky openness looks at tiles only, so a wall does not count as a roof.
- The CPU cap test uses the art's slab depth; the shader uses the view's `WallThickness`.
- The doc comment of `WallCut` says heights are percent of a storey; the code treats them as art pixels, with 100 as
  "uncut".
- The comment on the door bit describes a door as "neither solid nor a post"; the mesher uses the `door` tag.

### Bugs found and their causes

| Symptom | Cause | Fix |
| --- | --- | --- |
| Person in a room corner half hidden by the next room's front wall | a 96 pixel wall covers cells up to three diagonals away (11696 views checked, 6660 failed) | cut walls three diagonals back |
| Stubs next to the player became see-through | cut sprites counted as occluders of the hole | a cut sprite is never an occluder |
| Upper storey fade changed colours | the fade overwrote tint RGB | keep RGB, set alpha |
| Notch left in a front corner | added post not cut | `JointCut` |

### Measurements

M1 Pro, macOS 26.6.2, MoltenVK 1.4.2, Release, 3200x1800.

| When and run | Sprites | Scene build avg / p99 ms | Allocations |
| --- | --- | --- | --- |
| 2026-12-10, still, zoom 2 | 6145 | 0.056 / 0.389 | 0 B |
| still, zoom 1 | 15361 | 0.120 / 0.476 | 0 B |
| flying, zoom 1 | 13313 | 0.171 / 4.201 | 2.8 MB on 18 chunk-load frames |
| 500 edits per frame, zoom 1 | 15361 | 0.206 / 3.057 | 0 B |

Mesh memory was 821 KiB for 15 chunks at zoom 1. Pooling chunks and meshes (24 of each) later brought flight
allocations from 6280360 B in 41 frames to 56 B in one frame and a town walk from 164880 B to 0. On 2026-12-17 a town
walk spent 0.033 ms in collect and 0.126 ms in scene build, and a flight 0.100 and 0.174 ms.

## 7. Tests and verification

| Test file in `tests/Isopixel.Tests/Render/` | Checks |
| --- | --- |
| `ChunkMeshCacheTests.cs` | one instance per tile, reuse, edit rebuilds only its chunk, drop counting, culling, `Retain` |
| `WallJoinTests.cs` | inner and outer corners, post cut rule, borders between chunks, no join cases |
| `WallCutShapeTests.cs` | stub, window ends, quarter circle, cap band, opening outline, packing, CPU read equals shader rule |
| `ShaderConstantsTests.cs` | shared constants |

The cut producer and the occlusion audits are tested with the building interiors and character visibility modules.

## 8. Code map

| File | What is in it |
| --- | --- |
| `src/Isopixel.Render/ChunkMeshCache.cs` | cache, rebuild, joins, collect, patching |
| `src/Isopixel.Render/ILevelCut.cs, IWallCut.cs` | contracts and empty defaults |
| `src/Isopixel.Render/SpriteInstance.cs` | cut packing and CPU mirror |
| `src/Isopixel.Render/Shaders/sprite.frag, sprite.glsl` | cut shape on the GPU |
| `src/Isopixel.World/WallCut.cs, TileDef.cs, LightField.cs` | cut state, tile data, lamp flood |
| `src/Isopixel.Modules.BuildingInteriors/Cutaway.cs` | window producer |
| `src/Isopixel.Modules.BuildingInteriors.Render/CutawayWalls.cs, ViewCutLevels.cs` | adapters to the contracts |
| `eng/gen-test-sprites.py` | wall art, `WALL_THICK` (must match `CUT_BASE_OFFSET`) |

Related articles: [render overview](README.md), [sprites and shaders](sprites-and-shaders.md), [world](../world.md),
[building interiors](../../modules/building-interiors.md),
[character visibility](../../modules/character-visibility/README.md), [items](../../modules/items.md).
