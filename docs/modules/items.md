# Items module (Isopixel.Modules.Items)

Item definitions, loose stacks on the ground, slot inventories and the pick up and drop rules, plus a small render half
that draws the stacks as sprites. An optional module: the engine knows nothing about items.

## What it is

Two assemblies sharing the namespace `Isopixel.Modules.Items`:

- `src/Isopixel.Modules.Items/`: headless and deterministic (references `Core` and `Sim`). Item table, store columns,
  inventory, pick up and drop.
- `src/Isopixel.Modules.Items.Render/`: `ItemSpriteBuilder` (references `Core`, `Sim`, `Render` and the headless half).

A loose stack is an ordinary entity of an immobile definition with no body (`item_stack` in the sample), carrying two
extra columns. An inventory is a separate object, not an entity.

## Why it exists

Picking things up, carrying and dropping them is shared by several genres but not all (see the genre table in
[vision](../overview/vision.md)). As a module a game opts in; a game without items links nothing. Before E0 and E1 the
rules lived inside `EntitySimulation` and the item columns inside `EntityStore`, so every game paid for them. It is also a
reference example of extending the engine through its public API only: registered columns, an immobile definition and a
sprite builder.

## Abstractions

| Type | Assembly | Responsibility |
| --- | --- | --- |
| `ItemDef` (id, name, sprite, `StackMax`) | Items | one item kind |
| `ItemRegistry` | Items | the item table parsed from JSON; id 0 is `NONE` |
| `ItemColumns` | Items | registers `items.item` and `items.amount`; knows the stack definition; `CreateItem`, `IsStack` |
| `Inventory` | Items | fixed number of slots; `Add`, `Remove`, `CountOf` |
| `ItemActions` | Items | `PickUp` and `Drop` between the world and an inventory |
| `ItemSpriteBuilder` | Items.Render | one sprite instance per visible stack |

### Content

`assets/defs/items.json`: `{ "schema": 1, "items": [ { "id"?, "name", "sprite"?, "stack"? } ] }`. Ids follow the tile rules
(stable, 1..65534, gaps allowed, a missing id is the previous plus one). `sprite` defaults to the name, `stack` to 1 with a
range of 1..999. Unknown properties and duplicates are `ContentException`s. The sample ships apple (8), plank (20),
can (4) and key (1).

## How it works

### Stacks in the world

`ItemColumns.Register(store, stackDefId)` must run before the first entity, like any column registration.
`CreateItem(item, amount, x, y, level)` creates an entity of the stack definition and fills the two columns. Because the
definition is immobile, the tick copies its previous position and does nothing else: no movement, no animation, no
behaviour, no collision. A stack can therefore lie anywhere.

### Inventory

Two arrays, item id and amount per slot. `Add` first tops up slots that already hold the same kind, then fills empty
slots, each capped at `StackMax`, and returns how many did **not** fit. `Remove(slot, amount)` takes at most what is there
and empties the slot at zero. Nothing allocates after construction. It is not thread safe.

### Pick up and drop

`PickUp(sim, columns, actor, inventory, radius, out taken)`:

1. scan the store for stacks on the actor's level and keep the nearest one within `radius` (inclusive; on an exact tie the
   higher slot wins);
2. add it to the inventory;
3. destroy the stack if everything fitted, otherwise leave the remainder on the ground;
4. return the item kind, or `NONE` if nothing was in reach or nothing fitted.

Only the nearest stack is tried: if it does not fit, a farther one that would is not taken.

`Drop(sim, columns, actor, inventory, slot, amount)` removes from the slot and creates a new stack at the actor's position
and level. It returns the number dropped. Stacks are not merged.

### Drawing

`ItemSpriteBuilder` takes the atlas region per item id. For each live stack it applies the same level cut, per-slot
opacity and viewport rules as the engine's entity builders, anchors the sprite bottom-centre on the stack position, sorts
it with `IsoProjection.DepthKey` of its tile at layer 6 (under a person at layer 8, above the floor and walls of that tile)
and applies entity lighting. It reports how many stacks were visible even if the output span was too small. The engine's
own builders skip stacks because their definition has `body: none`.

Visibility needs no item code: stacks are entities, so the character visibility fade (0.3 s by default) covers them,
including line of sight by column for levels below the viewer (see
[character visibility](character-visibility/README.md)).

### In the sample

- `CharacterGame` loads the table, registers the columns after the wanderer's, builds a 12-slot inventory and the sprite
  builder.
- `ItemScatter.Around` seeds the world: for each cell within 30 tiles of the start, a 3 percent hashed chance. It tries
  level 0, then level 1 if level 0 cannot be stood on, and places 1 to 3 of a random kind (never above the stack limit).
  It is a pure function of seed, item table and tiles.
- `InventoryControls`: G picks up within 1.25 tiles, H drops the whole selected slot, comma and period move the
  selection; an ImGui window lists the slots. The keys are input actions (`grab`, `drop`, `slot`), not read in automation
  runs.

