# Frame and Vulkan: device, swapchain, passes and resources

How `Isopixel.Render` sets up Vulkan 1.3 through BRUTAL and produces one frame: context, swapchain, frames in flight,
depth, the scene and overlay passes, present, buffers, textures and the colour pipeline.

## 1. What it is

The lowest layer of the renderer. `VulkanContext` owns the instance, surface, device and the single graphics and present
queue. `Swapchain` owns the images. `FrameRenderer` runs the frame loop and records two passes: a scene pass with
dynamic rendering (sprites, then models) and an ImGui overlay pass. `GpuBuffer`, `DepthTarget`, `TextureArray` and
`UiTexture` are the resource wrappers.

## 2. Why it exists

Vulkan has no defaults. Something has to pick a device, size a swapchain, survive window resizes, keep the CPU from
overwriting data the GPU is still reading, and hand a finished image to the window system. Without one owner, every
consumer would repeat that, and the usual failures (deadlock on resize, shared depth images across frames, semaphores
reused while still pending) would return.

## 3. Abstractions

| Type | Responsibility | Producer and consumer |
| --- | --- | --- |
| `VulkanContext` | Instance, debug messenger, surface, device, queue, `GpuInfo`, validation counters | built by the host; used by every GPU resource |
| `Swapchain` | Images, views, format, extent, present mode, `CanCapture` | owned by `FrameRenderer` |
| `SurfaceSelection` | Pure policy: format, present mode, extent, image count, composite alpha | used by `Swapchain`; unit tested |
| `FrameRenderer` | `BeginFrame`, `EndFrame`, swapchain rebuild, capture, ImGui backend, `FrameTimings` | driven by the runtime host |
| `GpuBuffer` | Persistently mapped host-visible buffer | sprite, sight, model and capture buffers |
| `DepthTarget` | `D32SFloat` device-local image and view | one per frame slot |
| `TextureArray` | The sprite atlas as a 2D array image with a nearest sampler | filled by `SpriteAtlas` |
| `UiTexture` | A plain 2D texture for ImGui | tool windows (`TileIcons` in the runtime) |

All live in `Isopixel.Render`. `FrameRenderer.Sprites` is the sprite renderer, `FrameRenderer.Models` is an optional
`ModelRenderer` that the host assigns and disposes before the frame renderer.

## 4. How it works

### Device setup

`VulkanContext` asks for API 1.3 and collects instance extensions from BRUTAL's `VulkanHelpers` (which adds the
MoltenVK portability bits on macOS) and from GLFW. Validation is optional. The debug messenger counts errors and
warnings in static counters that the smoke run reads, and its callback swallows every exception because nothing may
unwind into the Vulkan loader. If the validation layer is installed but its library cannot load (the Homebrew manifest
names a bare dylib), instance creation is retried without it and a warning explains `DYLD_FALLBACK_LIBRARY_PATH`, which
`eng/run.sh` sets.

A physical device qualifies with API 1.3, the swapchain extension and one queue family that can both draw and present.
Discrete beats integrated. The device is created with the `DynamicRendering` and `Synchronization2` features and one
queue.

The setup follows the BRUTAL demo samples at commit 53e63be.

### Swapchain

The swapchain prefers three images, uses the previous swapchain as `OldSwapchain` and adds `TransferSrc` usage when the
surface offers it (needed for frame capture). `SurfaceSelection` prefers an 8-bit UNORM sRGB-nonlinear format
(`B8G8R8A8`, then `R8G8B8A8`), the requested present mode with FIFO as the guaranteed fallback, and opaque composite
alpha.

### Frames in flight

`FrameRenderer.FRAMES_IN_FLIGHT` is 2. The split of per-slot and per-image resources matters:

| Per frame slot | Per swapchain image |
| --- | --- |
| command pool and buffer, in-flight fence, image-available semaphore, depth target, mapped instance buffers | render-finished semaphore, overlay framebuffer |

The render-finished semaphore is per image because present waits on it until that image is shown again. The depth image
is per slot so two frames never write the same depth image without a barrier chain between them.

```mermaid
sequenceDiagram
  participant H as Host
  participant F as FrameRenderer
  participant G as GPU
  H->>F: BeginFrame(size)
  F->>F: wait slot fence, rebuild if needed
  F->>G: vkAcquireNextImageKHR
  F->>F: reset fence
  H->>F: write instances for FrameSlot
  H->>F: EndFrame(drawData, view)
  F->>G: submit (wait image-available, signal render-finished)
  F->>G: vkQueuePresentKHR
```

`BeginFrame` returns false when the framebuffer is empty (minimised) or the swapchain is out of date. In the second case
the fence has not been reset yet, so the next call does not wait forever on a fence nobody will signal. A suboptimal
result still draws the frame and rebuilds afterwards. A rebuild waits for the device to be idle, recreates the
swapchain, per-image resources and depth targets, and throws `NotSupportedException` if the format changed, because the
overlay render pass was built for the old one.

