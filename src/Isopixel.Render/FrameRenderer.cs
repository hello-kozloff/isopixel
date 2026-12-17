using System.Diagnostics;
using Brutal.ImGuiApi;
using Brutal.ImGuiApi.Backends;
using Brutal.Numerics;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Abstractions;
using Isopixel.Core.Imaging;

namespace Isopixel.Render;

/// <summary>
/// Frame loop: frames in flight, swapchain acquire/present with resize handling, a dynamic-rendering
/// scene pass (clear only in M0) and an ImGui overlay pass.
/// <para>
/// The overlay uses a classic VkRenderPass because Brutal.ImGui.Backends VulkanBackend requires one
/// (RendererBackends/VulkanBackend.cs: CreateInfo.RenderPass; its dynamic rendering path is not ported).
/// The scene is drawn with dynamic rendering, then the overlay pass loads the result and transitions to present.
/// </para>
/// <para>
/// Acquire and present call the raw function table: the generated wrappers throw VkResultError on
/// VK_ERROR_OUT_OF_DATE_KHR (Generated/Extensions/VkDeviceExtensions.gen.cs), which is a normal resize event here.
/// </para>
/// </summary>
public sealed unsafe class FrameRenderer : IDisposable
{
    public const int FRAMES_IN_FLIGHT = 2;

    private const int IMGUI_DESCRIPTOR_POOL_SIZE = 16;

    private readonly VulkanContext _context;
    private readonly VkFormat _overlayFormat;
    private readonly VkRenderPass _overlayPass;
    private readonly VulkanBackend _imgui;

    private readonly VkCommandPool[] _commandPools = new VkCommandPool[FRAMES_IN_FLIGHT];
    private readonly CommandBuffer[] _commandBuffers = new CommandBuffer[FRAMES_IN_FLIGHT];
    private readonly VkFence[] _inFlight = new VkFence[FRAMES_IN_FLIGHT];
    private readonly VkSemaphore[] _imageAvailable = new VkSemaphore[FRAMES_IN_FLIGHT];

    // Per swapchain image: present waits on the semaphore of the image it shows.
    private VkSemaphore[] _renderFinished = [];
    private VkFramebuffer[] _framebuffers = [];

    // One per frame in flight: consecutive frames must not share a depth image without a barrier chain.
    private readonly DepthTarget[] _depthTargets = new DepthTarget[FRAMES_IN_FLIGHT];

    private Swapchain _swapchain;
    private int2 _swapchainSourceSize;
    private VkPresentModeKHR _requestedPresentMode;
    private bool _needsRecreate;
    private int _frame;
    private int _imageIndex;
    private double _fenceWaitMs;
    private double _acquireMs;
    private bool _disposed;
    private bool _captureRequested;
    private bool _captureOverlay;
    private GpuBuffer? _captureBuffer;
    private RgbaImage? _capture;

    public FrameRenderer(VulkanContext context, TextureArray atlas, int2 framebufferSize, VkPresentModeKHR presentMode, int spriteCapacity)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(atlas);
        _context = context;
        _requestedPresentMode = presentMode;

        _swapchain = new Swapchain(context, framebufferSize, presentMode, VkSwapchainKHR.NullHandle);
        _swapchainSourceSize = framebufferSize;
        _overlayFormat = _swapchain.Format;
        _overlayPass = CreateOverlayPass(context.Device, _overlayFormat);
        CreatePerImageResources();
        CreateDepthTargets();
        Sprites = new SpriteRenderer(context, atlas, _swapchain.Format, FRAMES_IN_FLIGHT, spriteCapacity);

        var device = context.Device;
        for (var i = 0; i < FRAMES_IN_FLIGHT; i++)
        {
            _commandPools[i] = device.CreateCommandPool(
                new VkCommandPoolCreateInfo
                {
                    QueueFamilyIndex = context.QueueFamily,
                    Flags = VkCommandPoolCreateFlags.ResetCommandBufferBit,
                },
                null
            );
            _commandBuffers[i] = device.AllocateCommandBuffer(
                new VkCommandBufferAllocateInfo { CommandPool = _commandPools[i], Level = VkCommandBufferLevel.Primary }
            );
            _inFlight[i] = device.CreateFence(VkFenceCreateFlags.SignaledBit, null);
            _imageAvailable[i] = device.CreateSemaphore(new VkSemaphoreCreateInfo(), null);
        }

