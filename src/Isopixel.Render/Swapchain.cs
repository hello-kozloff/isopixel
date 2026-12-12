using Brutal.Numerics;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Abstractions;

namespace Isopixel.Render;

/// <summary>
/// Swapchain plus one image view per image. Rebuilt on resize or present-mode change by
/// <see cref="FrameRenderer"/>. Creation follows samples/Demo/DemoVulkan.cs (BRUTAL 53e63be).
/// </summary>
public sealed unsafe class Swapchain : IDisposable
{
    /// <summary>Triple buffering when the surface allows it (MoltenVK: CAMetalLayer drawable count 2..3).</summary>
    public const int DESIRED_IMAGE_COUNT = 3;

    private readonly DeviceEx _device;

    internal Swapchain(VulkanContext context, int2 framebufferSize, VkPresentModeKHR preferredPresentMode, VkSwapchainKHR oldSwapchain)
    {
        _device = context.Device;
        var physicalDevice = context.PhysicalDevice;
        var surface = context.Surface;
        var capabilities = physicalDevice.GetSurfaceCapabilitiesKHR(surface);

        Span<VkSurfaceFormatKHR> formats = stackalloc VkSurfaceFormatKHR[physicalDevice.GetSurfaceFormatsKHR_Count(surface)];
        physicalDevice.GetSurfaceFormatsKHR_Write(surface, formats);
        var surfaceFormat = SurfaceSelection.ChooseFormat(formats);

        Span<VkPresentModeKHR> presentModes = stackalloc VkPresentModeKHR[
            physicalDevice.GetSurfacePresentModesKHR_Count(surface)
        ];
        physicalDevice.GetSurfacePresentModesKHR_Write(surface, presentModes);

        Format = surfaceFormat.Format;
        ColorSpace = surfaceFormat.ColorSpace;
        PresentMode = SurfaceSelection.ChoosePresentMode(presentModes, preferredPresentMode);
        SupportedPresentModes = presentModes.ToArray();
        Extent = SurfaceSelection.ChooseExtent(capabilities, framebufferSize);
        // Frame capture (--capture) copies the image to a buffer, which needs TRANSFER_SRC; skipped where the surface does not offer it.
        CanCapture = (capabilities.SupportedUsageFlags & VkImageUsageFlags.TransferSrcBit) != 0;

        Handle = _device.CreateSwapchainKHR(
            new VkSwapchainCreateInfoKHR
            {
                Surface = surface,
                MinImageCount = SurfaceSelection.ChooseImageCount(capabilities, DESIRED_IMAGE_COUNT),
                ImageFormat = Format,
                ImageColorSpace = ColorSpace,
                ImageExtent = Extent,
                ImageArrayLayers = 1,
                ImageUsage = CanCapture ? VkImageUsageFlags.ColorAttachmentBit | VkImageUsageFlags.TransferSrcBit : VkImageUsageFlags.ColorAttachmentBit,
                ImageSharingMode = VkSharingMode.Exclusive,
                PreTransform = capabilities.CurrentTransform,
                CompositeAlpha = SurfaceSelection.ChooseCompositeAlpha(capabilities.SupportedCompositeAlpha),
                PresentMode = PresentMode,
                Clipped = true,
                OldSwapchain = oldSwapchain,
            },
            null
        );

        Images = new VkImage[_device.GetSwapchainImagesKHR_Count(Handle)];
        _device.GetSwapchainImagesKHR_Write(Handle, Images);

        Views = new VkImageView[Images.Length];
        for (var i = 0; i < Images.Length; i++)
        {
            Views[i] = _device.CreateImageView(
                new VkImageViewCreateInfo
                {
                    Image = Images[i],
                    ViewType = VkImageViewType._2D,
                    Format = Format,
                    SubresourceRange = ColorRange,
                },
                null
            );
        }
    }

    public static VkImageSubresourceRange ColorRange =>
        new()
        {
            AspectMask = VkImageAspectFlags.ColorBit,
            LevelCount = 1,
            LayerCount = 1,
        };

    public VkSwapchainKHR Handle { get; }

    public VkFormat Format { get; }

    public VkColorSpaceKHR ColorSpace { get; }

    public VkExtent2D Extent { get; }

    public VkPresentModeKHR PresentMode { get; }

    /// <summary>Whether the images can be copied out (TRANSFER_SRC usage), see <see cref="FrameRenderer.RequestCapture"/>.</summary>
    public bool CanCapture { get; }

    public int ImageCount => Images.Length;

    internal VkImage[] Images { get; }

    internal VkImageView[] Views { get; }

    internal VkPresentModeKHR[] SupportedPresentModes { get; }

    public void Dispose()
    {
        foreach (var view in Views)
            _device.DestroyImageView(view, null);
        _device.DestroySwapchainKHR(Handle, null);
    }
}
