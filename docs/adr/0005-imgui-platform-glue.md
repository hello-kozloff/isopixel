# 0005: Own ImGui platform NewFrame

Status: accepted (M1)

## Context

M0 found `GlfwBackend.NewFrame` in Brutal.ImGui.Backends costs about 1.1 ms per frame on macOS with p99 of 4 to
10 ms (monitor refresh, window attribute queries and MousePassthrough every frame). Measured again in M1 with 100k
sprites on screen: 1.06 ms avg (stock) against 0.003 ms (ours); CPU work per frame dropped by about 0.9 ms and the
IMMEDIATE-present frame period from 5.5 to 4.5 ms.

## Decision

`ImGuiPlatform` keeps constructing Brutal's `GlfwBackend` (its input, clipboard and key-mapping callbacks stay
registered) and replaces only `NewFrame`: display size, framebuffer scale, delta time, and the OS cursor, set only
when ImGui's requested cursor changes. `--stock-imgui-platform` switches back to the stock call for comparison.

## Consequences

- Not done: monitor refresh (only multi-viewport needs it), `io.WantSetMousePos`, MousePassthrough, gamepads.
- Follows BRUTAL 53e63be `PlatformBackends/GlfwBackend.cs`; revisit if BRUTAL fixes NewFrame upstream.
