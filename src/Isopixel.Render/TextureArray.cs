using Brutal;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Abstractions;

namespace Isopixel.Render;

/// <summary>
/// Atlas storage: one 2D array image (R8G8B8A8_SRGB, one page per layer), nearest sampler. Uploads are
/// blocking and meant for loading time; the image is always left in ShaderReadOnlyOptimal.
/// Layout of the page rectangles is decided by <c>Isopixel.Core.Atlas.ShelfPacker</c>.
/// </summary>
public sealed unsafe class TextureArray : IDisposable
{
    public const VkFormat FORMAT = VkFormat.R8G8B8A8SRGB;

    private readonly VulkanContext _context;
    private readonly DeviceEx _device;
    private readonly VkImage _image;
    private readonly VkDeviceMemory _memory;
    private readonly VkCommandPool _pool;

    public TextureArray(VulkanContext context, int pageSize, int pageCount)
    {
        _context = context;
        _device = context.Device;
        PageSize = pageSize;
        PageCount = pageCount;

        _image = _device.CreateImage(
            new VkImageCreateInfo
            {
                ImageType = VkImageType._2D,
                Format = FORMAT,
                Extent = new VkExtent3D(pageSize, pageSize, 1),
                MipLevels = 1,
                ArrayLayers = pageCount,
                Samples = VkSampleCountFlags._1Bit,
                Tiling = VkImageTiling.Optimal,
                Usage = VkImageUsageFlags.SampledBit | VkImageUsageFlags.TransferDstBit,
                SharingMode = VkSharingMode.Exclusive,
                InitialLayout = VkImageLayout.Undefined,
            },
            null
        );
        _memory = _device.AllocateMemory(context.PhysicalDevice, _image, VkMemoryPropertyFlags.DeviceLocalBit, null);
        _device.BindImageMemory(_image, _memory, (ByteSize64)0);

        View = _device.CreateImageView(
            new VkImageViewCreateInfo
            {
                Image = _image,
                ViewType = VkImageViewType._2DArray,
                Format = FORMAT,
                SubresourceRange = Range,
            },
            null
        );
        Sampler = _device.CreateSampler(
            new VkSamplerCreateInfo
            {
                MagFilter = VkFilter.Nearest,
                MinFilter = VkFilter.Nearest,
                MipmapMode = VkSamplerMipmapMode.Nearest,
                AddressModeU = VkSamplerAddressMode.ClampToEdge,
                AddressModeV = VkSamplerAddressMode.ClampToEdge,
                AddressModeW = VkSamplerAddressMode.ClampToEdge,
                MaxLod = 0f,
            },
            null
        );
        _pool = _device.CreateCommandPool(
            new VkCommandPoolCreateInfo { QueueFamilyIndex = context.QueueFamily, Flags = VkCommandPoolCreateFlags.TransientBit },
            null
        );

        // Clear every page to transparent so unwritten texels (gutters, unused pages) are well defined.
        RunOneShot(commandBuffer =>
        {
            Barrier(commandBuffer, VkImageLayout.Undefined, VkImageLayout.TransferDstOptimal);
            var clear = new VkClearColorValue { Float32 = default };
            var range = Range;
            commandBuffer.ClearColorImage(_image, VkImageLayout.TransferDstOptimal, &clear, [range]);
            Barrier(commandBuffer, VkImageLayout.TransferDstOptimal, VkImageLayout.ShaderReadOnlyOptimal);
        });
    }

    public int PageSize { get; }

    public int PageCount { get; }

    public VkImageView View { get; }

    public VkSampler Sampler { get; }

    private VkImageSubresourceRange Range =>
        new()
        {
            AspectMask = VkImageAspectFlags.ColorBit,
            LevelCount = 1,
            LayerCount = PageCount,
        };

