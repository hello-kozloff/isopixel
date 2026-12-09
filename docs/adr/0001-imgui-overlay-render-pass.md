# 0001: ImGui overlay in a classic render pass on top of dynamic rendering

Status: accepted (M0)

## Context

The world renderer uses Vulkan 1.3 dynamic rendering. Brutal.ImGui.Backends `VulkanBackend` requires a
`VkRenderPass` in its `CreateInfo`; its dynamic rendering path is not ported
(BRUTAL 53e63be, `Brutal.ImGui.Backends/RendererBackends/VulkanBackend.cs`).

## Decision

Scene passes use dynamic rendering. The last pass is a one-subpass `VkRenderPass` with `LoadOp.Load`,
initial layout `ColorAttachmentOptimal` and final layout `PresentSrcKHR`, with one framebuffer per swapchain image.
An external subpass dependency orders it after the scene writes.

## Consequences

- One extra render pass object and a framebuffer per swapchain image, rebuilt with the swapchain.
- The swapchain format must not change across rebuilds (checked; the overlay pass would need recreating).
- Verified on MoltenVK 1.4.2 with validation on: 0 errors, 0 warnings, including a resize.
