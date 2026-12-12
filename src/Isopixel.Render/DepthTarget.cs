using Brutal;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Abstractions;

namespace Isopixel.Render;

/// <summary>
/// Depth image for the scene pass. Reverse-Z style: larger depth is nearer (see sprite.vert), cleared to 0.
/// D32_SFLOAT is available everywhere MoltenVK runs (D24 is not).
/// </summary>
public sealed class DepthTarget : IDisposable
{
    public const VkFormat FORMAT = VkFormat.D32SFloat;

    private readonly DeviceEx _device;
    private readonly VkDeviceMemory _memory;

    public DepthTarget(VulkanContext context, VkExtent2D extent)
    {
        _device = context.Device;
        Image = _device.CreateImage(
            new VkImageCreateInfo
            {
                ImageType = VkImageType._2D,
                Format = FORMAT,
                Extent = new VkExtent3D(extent.Width, extent.Height, 1),
                MipLevels = 1,
                ArrayLayers = 1,
                Samples = VkSampleCountFlags._1Bit,
                Tiling = VkImageTiling.Optimal,
                Usage = VkImageUsageFlags.DepthStencilAttachmentBit,
                SharingMode = VkSharingMode.Exclusive,
                InitialLayout = VkImageLayout.Undefined,
            },
            null
        );
        _memory = _device.AllocateMemory(context.PhysicalDevice, Image, VkMemoryPropertyFlags.DeviceLocalBit, null);
        _device.BindImageMemory(Image, _memory, (ByteSize64)0);
        View = _device.CreateImageView(
            new VkImageViewCreateInfo { Image = Image, ViewType = VkImageViewType._2D, Format = FORMAT, SubresourceRange = Range },
            null
        );
    }

    public static VkImageSubresourceRange Range =>
        new()
        {
            AspectMask = VkImageAspectFlags.DepthBit,
            LevelCount = 1,
            LayerCount = 1,
        };

    public VkImage Image { get; }

    public VkImageView View { get; }

    public void Dispose()
    {
        _device.DestroyImageView(View, null);
        _device.DestroyImage(Image, null);
        _device.FreeMemory(_memory, null);
    }
}