### What EndFrame records

1. A barrier moves this slot's depth image and the acquired colour image from `Undefined` to their attachment layouts.
2. Dynamic rendering begins: colour is cleared to `ClearColor` and stored, depth is cleared to 0 (reverse-Z) and
   discarded at the end.
3. `Sprites.Record`, then `Models?.Record`, into the same depth buffer.
4. If a scene-only capture was requested, the image is copied out here.
5. The ImGui overlay pass: a classic one-subpass `VkRenderPass` with `LoadOp.Load`, from `ColorAttachmentOptimal` to
   `PresentSrcKHR`, with an external dependency ordering it after the scene writes.
6. An overlay capture, if requested, copies the final image.

Submit waits for image-available at the colour attachment stage and signals the image's render-finished semaphore and
the slot's fence. Then present.

Acquire and present call the raw function table (`PInvoke`) because the generated wrappers throw on
`VK_ERROR_OUT_OF_DATE_KHR`, a normal resize event. The barriers use the Vulkan 1.0 style `PipelineBarrier` call, even
though the `Synchronization2` feature is enabled.

### Capture

`RequestCapture` copies the next frame without UI, `RequestOverlayCapture` copies what the window shows. The image is
copied into a host-visible buffer, the renderer waits for that frame's fence, swaps BGRA to RGBA, forces alpha to 255
and hands an `RgbaImage` to `TakeCapture`. A capture frame stalls and allocates, and the host leaves it out of its
allocation accounting.

### Buffers and textures

`GpuBuffer` is host-visible and host-coherent, mapped once for its whole life, with its own memory allocation. No
flush is needed. Instance data is written straight into the mapped span.

`TextureArray` is one `R8G8B8A8_SRGB` 2D array, one mip level, nearest filtering, clamp addressing. All pages are
cleared to transparent at creation so gutters and unused pages are well defined. `Upload` is blocking (staging buffer,
one-shot command buffer, fence) and meant for load time. The runtime defaults are 2048 pixel pages and 4 pages, about
64 MB. `SpriteAtlas` places images with `ShelfPacker` (1 pixel gutter, deterministic), so atlas placement follows the
order in which sprites are added: the host adds the BRUTAL splash logo first, then the manifest order.

`UiTexture` exists because ImGui's `sampler2D` cannot read a layer of the array image. `FrameRenderer.AddUiTexture`
registers it with the ImGui backend; `RemoveUiTexture` waits for the device before freeing the descriptor.

### Colour

Sprites are authored in sRGB and stored in an sRGB format, so sampling returns linear colour. Lighting and fades are
computed in linear space, and the fragment shader encodes back to sRGB itself because the swapchain is UNORM. The
clear colour is written as is, so it is a gamma-space value.

### ImGui

The overlay uses BRUTAL's `VulkanBackend` with a descriptor pool of 16, `MinImageCount` 2 and `ImageCount` of frames in
flight plus one (its vertex and index ring must cover the frames in flight). The platform side (input, frame start)
belongs to the runtime; see [runtime](../runtime/README.md) and
[ADR 0005](../../adr/0005-imgui-platform-glue.md).

## 5. Why this approach

### Dynamic rendering for the scene, a render pass only for ImGui

Dynamic rendering avoids render pass and framebuffer objects for the world. The exception exists because BRUTAL's ImGui
Vulkan backend requires a `VkRenderPass` and its dynamic rendering path is not ported. Cost: one extra object, one
framebuffer per swapchain image, and a swapchain format that must not change
([ADR 0001](../../adr/0001-imgui-overlay-render-pass.md)). Forking the backend is the known alternative and is deferred
until the workaround costs something.

### Raw acquire and present

The wrappers turn an expected resize into an exception, and exceptions allocate
([ADR 0002](../../adr/0002-raw-acquire-present.md)). Cost: present bypasses the submit lock inside BRUTAL's `Queue`.
This is safe only while the render thread is the single submitter.

### UNORM swapchain with encode in the shader

ImGui draws gamma-space colours and looks washed out on an sRGB swapchain
([ADR 0003](../../adr/0003-color-pipeline.md)). Rejected or untried: an sRGB swapchain with a UNORM view for ImGui
(MoltenVK support unverified); an offscreen linear target with tone mapping is the fallback if blending artefacts appear.
Cost: fixed-function blending would act on encoded values, which is why the renderer does not blend.

### Depth format and reverse-Z

`D32SFloat`: MoltenVK has no D24, and reverse-Z with a float buffer keeps precision for the large key range the
iso ordering needs ([sprites-and-shaders.md](sprites-and-shaders.md)).

