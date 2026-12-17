using Brutal;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Abstractions;
using Isopixel.Core.Imaging;

namespace Isopixel.Render;

/// <summary>
/// A plain 2D RGBA image for the ImGui overlay (R8G8B8A8_SRGB like the atlas, nearest sampler), uploaded once and left in
/// ShaderReadOnlyOptimal. The atlas is a 2D array image, which ImGui's shader (sampler2D) cannot read, so UI pictures get their own.
/// Register it with <see cref="FrameRenderer.AddUiTexture"/>.
/// </summary>
public sealed unsafe class UiTexture : IDisposable
{
    private readonly DeviceEx _device;
    private readonly VkImage _image;
    private readonly VkDeviceMemory _memory;

    public UiTexture(VulkanContext context, RgbaImage image)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(image);
        _device = context.Device;
        Width = image.Width;
        Height = image.Height;
        var range = new VkImageSubresourceRange { AspectMask = VkImageAspectFlags.ColorBit, LevelCount = 1, LayerCount = 1 };

        _image = _device.CreateImage(
            new VkImageCreateInfo
            {
                ImageType = VkImageType._2D,
                Format = TextureArray.FORMAT,
                Extent = new VkExtent3D(image.Width, image.Height, 1),
                MipLevels = 1,
                ArrayLayers = 1,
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
            new VkImageViewCreateInfo { Image = _image, ViewType = VkImageViewType._2D, Format = TextureArray.FORMAT, SubresourceRange = range },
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

        using var staging = new GpuBuffer(context, image.Pixels.Length, VkBufferUsageFlags.TransferSrcBit);
        image.Pixels.CopyTo(staging.AsSpan<byte>(image.Pixels.Length));
        var pool = _device.CreateCommandPool(
            new VkCommandPoolCreateInfo { QueueFamilyIndex = context.QueueFamily, Flags = VkCommandPoolCreateFlags.TransientBit },
            null
        );
        var commandBuffer = _device.AllocateCommandBuffer(new VkCommandBufferAllocateInfo { CommandPool = pool, Level = VkCommandBufferLevel.Primary });
        var fence = _device.CreateFence(VkFenceCreateFlags.None, null);
        commandBuffer.Begin(VkCommandBufferUsageFlags.OneTimeSubmitBit);
        Barrier(commandBuffer, range, VkImageLayout.Undefined, VkImageLayout.TransferDstOptimal);
        var copy = new VkBufferImageCopy
        {
            ImageSubresource = new VkImageSubresourceLayers { AspectMask = VkImageAspectFlags.ColorBit, MipLevel = 0, BaseArrayLayer = 0, LayerCount = 1 },
            ImageExtent = new VkExtent3D(image.Width, image.Height, 1),
        };
        commandBuffer.CopyBufferToImage(staging.Buffer, _image, VkImageLayout.TransferDstOptimal, [copy]);
        Barrier(commandBuffer, range, VkImageLayout.TransferDstOptimal, VkImageLayout.ShaderReadOnlyOptimal);
        commandBuffer.End();
        context.Queue.Submit([], [], [commandBuffer], [], fence);
        _device.WaitForFence(fence, -1);
        _device.DestroyFence(fence, null);
        _device.DestroyCommandPool(pool, null);
    }

    public int Width { get; }

    public int Height { get; }

    public VkImageView View { get; }

    public VkSampler Sampler { get; }

    public void Dispose()
    {
        _device.WaitIdle();
        _device.DestroySampler(Sampler, null);
        _device.DestroyImageView(View, null);
        _device.DestroyImage(_image, null);
        _device.FreeMemory(_memory, null);
    }

    private void Barrier(CommandBuffer commandBuffer, VkImageSubresourceRange range, VkImageLayout oldLayout, VkImageLayout newLayout)
    {
        var toTransfer = newLayout == VkImageLayout.TransferDstOptimal;
        commandBuffer.PipelineBarrier(
            toTransfer ? VkPipelineStageFlags.TopOfPipeBit : VkPipelineStageFlags.TransferBit,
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
                    SubresourceRange = range,
                },
            ]
        );
    }
}
