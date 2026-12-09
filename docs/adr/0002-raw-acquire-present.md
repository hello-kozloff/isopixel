# 0002: Raw acquire and present calls

Status: accepted (M0)

## Context

The generated BRUTAL wrappers for `vkAcquireNextImageKHR` and `vkQueuePresentKHR` throw `VkResultError` on
`VK_ERROR_OUT_OF_DATE_KHR` (`Brutal.Vulkan/Generated/Extensions/VkDeviceExtensions.gen.cs`). Out of date is a normal
event on resize, and exceptions allocate.

## Decision

`FrameRenderer` calls the function table directly (`device.PInvoke.vkAcquireNextImageKHR`,
`queue.PInvoke.vkQueuePresentKHR`) and handles `SuboptimalKHR` and `ErrorOutOfDateKHR` as rebuild signals.
Other failures still throw.

## Consequences

Present bypasses `Queue`'s internal submit lock. All submission happens on the render thread, so this is safe today;
revisit if another thread ever submits to the same queue.