    /// <summary>Copies tightly packed RGBA8 pixels (sRGB encoded) into a rectangle of one page and waits.</summary>
    public void Upload(int page, int x, int y, int width, int height, ReadOnlySpan<byte> rgba)
    {
        if ((uint)page >= (uint)PageCount)
            throw new ArgumentOutOfRangeException(nameof(page));
        if (x < 0 || y < 0 || x + width > PageSize || y + height > PageSize)
            throw new ArgumentOutOfRangeException(nameof(x), "Rectangle outside the page");
        if (rgba.Length != width * height * 4)
            throw new ArgumentException("Pixel data does not match the rectangle", nameof(rgba));

        using var staging = new GpuBuffer(_context, rgba.Length, VkBufferUsageFlags.TransferSrcBit);
        rgba.CopyTo(staging.AsSpan<byte>(rgba.Length));

        RunOneShot(commandBuffer =>
        {
            Barrier(commandBuffer, VkImageLayout.ShaderReadOnlyOptimal, VkImageLayout.TransferDstOptimal);
            var copy = new VkBufferImageCopy
            {
                ImageSubresource = new VkImageSubresourceLayers
                {
                    AspectMask = VkImageAspectFlags.ColorBit,
                    MipLevel = 0,
                    BaseArrayLayer = page,
                    LayerCount = 1,
                },
                ImageOffset = new VkOffset3D(x, y, 0),
                ImageExtent = new VkExtent3D(width, height, 1),
            };
            commandBuffer.CopyBufferToImage(staging.Buffer, _image, VkImageLayout.TransferDstOptimal, [copy]);
            Barrier(commandBuffer, VkImageLayout.TransferDstOptimal, VkImageLayout.ShaderReadOnlyOptimal);
        });
    }

    public void Dispose()
    {
        _device.WaitIdle();
        _device.DestroyCommandPool(_pool, null);
        _device.DestroySampler(Sampler, null);
        _device.DestroyImageView(View, null);
        _device.DestroyImage(_image, null);
        _device.FreeMemory(_memory, null);
    }

    private void Barrier(CommandBuffer commandBuffer, VkImageLayout oldLayout, VkImageLayout newLayout)
    {
        var toTransfer = newLayout == VkImageLayout.TransferDstOptimal;
        commandBuffer.PipelineBarrier(
            toTransfer ? VkPipelineStageFlags.FragmentShaderBit | VkPipelineStageFlags.TopOfPipeBit : VkPipelineStageFlags.TransferBit,
            toTransfer ? VkPipelineStageFlags.TransferBit : VkPipelineStageFlags.FragmentShaderBit,
            VkDependencyFlags.None,
            [],
            [],
            [
                new VkImageMemoryBarrier
                {
                    SrcAccessMask = toTransfer ? VkAccessFlags.None : VkAccessFlags.TransferWriteBit,
                    DstAccessMask = toTransfer ? VkAccessFlags.TransferWriteBit : VkAccessFlags.ShaderReadBit,
                    OldLayout = oldLayout,
                    NewLayout = newLayout,
                    SrcQueueFamilyIndex = VK.QUEUE_FAMILY_IGNORED,
                    DstQueueFamilyIndex = VK.QUEUE_FAMILY_IGNORED,
                    Image = _image,
                    SubresourceRange = Range,
                },
            ]
        );
    }

    private void RunOneShot(Action<CommandBuffer> record)
    {
        var commandBuffer = _device.AllocateCommandBuffer(
            new VkCommandBufferAllocateInfo { CommandPool = _pool, Level = VkCommandBufferLevel.Primary }
        );
        var fence = _device.CreateFence(VkFenceCreateFlags.None, null);
        commandBuffer.Begin(VkCommandBufferUsageFlags.OneTimeSubmitBit);
        record(commandBuffer);
        commandBuffer.End();
        _context.Queue.Submit([], [], [commandBuffer], [], fence);
        _device.WaitForFence(fence, -1);
        _device.DestroyFence(fence, null);
        _device.ResetCommandPool(_pool, VkCommandPoolResetFlags.None);
    }
}
