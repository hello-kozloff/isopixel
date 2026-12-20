# Glossary

Terms used across the knowledge base, with the article that explains each.

| Term | Meaning | Article |
| --- | --- | --- |
| Engine, module, sample | The three kinds of projects. Genre rules never sit in the engine. | [architecture](architecture.md) |
| Headless | Code with no Vulkan, GLFW or ImGui, testable without a window. | [principles](principles.md) |
| Cell | One square of the world grid on one level. | [world](../engine/world.md) |
| Level | A storey of the multi-level world. | [world](../engine/world.md) |
| Chunk | A block of 32x32x8 cells: the unit of streaming, meshing and saving. | [world](../engine/world.md) |
| Edge wall | A wall that sits on the edge between two cells, not in a cell. | [world](../engine/world.md) |
| Tile, tile tag | A tile definition from data; tags are interned names tested as a bit mask. | [world](../engine/world.md) |
| 2:1 projection | Isometric projection where a ground cell is twice as wide as it is tall on screen. | [core](../engine/core.md) |
| Pixel anchoring | Snapping the camera origin to whole device pixels so sprites do not shimmer. | [core](../engine/core.md) |
| Sprite instance | One fixed-size record per quad; the whole scene of sprites is one instanced draw. | [sprites and shaders](../engine/render/sprites-and-shaders.md) |
| Reverse-Z | Depth buffer where near is 1 and far is 0. | [frame and Vulkan](../engine/render/frame-and-vulkan.md) |
| Fixed tick | The 60 Hz simulation step, independent of the frame rate. | [sim](../engine/sim.md) |
| Entity column | A struct-of-arrays slot per entity, registered by a module or game. | [sim](../engine/sim.md) |
| Behaviour | Code bound by name to an entity definition, called inside the tick. | [sim](../engine/sim.md) |
| Cutaway | Lowering the walls that hide a room or a followed character. | [building interiors](../modules/building-interiors.md) |
| Wall cut shape | The rounded screen-space window through which cut walls are removed. | [wall cut](../engine/render/chunk-meshing-and-wall-cut.md) |
| View cut | Hiding the upper levels of buildings that cover the view. | [building interiors](../modules/building-interiors.md) |
| See-through hole | A circle opened in sprites that stand in front of the character. | [sprites and shaders](../engine/render/sprites-and-shaders.md) |
| Sight mask | A small texture that darkens what the viewer cannot see. | [fog of war](../modules/fog-of-war.md) |
| Seen memory | Cells the viewer has seen before. | [fog of war](../modules/fog-of-war.md) |
| Occlusion audit | A CPU check of how much of the character stays visible in a frame. | [character visibility](../modules/character-visibility/README.md) |
| Smoke run | A fixed number of frames with a printed timing and allocation report. | [gates](../tooling/build-test-gates.md) |
| Baseline | Recorded outputs that a later build must reproduce. | [gates](../tooling/build-test-gates.md) |
| Probe | A loopback debug port that reads and drives a running game. | [probe](../engine/runtime/probe.md) |
| Builder | The sample's god mode that edits maps by hand. | [sample](../samples/sample-character.md) |
| PZ | Project Zomboid, the reference for the cutaway and visibility genre conventions. | [references](../modules/character-visibility/pz-references.md) |
