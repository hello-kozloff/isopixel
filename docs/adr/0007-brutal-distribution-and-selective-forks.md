# 0007: BRUTAL from NuGet; fork single packages only when they need a patch

Status: accepted (2026-12-11)

## Context

Isopixel is meant as BRUTAL refined for isometric games. Two ways to build on it:

1. Fork the whole BRUTAL repository and build it from source.
2. Keep BRUTAL as a dependency and build the engine on top, patching single packages when needed.

Facts checked on 2026-12-11:

- github.com/ahwootech/BRUTAL has about 50 package folders and no project files: upstream builds and ships them as NuGet
  packages (`Ahwoo.BRUTAL.*`), with native libraries in `*.Native` packages. A full fork first needs a build for all of
  them, natives included, before any engine work.
- BRUTAL's CONTRIBUTING.md defines its scope: "BRUTAL is a framework, not a game engine. [...] Think of the relationship
  between the Linux kernel and a distribution like Ubuntu. BRUTAL is the foundation, and developers build their own systems
  on top of it." Pull requests that add engine-style features (scene graphs, editors, high-level renderers, gameplay
  systems) are declined upstream.
- The BRUTAL License v1.0 allows using, copying, modifying, merging, publishing, distributing, sublicensing and selling
  the software. The conditions are:
  - 1.0: keep the copyright and permission notice;
  - 2.1: every Product (a game or application built with it) shows the copyright in its credits;
  - 2.2: the unaltered BRUTAL logo is shown before gameplay, unless Ahwoo waives it in writing;
  - 2.3: NOTICE.txt ships alongside the Product;
  - 4.0: third-party components keep their own licences;
  - 5.0: contributions are licensed back to Ahwoo and all recipients;
  - 6.0: New Zealand law.

## Decision

- Isopixel is an engine distribution over BRUTAL. BRUTAL packages come from NuGet, versions pinned centrally in
  `Directory.Packages.props` and upgraded deliberately.
- When a BRUTAL package needs a change, fork only that package into `vendor/brutal/<Package>/` with an Isopixel project
  file, and reference it instead of the NuGet package. Each fork gets its own ADR naming the upstream commit it came from,
  the reason, the files changed and whether the change was offered upstream.
- Workarounds that do not need a fork stay in Isopixel code, as today: own ImGui platform `NewFrame`
  ([ADR 0005](0005-imgui-platform-glue.md)), raw acquire and present ([ADR 0002](0002-raw-acquire-present.md)).
- General fixes are offered upstream as issues or pull requests under its rules (issue first, sign-off, AI-assistance
  disclosed).
- Every game built with Isopixel inherits the BRUTAL licence obligations 2.1, 2.2 and 2.3. The engine ships what makes
  them easy: `NOTICE.txt` and licence files are copied into the build output, and a BRUTAL logo splash exists today in the
  sample.

## Consequences

- No up-front cost: engine work continues on the pinned packages.
- Known fork candidate: the ImGui Vulkan backend needs a `VkRenderPass` and has no dynamic rendering path
  ([ADR 0001](0001-imgui-overlay-render-pass.md)). It is worked around today; fork it only if the workaround starts to
  cost.
- Forked packages no longer receive upstream fixes automatically: every BRUTAL upgrade checks each fork against upstream.
