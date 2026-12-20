# Isopixel knowledge base

How every part of the engine works and why it was built that way. Isopixel is an isometric game **engine** on BRUTAL;
the town in the sample exists to prove engine features.

## Reading order

1. [Vision](overview/vision.md): what the engine is for.
2. [Architecture](overview/architecture.md): assemblies, module graph, contracts, the frame.
3. [Principles](overview/principles.md): the rules every subsystem follows.
4. The article of the part you are about to change.

## Contents

### Overview

| Article | What it covers |
| --- | --- |
| [Vision](overview/vision.md) | Purpose, target genres, capability table |
| [Architecture](overview/architecture.md) | Project kinds, assemblies, module graph, contracts, frame and tick |
| [Principles](overview/principles.md) | Determinism, zero allocations, data, tests, and what enforces them |
| [Glossary](overview/glossary.md) | Terms |
| [Roadmap](roadmap.md) | Done, open items, next milestones |

### Engine

| Article | Assembly |
| --- | --- |
| [Core](engine/core.md) | `Isopixel.Core` |
| [World](engine/world.md) | `Isopixel.World` |
| [Simulation](engine/sim.md) | `Isopixel.Sim` |
| [Persistence](engine/persistence.md) | `Isopixel.Persistence` |
| [Render: overview](engine/render/README.md) | `Isopixel.Render` |
| [Render: frame and Vulkan](engine/render/frame-and-vulkan.md) | |
| [Render: sprites and shaders](engine/render/sprites-and-shaders.md) | |
| [Render: chunk meshing and wall cut](engine/render/chunk-meshing-and-wall-cut.md) | |
| [Render: models](engine/render/models.md) | |
| [Runtime: host and frame loop](engine/runtime/README.md) | `Isopixel.Runtime` |
| [Runtime: content](engine/runtime/content.md) | |
| [Runtime: input](engine/runtime/input.md) | |
| [Runtime: editor and menu](engine/runtime/editor-and-menu.md) | |
| [Runtime: probe](engine/runtime/probe.md) | |

### Modules

| Article | Assemblies |
| --- | --- |
| [Character camera](modules/character-camera.md) | `Isopixel.Modules.CharacterCamera` |
| [Fog of war](modules/fog-of-war.md) | `Isopixel.Modules.FogOfWar`, `.Render` |
| [Building interiors](modules/building-interiors.md) | `Isopixel.Modules.BuildingInteriors`, `.Render` |
| [Character visibility](modules/character-visibility/README.md) | `Isopixel.Modules.CharacterVisibility`, `.Render` |
| [Items](modules/items.md) | `Isopixel.Modules.Items`, `.Render` |
| [Project Zomboid references](modules/character-visibility/pz-references.md) | research behind the visibility modules |

### Sample and tooling

| Article | What it covers |
| --- | --- |
| [Sample.Character](samples/sample-character.md) | `Sample.Character`, `Sample.Character.Sim` |
| [Build, test and gates](tooling/build-test-gates.md) | Build, scripts, tests, regression baseline |
| [Probe client](tooling/probe-client.md) | `tools/Isopixel.Probe`, CLI and MCP server |

### Decisions

| ADR | Decision |
| --- | --- |
| [0001](adr/0001-imgui-overlay-render-pass.md) | ImGui overlay in a classic render pass |
| [0002](adr/0002-raw-acquire-present.md) | Raw acquire and present |
| [0003](adr/0003-color-pipeline.md) | Color pipeline |
| [0004](adr/0004-sprite-batching-and-shaders.md) | Sprite batching and shaders |
| [0005](adr/0005-imgui-platform-glue.md) | Own ImGui platform glue |
| [0006](adr/0006-engine-not-game.md) | Isopixel is an engine |
| [0007](adr/0007-brutal-distribution-and-selective-forks.md) | BRUTAL from NuGet, selective forks |
| [0008](adr/0008-engine-modules-samples-layout.md) | Engine, modules and samples as assemblies |
| [0009](adr/0009-app-host-and-splash.md) | App host and splash |
| [0010](adr/0010-content-definitions.md) | Content definitions |
| [0011](adr/0011-input-actions.md) | Input actions |
| [0012](adr/0012-engine-probe.md) | Engine probe |

## Keeping it true

- A change that alters how a module works updates its article in the same commit.
- A decision with a rejected alternative gets an ADR; the article links it and explains the consequence.
- Milestone plans and reports are temporary. When a milestone closes, move what lasts into the articles and the
  [roadmap](roadmap.md), then delete them.
- No long dashes anywhere (the build rejects them).

### Article template

1. **What it is**
2. **Why it exists**
3. **Abstractions**
4. **How it works**
5. **Why this approach**
6. **Invariants, limits and known debts**
7. **Tests and verification**
8. **Code map**

Describe the code as it is. Mark reasoning that no source states with `Inferred:`. Give measurements their date and
conditions. Name files and types, never line numbers.