        // Needs a live ImGui context (created by the host before the renderer).
        _imgui = new VulkanBackend(
            new VulkanBackend.CreateInfo
            {
                Device = device,
                GraphicsQueue = context.Queue,
                RenderPass = _overlayPass,
                SubPass = 0,
                MinImageCount = 2,
                // Size of ImGui's vertex/index buffer ring: must cover the frames in flight.
                ImageCount = FRAMES_IN_FLIGHT + 1,
                SampleCount = VkSampleCountFlags._1Bit,
                DescriptorPoolSize = IMGUI_DESCRIPTOR_POOL_SIZE,
            }
        );
    }

    public float4 ClearColor { get; set; } = new(0.055f, 0.06f, 0.07f, 1f);

    public Swapchain Swapchain => _swapchain;

    public SpriteRenderer Sprites { get; }

    /// <summary>Makes a UI texture drawable by ImGui (<c>ImGui.Image</c>, <c>ImDrawList.AddImage</c>). Free it with <see cref="RemoveUiTexture"/> before disposing the texture.</summary>
    public ImTextureRef AddUiTexture(UiTexture texture)
    {
        ArgumentNullException.ThrowIfNull(texture);
        return _imgui.AddTexture(texture.Sampler, texture.View, VkImageLayout.ShaderReadOnlyOptimal);
    }

    /// <summary>Waits for the GPU (frames in flight may still sample the texture), then frees its ImGui descriptor.</summary>
    public void RemoveUiTexture(ImTextureRef texture)
    {
        _context.Device.WaitIdle();
        _imgui.RemoveTexture(texture);
    }

    /// <summary>Optional skinned-mesh pass drawn after the sprites into the same depth buffer. Set by the host; the host disposes it before this renderer.</summary>
    public ModelRenderer? Models { get; set; }

    /// <summary>Frame-in-flight slot of the frame being built: index for per-frame CPU-written resources.</summary>
    public int FrameSlot => _frame;

    public ReadOnlySpan<VkPresentModeKHR> SupportedPresentModes => _swapchain.SupportedPresentModes;

    public VkPresentModeKHR RequestedPresentMode => _requestedPresentMode;

    public int SwapchainRebuildCount { get; private set; }

    public FrameTimings LastTimings { get; private set; }

    /// <summary>
    /// Asks for a copy of the next frame's scene (sprites and models, without the ImGui overlay). The copy is taken in
    /// <see cref="EndFrame"/>, which then waits for the GPU, so a capture frame is slow; read it with <see cref="TakeCapture"/>.
    /// </summary>
    public void RequestCapture() => _captureRequested = true;

    /// <summary>A capture is requested for the next <see cref="EndFrame"/> (that frame copies and allocates).</summary>
    public bool CaptureRequested => _captureRequested;

    /// <summary>Like <see cref="RequestCapture"/>, but copies the frame after the ImGui overlay pass: what the window shows.</summary>
    public void RequestOverlayCapture()
    {
        _captureRequested = true;
        _captureOverlay = true;
    }

    /// <summary>The captured frame as RGBA (row 0 at the top) once a requested capture has finished, else null. Clears it.</summary>
    public RgbaImage? TakeCapture()
    {
        var image = _capture;
        _capture = null;
        return image;
    }

    public void RequestPresentMode(VkPresentModeKHR mode)
    {
        if (mode == _requestedPresentMode)
            return;
        _requestedPresentMode = mode;
        _needsRecreate = true;
    }

    /// <summary>
    /// Waits for this frame slot, rebuilds the swapchain if needed and acquires an image.
    /// Returns false when nothing should be drawn this iteration (minimized, or the swapchain was out of date).
    /// </summary>
    public bool BeginFrame(int2 framebufferSize)
    {
        if (framebufferSize.X <= 0 || framebufferSize.Y <= 0)
            return false;

        var device = _context.Device;
        var fence = _inFlight[_frame];

        var start = Stopwatch.GetTimestamp();
        device.WaitForFence(fence, -1);
        _fenceWaitMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;

        if (_needsRecreate || framebufferSize != _swapchainSourceSize)
            RecreateSwapchain(framebufferSize);

        start = Stopwatch.GetTimestamp();
        var imageIndex = 0;
        var result = device.PInvoke.vkAcquireNextImageKHR.Invoke(
            device.Handle,
            _swapchain.Handle,
            -1,
            _imageAvailable[_frame],
            VkFence.NullHandle,
            &imageIndex
        );
        _acquireMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;

        switch (result)
        {
            case VkResult.Success:
                break;
            case VkResult.SuboptimalKHR:
                _needsRecreate = true; // Still presentable: draw this frame, rebuild before the next one.
                break;
            case VkResult.ErrorOutOfDateKHR:
                _needsRecreate = true;
                return false; // The fence was not reset, so the next BeginFrame does not deadlock.
            default:
                throw new VkResultError(result, $"vkAcquireNextImageKHR failed: {result}");
        }

        device.ResetFences([fence]);
        _imageIndex = imageIndex;
        return true;
    }

    /// <summary>Records the scene and overlay passes, submits and presents. Call only after BeginFrame returned true.</summary>
    public void EndFrame(ImDrawDataPtr drawData, in SceneView view)
    {
        var start = Stopwatch.GetTimestamp();
        var commandBuffer = _commandBuffers[_frame];
        var extent = _swapchain.Extent;

        commandBuffer.Reset();
        commandBuffer.Begin(VkCommandBufferUsageFlags.OneTimeSubmitBit);

        var depth = _depthTargets[_frame];
        commandBuffer.PipelineBarrier(
            VkPipelineStageFlags.ColorAttachmentOutputBit | VkPipelineStageFlags.EarlyFragmentTestsBit | VkPipelineStageFlags.LateFragmentTestsBit,
            VkPipelineStageFlags.ColorAttachmentOutputBit | VkPipelineStageFlags.EarlyFragmentTestsBit,
            VkDependencyFlags.None,
            [],
            [],
            [
                new VkImageMemoryBarrier
                {
                    SrcAccessMask = VkAccessFlags.DepthStencilAttachmentWriteBit,
                    DstAccessMask = VkAccessFlags.DepthStencilAttachmentWriteBit | VkAccessFlags.DepthStencilAttachmentReadBit,
                    OldLayout = VkImageLayout.Undefined,
                    NewLayout = VkImageLayout.DepthAttachmentOptimal,
                    SrcQueueFamilyIndex = VK.QUEUE_FAMILY_IGNORED,
                    DstQueueFamilyIndex = VK.QUEUE_FAMILY_IGNORED,
                    Image = depth.Image,
                    SubresourceRange = DepthTarget.Range,
                },
                new VkImageMemoryBarrier
                {
                    SrcAccessMask = VkAccessFlags.None,
                    DstAccessMask = VkAccessFlags.ColorAttachmentWriteBit,
                    OldLayout = VkImageLayout.Undefined,
                    NewLayout = VkImageLayout.ColorAttachmentOptimal,
                    SrcQueueFamilyIndex = VK.QUEUE_FAMILY_IGNORED,
                    DstQueueFamilyIndex = VK.QUEUE_FAMILY_IGNORED,
                    Image = _swapchain.Images[_imageIndex],
                    SubresourceRange = Swapchain.ColorRange,
                },
            ]
        );

        // Scene pass (dynamic rendering): sprites with depth test.
        var colorAttachment = new VkRenderingAttachmentInfo
        {
            ImageView = _swapchain.Views[_imageIndex],
            ImageLayout = VkImageLayout.ColorAttachmentOptimal,
            LoadOp = VkAttachmentLoadOp.Clear,
            StoreOp = VkAttachmentStoreOp.Store,
            ClearValue = new VkClearColorValue { Float32 = ClearColor },
        };
        var depthAttachment = new VkRenderingAttachmentInfo
        {
            ImageView = depth.View,
            ImageLayout = VkImageLayout.DepthAttachmentOptimal,
            LoadOp = VkAttachmentLoadOp.Clear,
            StoreOp = VkAttachmentStoreOp.DontCare,
            ClearValue = new VkClearValue { DepthStencil = new VkClearDepthStencilValue { Depth = 0f } },
        };
        commandBuffer.BeginRendering(
            new VkRenderingInfo
            {
                RenderArea = new VkRect2D(extent),
                LayerCount = 1,
                ColorAttachmentCount = 1,
                ColorAttachments = &colorAttachment,
                DepthAttachment = &depthAttachment,
            }
        );
        Sprites.Record(commandBuffer, _frame, extent, view);
        Models?.Record(commandBuffer, _frame, extent, view);
        commandBuffer.EndRendering();

        var capturing = _captureRequested && _swapchain.CanCapture;
        var overlayCapture = capturing && _captureOverlay;
        if (capturing && !overlayCapture)
            RecordCapture(commandBuffer, extent, VkImageLayout.ColorAttachmentOptimal, VkPipelineStageFlags.ColorAttachmentOutputBit, VkAccessFlags.ColorAttachmentWriteBit,
                VkPipelineStageFlags.ColorAttachmentOutputBit, VkAccessFlags.ColorAttachmentReadBit | VkAccessFlags.ColorAttachmentWriteBit);
        _captureRequested = false;
        _captureOverlay = false;

        // Overlay pass: loads the scene, draws ImGui, final layout PresentSrcKHR.
        commandBuffer.BeginRenderPass(
            new VkRenderPassBeginInfo
            {
                RenderPass = _overlayPass,
                Framebuffer = _framebuffers[_imageIndex],
                RenderArea = new VkRect2D(extent),
            },
            VkSubpassContents.Inline
        );
        _imgui.RenderDrawData(drawData, commandBuffer);
        commandBuffer.EndRenderPass();
        if (overlayCapture)
            RecordCapture(commandBuffer, extent, VkImageLayout.PresentSrcKHR, VkPipelineStageFlags.ColorAttachmentOutputBit, VkAccessFlags.ColorAttachmentWriteBit,
                VkPipelineStageFlags.BottomOfPipeBit, VkAccessFlags.None);

        commandBuffer.End();
        var recordMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;

        start = Stopwatch.GetTimestamp();
        var renderFinished = _renderFinished[_imageIndex];
        _context.Queue.Submit(
            [_imageAvailable[_frame]],
            [VkPipelineStageFlags.ColorAttachmentOutputBit],
            [commandBuffer],
            [renderFinished],
            _inFlight[_frame]
        );
        var submitMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;

        start = Stopwatch.GetTimestamp();
        var swapchainHandle = _swapchain.Handle;
        var imageIndex = _imageIndex;
        var presentInfo = new VkPresentInfoKHR
        {
            WaitSemaphoreCount = 1,
            WaitSemaphores = &renderFinished,
            SwapchainCount = 1,
            Swapchains = &swapchainHandle,
            ImageIndices = &imageIndex,
        };
        var queue = _context.Queue;
        var result = queue.PInvoke.vkQueuePresentKHR.Invoke(queue.Handle, &presentInfo);
        var presentMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;

        if (result is VkResult.ErrorOutOfDateKHR or VkResult.SuboptimalKHR)
            _needsRecreate = true;
        else if (result != VkResult.Success)
            throw new VkResultError(result, $"vkQueuePresentKHR failed: {result}");

        if (capturing)
            ReadCapture(extent);

        LastTimings = new FrameTimings(_fenceWaitMs, _acquireMs, recordMs, submitMs, presentMs);
        _frame = (_frame + 1) % FRAMES_IN_FLIGHT;
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        var device = _context.Device;
        device.WaitIdle();
        _imgui.Dispose();
        Sprites.Dispose();
        _captureBuffer?.Dispose();
        DestroyDepthTargets();
        DestroyPerImageResources();
        device.DestroyRenderPass(_overlayPass, null);
        for (var i = 0; i < FRAMES_IN_FLIGHT; i++)
        {
            device.DestroySemaphore(_imageAvailable[i], null);
            device.DestroyFence(_inFlight[i], null);
            device.DestroyCommandPool(_commandPools[i], null);
        }
        _swapchain.Dispose();
    }

    /// <summary>
    /// Copies the swapchain image into the capture buffer and returns it to <paramref name="layout"/>: after the scene pass (attachment layout,
    /// the overlay pass follows) or after the overlay pass (present layout).
    /// </summary>
    private void RecordCapture(CommandBuffer commandBuffer, VkExtent2D extent, VkImageLayout layout, VkPipelineStageFlags writeStage, VkAccessFlags writeAccess,
        VkPipelineStageFlags nextStage, VkAccessFlags nextAccess)
    {
        var size = (long)extent.Width * extent.Height * 4;
        if (_captureBuffer is null || _captureBuffer.Size < size)
        {
            _captureBuffer?.Dispose();
            _captureBuffer = new GpuBuffer(_context, size, VkBufferUsageFlags.TransferDstBit);
        }

        var image = _swapchain.Images[_imageIndex];
        ImageBarrier(commandBuffer, image, layout, VkImageLayout.TransferSrcOptimal, writeStage, writeAccess, VkPipelineStageFlags.TransferBit, VkAccessFlags.TransferReadBit);
        var copy = new VkBufferImageCopy
        {
            ImageSubresource = new VkImageSubresourceLayers { AspectMask = VkImageAspectFlags.ColorBit, MipLevel = 0, BaseArrayLayer = 0, LayerCount = 1 },
            ImageOffset = new VkOffset3D(0, 0, 0),
            ImageExtent = new VkExtent3D(extent.Width, extent.Height, 1),
        };
        commandBuffer.CopyImageToBuffer(image, VkImageLayout.TransferSrcOptimal, _captureBuffer.Buffer, [copy]);
        commandBuffer.PipelineBarrier(
            VkPipelineStageFlags.TransferBit,
            VkPipelineStageFlags.HostBit,
            VkDependencyFlags.None,
            [new VkMemoryBarrier { SrcAccessMask = VkAccessFlags.TransferWriteBit, DstAccessMask = VkAccessFlags.HostReadBit }],
            [],
            []
        );
        ImageBarrier(commandBuffer, image, VkImageLayout.TransferSrcOptimal, layout, VkPipelineStageFlags.TransferBit, VkAccessFlags.TransferReadBit, nextStage, nextAccess);
    }

    /// <summary>Waits for the frame that holds the copy and converts it to RGBA.</summary>
    private void ReadCapture(VkExtent2D extent)
    {
        _context.Device.WaitForFence(_inFlight[_frame], -1);
        var width = (int)extent.Width;
        var height = (int)extent.Height;
        var pixels = new byte[width * height * 4];
        new ReadOnlySpan<byte>(_captureBuffer!.Mapped, pixels.Length).CopyTo(pixels);
        if (_swapchain.Format is VkFormat.B8G8R8A8UNorm or VkFormat.B8G8R8A8SRGB)
        {
            for (var i = 0; i < pixels.Length; i += 4)
                (pixels[i], pixels[i + 2]) = (pixels[i + 2], pixels[i]);
        }

        // The scene writes opaque pixels, but the clear and the alpha channel of the surface format may not be 255: store opaque.
        for (var i = 3; i < pixels.Length; i += 4)
            pixels[i] = 255;
        _capture = new RgbaImage(width, height, pixels);
    }

    private static void ImageBarrier(CommandBuffer commandBuffer, VkImage image, VkImageLayout oldLayout, VkImageLayout newLayout,
        VkPipelineStageFlags srcStage, VkAccessFlags srcAccess, VkPipelineStageFlags dstStage, VkAccessFlags dstAccess)
    {
        commandBuffer.PipelineBarrier(
            srcStage,
            dstStage,
            VkDependencyFlags.None,
            [],
            [],
            [
                new VkImageMemoryBarrier
                {
                    SrcAccessMask = srcAccess,
                    DstAccessMask = dstAccess,
                    OldLayout = oldLayout,
                    NewLayout = newLayout,
                    SrcQueueFamilyIndex = VK.QUEUE_FAMILY_IGNORED,
                    DstQueueFamilyIndex = VK.QUEUE_FAMILY_IGNORED,
                    Image = image,
                    SubresourceRange = Swapchain.ColorRange,
                },
            ]
        );
    }

    private void RecreateSwapchain(int2 framebufferSize)
    {
        _context.Device.WaitIdle();
        DestroyPerImageResources();
        DestroyDepthTargets();

        var old = _swapchain;
        _swapchain = new Swapchain(_context, framebufferSize, _requestedPresentMode, old.Handle);
        old.Dispose();
        _swapchainSourceSize = framebufferSize;

        if (_swapchain.Format != _overlayFormat)
            throw new NotSupportedException(
                $"Swapchain format changed from {_overlayFormat} to {_swapchain.Format}; the overlay pass would need a rebuild"
            );

        CreatePerImageResources();
        CreateDepthTargets();
        _needsRecreate = false;
        SwapchainRebuildCount++;
    }

    private void CreatePerImageResources()
    {
        var device = _context.Device;
        var count = _swapchain.ImageCount;
        _framebuffers = new VkFramebuffer[count];
        _renderFinished = new VkSemaphore[count];
        for (var i = 0; i < count; i++)
        {
            var view = _swapchain.Views[i];
            _framebuffers[i] = device.CreateFramebuffer(
                new VkFramebufferCreateInfo
                {
                    RenderPass = _overlayPass,
                    AttachmentCount = 1,
                    Attachments = &view,
                    Width = _swapchain.Extent.Width,
                    Height = _swapchain.Extent.Height,
                    Layers = 1,
                },
                null
            );
            _renderFinished[i] = device.CreateSemaphore(new VkSemaphoreCreateInfo(), null);
        }
    }

    private void CreateDepthTargets()
    {
        for (var i = 0; i < FRAMES_IN_FLIGHT; i++)
            _depthTargets[i] = new DepthTarget(_context, _swapchain.Extent);
    }

    private void DestroyDepthTargets()
    {
        foreach (var target in _depthTargets)
            target?.Dispose();
    }

    private void DestroyPerImageResources()
    {
        var device = _context.Device;
        foreach (var framebuffer in _framebuffers)
            device.DestroyFramebuffer(framebuffer, null);
        foreach (var semaphore in _renderFinished)
            device.DestroySemaphore(semaphore, null);
        _framebuffers = [];
        _renderFinished = [];
    }

    /// <summary>Render pass shape follows Brutal.ImGui.Backends VulkanBackend.Helpers.cs, with LoadOp Load to keep the scene.</summary>
    private static VkRenderPass CreateOverlayPass(DeviceEx device, VkFormat format)
    {
        var attachment = new VkAttachmentDescription
        {
            Format = format,
            Samples = VkSampleCountFlags._1Bit,
            LoadOp = VkAttachmentLoadOp.Load,
            StoreOp = VkAttachmentStoreOp.Store,
            StencilLoadOp = VkAttachmentLoadOp.DontCare,
            StencilStoreOp = VkAttachmentStoreOp.DontCare,
            InitialLayout = VkImageLayout.ColorAttachmentOptimal,
            FinalLayout = VkImageLayout.PresentSrcKHR,
        };
        var colorReference = new VkAttachmentReference { Attachment = 0, Layout = VkImageLayout.ColorAttachmentOptimal };
        var subpass = new VkSubpassDescription
        {
            PipelineBindPoint = VkPipelineBindPoint.Graphics,
            ColorAttachmentCount = 1,
            ColorAttachments = &colorReference,
        };
        // Orders the overlay after the scene pass writes to the same image.
        var dependency = new VkSubpassDependency
        {
            SrcSubpass = VK.SUBPASS_EXTERNAL,
            DstSubpass = 0,
            SrcStageMask = VkPipelineStageFlags.ColorAttachmentOutputBit,
            DstStageMask = VkPipelineStageFlags.ColorAttachmentOutputBit,
            SrcAccessMask = VkAccessFlags.ColorAttachmentWriteBit,
            DstAccessMask = VkAccessFlags.ColorAttachmentReadBit | VkAccessFlags.ColorAttachmentWriteBit,
        };

        return device.CreateRenderPass(
            new VkRenderPassCreateInfo
            {
                AttachmentCount = 1,
                Attachments = &attachment,
                SubpassCount = 1,
                Subpasses = &subpass,
                DependencyCount = 1,
                Dependencies = &dependency,
            },
            null
        );
    }
}