### One allocation per buffer

Inferred: with only a handful of buffers, a sub-allocator would be unused complexity. The early milestone report noted
that BRUTAL's `BufferEx` and `ImageEx` helpers were not used and that allocation should be revisited when there are many
buffers.

### Host-visible buffers read by the GPU

On Apple silicon memory is unified, so a mapped storage buffer costs no copy. On discrete GPUs a device-local copy may
be faster; this is to be revisited with a Windows port
([ADR 0004](../../adr/0004-sprite-batching-and-shaders.md)).

## 6. Invariants, limits and known debts

- Only the render thread submits to the queue.
- `BeginFrame` must return true before `EndFrame` is called.
- The swapchain format must not change across rebuilds.
- `TextureArray.Upload` stalls; do not call it during play.
- On the development Mac, MoltenVK offered no D24 depth, no `geometryShader` and no `wideLines`, and reported
  `maxImageArrayLayers` of 2048. Nothing in the renderer relies on the missing features.
- Capture stalls the frame and needs `TransferSrc` support.
- `ModelRenderer` must be disposed by the host before the `FrameRenderer`.
- Comments in `SurfaceSelection` and `FrameRenderer` still speak of early milestones ("clear only in M0", colour
  pipeline "decided in M1"); the code above is what runs.
- Missed vsyncs (frame period p99 of 13 to 17 ms at roughly 0.5 ms of CPU work) appeared on the development Mac and did
  not change with asynchronous submits or mailbox present; they were attributed to causes outside the application.

### MoltenVK pacing

By default MoltenVK submits synchronously, so the vsync wait shows up inside `vkQueueSubmit`. With
`MVK_CONFIG_SYNCHRONOUS_QUEUE_SUBMITS=0` (set through `VK_EXT_layer_settings`, because a managed environment change does
not reach native `getenv`) submit dropped to 0.014 ms and the wait moved to the fence (6.2 ms). Keep this in mind when
reading `FrameTimings`: a large submit time is not CPU work.

### Measurements

All on a MacBook Pro M1 Pro (16-core GPU), macOS 26.6.2, 120 Hz display at 2x, MoltenVK 1.4.2.

| Date and scenario | Frame period avg / p99 ms | Notes |
| --- | --- | --- |
| 2026-12-10, clear-only, 3200x1800 swapchain, FIFO, validation off | 8.33 / 12.25 | CPU 1.47 / 4.72 ms, submit 5.42 ms, 0 bytes allocated over 970 frames |
| same, validation on, with a resize | 8.33 / 14.35 | CPU 1.71 / 5.89 ms, 304 bytes in one frame |
| same, IMMEDIATE | 4.4 to 5.1 | about 220 FPS, CPU 1.5 to 2.7 ms |
| 2026-12-17, smoke, 2560x1440, FIFO, validation on, .NET 10.0.405 | 8.32 / 12.92 | CPU 0.94 / 2.42 ms; record 0.50, submit 6.59, fence 0.11, present 0.20 |

The same first runs showed JIT tier-up allocations (about 14 KB over 60 frames with IMMEDIATE), which is why the host's
allocation accounting starts after a time-based warm-up, not a frame count.

## 7. Tests and verification

- `tests/Isopixel.Tests/Render/SurfaceSelectionTests.cs` covers format, present mode, extent, image count and composite
  alpha choices without a GPU.
- `tests/Isopixel.Tests/Core/ShelfPackerTests.cs` covers atlas placement.
- The smoke run exercises the whole frame with validation layers and reports validation counts, swapchain rebuilds and
  frame timings. See [build and test gates](../../tooling/build-test-gates.md).

No unit test creates a Vulkan device.

## 8. Code map

| File | What is in it |
| --- | --- |
| `src/Isopixel.Render/VulkanContext.cs` | instance, validation, device and queue selection |
| `src/Isopixel.Render/GpuInfo.cs` | device and driver description |
| `src/Isopixel.Render/Swapchain.cs` | swapchain and views |
| `src/Isopixel.Render/SurfaceSelection.cs` | pure swapchain policy |
| `src/Isopixel.Render/FrameRenderer.cs` | frame loop, passes, capture, ImGui backend |
| `src/Isopixel.Render/FrameTimings.cs` | per-frame stage times |
| `src/Isopixel.Render/GpuBuffer.cs` | mapped buffer |
| `src/Isopixel.Render/DepthTarget.cs` | depth image |
| `src/Isopixel.Render/TextureArray.cs`, `SpriteAtlas.cs`, `UiTexture.cs` | textures |
| `src/Isopixel.Core/Atlas/ShelfPacker.cs` | page packing |

Related articles: [render overview](README.md), [sprites and shaders](sprites-and-shaders.md),
[models](models.md), [core](../core.md), [runtime](../runtime/README.md).