```mermaid
flowchart LR
    G[grab action] --> P[ItemActions.PickUp]
    H[drop action] --> D[ItemActions.Drop]
    P --> S[EntityStore and item columns]
    P --> I[Inventory]
    I --> D
    D --> S
    S --> B[ItemSpriteBuilder]
```

## Why this approach

**Loose items as entities.** M6 posed the choice: entities in the store, or a separate per-cell container list. Entities
won: they reuse ids, pooling, level handling, visibility fades, lighting and tools. The cost: every item scan is a linear
pass over all entities, and each stack occupies a store slot.

**Columns owned by the module.** E1 moved `Item` and `Amount` out of `EntityStore` into registered columns, keeping the same
memory layout while removing item knowledge from the engine. Per-module stores keyed by id were rejected (hash lookups in
hot loops, two sources of truth for liveness).

**Static `ItemActions` on the public store.** E0 moved `PickUp` and `Drop` out of the simulation unchanged; they use only
the public `EntityStore`. Inferred: stateless functions leave it to the game who may pick up and when.

**Inventory as a plain object.** Inferred: few entities carry things, so a column would cost all slots. The cost:
inventories are invisible to the store, to the probe's entity columns and to a future entity save; the game owns them.

**Split headless and render.** The module rule of [ADR 0008](../adr/0008-engine-modules-samples-layout.md): rules compile
with the determinism bans and test without a GPU; drawing sits apart. Both halves share one namespace, so a game adds one
`using`. `ItemSpriteBuilder` reads `ItemColumns`, so the render half references the headless one.

## Invariants, limits and known debts

- Register `ItemColumns` once, before the first entity; a second registration throws.
- A live stack should have a defined item id and an amount of at least 1. `CreateItem` does not validate this.
- A stack spawned without an item (for example with the probe's `entity.spawn` of `item_stack`) has id 0, and picking it
  up throws from the registry lookup.
- `Inventory.Add` throws for an undefined id. Negative amounts are not rejected by `Add` or `Remove`.
- Pick up and drop are called from the sample's render phase (`BuildScene`), not inside `Tick`, so they are not part of the
  tick sequence. A recorded command stream (E4) would have to move them into the simulation.
- The sprite builder ignores `Lift`: a stack dropped on stairs is drawn at the level's floor. Item sprites are also not
  snapped to device pixels the way entities are.
- No merging of stacks on the ground, no stack count drawn in the world, one atlas sprite per item, no item models.
- Items are scattered only once around the start, not per chunk while streaming. A per-chunk loot table waits for
  persistence, since items on the ground are entities and must be saved ([persistence](../engine/persistence.md)).
- The G and H keys had not been confirmed by hand in a live window (noted in M7, and interactive keys again in E1); the
  rules are covered by tests.

## Tests and verification

`tests/Sample.Character.Tests/Sim/ItemTests.cs`: registry ids and rejections; every shipped item sprite exists; stacking
and overflow; stacks never move or animate; nearest stack on the same level; partial pick up; drop and pick up again;
deterministic scatter on standable ground; one sprite per stack while the people builder skips them. (The same file also
checks that water blocks walking.)

Also: `tests/Isopixel.Tests/Sim/EntityDefTests.cs` (immobile entities keep their previous position),
`tests/Isopixel.Tests/Core/ContentSchemaTests.cs` (shipped content parses) and
`tests/Isopixel.Tests/ArchitectureTests.cs` (module references and the determinism flag).

In a running game, the probe commands `entities` (with `def=item_stack`) and `entity` show the stacks and their
`items.item` and `items.amount` columns ([probe](../engine/runtime/probe.md)).

## Code map

| File | Contents |
| --- | --- |
| `src/Isopixel.Modules.Items/ItemRegistry.cs` | `ItemDef`, `ItemRegistry` |
| `src/Isopixel.Modules.Items/ItemColumns.cs` | registered columns, `CreateItem` |
| `src/Isopixel.Modules.Items/Inventory.cs` | slots and stacking |
| `src/Isopixel.Modules.Items/ItemActions.cs` | pick up, drop |
| `src/Isopixel.Modules.Items.Render/ItemSpriteBuilder.cs` | sprites for stacks |
| `samples/Sample.Character/Sample.Character.Sim/ItemScatter.cs` | seeded placement |
| `samples/Sample.Character/Sample.Character/InventoryControls.cs` | actions and the inventory window |
| `samples/Sample.Character/assets/defs/items.json` | sample items |

Related articles: [simulation](../engine/sim.md), [persistence](../engine/persistence.md),
[sprites and shaders](../engine/render/sprites-and-shaders.md), [input](../engine/runtime/input.md),
[sample](../samples/sample-character.md), [ADR 0008](../adr/0008-engine-modules-samples-layout.md),
[ADR 0010](../adr/0010-content-definitions.md).
