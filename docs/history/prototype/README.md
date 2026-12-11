# Prototype phase (M0 to M7.7)

From 2026-12-10 to 2026-12-11 the first engine subsystems were built against a single test scene, a small town with one
walking character. At the time the project was framed as a Project Zomboid-like survival game. That framing is obsolete
([ADR 0006](../../adr/0006-engine-not-game.md)): Isopixel is an engine and the town is a sample. The reports below are kept
as written (only a banner and moved paths were added). Their measurements, findings and decisions stay valid; wherever
they say "the game" or "the player", read "the sample" and "the followed character".

Branches were stacked: `m0/feasibility`, `m1/renderer`, `m2/chunked-world`, `m3/entities`, `m3.5/mesh-pass`,
`m4/buildings`, `m5/visibility`, `m6/lighting`, `m7/items-terrain`, `m7.5/visibility-camera`,
`m7.6/playable-camera-movement`, `m7.7/visibility-audit`.

| Milestone | Report | Engine subsystem it produced |
| --- | --- | --- |
| M0 feasibility | [M0](milestones/M0.md) | Vulkan through MoltenVK with BRUTAL, swapchain, ImGui overlay, validation clean |
| M1 renderer | [M1](milestones/M1.md) | Instanced sprite renderer (100k sprites at 120 FPS), texture-array atlas, own ImGui platform glue, logo splash |
| M2 chunked world | [M2](milestones/M2.md) | 32x32x8 chunks, JSON tile definitions, per-chunk mesh cache, streaming, live editing |
| M3 entities | [M3](milestones/M3.md) | Deterministic fixed tick, generational entity store, collision, animation, interpolation, follow camera |
| M3.5 mesh pass | [M3.5](milestones/M3.5.md) | Skinned glb meshes in the iso scene, 8-way facing |
| M4 buildings | [M4](milestones/M4.md) | Edge walls, doors, upper floors, stairs, level changes |
| M5 visibility | [M5](milestones/M5.md) | First room visibility and wall fading |
| M6 lighting | [M6](milestones/M6.md) | Sun curve, flood-filled point lights with wall occlusion, per-cell light in instances |
| M7 items, terrain | [M7](milestones/M7.md) | Stable content ids, items as entities, inventory, water and sand terrain |
| M7.5 visibility v2 | [M7.5](milestones/M7.5.md), [plan](plans/M7.5-visibility-camera.md) | Structure map, room cutaway, per-building levels, line of sight, view cone, seen memory, windows, spring camera |
| M7.6 camera, movement | [M7.6](milestones/M7.6.md) | 60 Hz sim, stairs and corner assist, frame pacer, pixel anchoring, pooled streaming, tour tool. Round 4 in the same report is M7.7 |
| M7.7 visibility audit | [plan](plans/M7.7-visibility-audit.md), report in M7.6 "Round 4" | `VisibilitySystem`, shared shader includes, `WallSlot`, room occlusion audit |

Reference research used by M7.5: [docs/research/pz-camera](../../research/pz-camera/README.md).
