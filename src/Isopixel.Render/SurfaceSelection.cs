using Brutal.Numerics;
using Brutal.VulkanApi;

namespace Isopixel.Render;

/// <summary>
/// Pure swapchain policy: no Vulkan calls, so it is unit-testable without a GPU.
/// Extent and image-count rules follow samples/Demo/DemoVulkan.cs (BRUTAL 53e63be).
/// </summary>
public static class SurfaceSelection
{
    /// <summary>
    /// UNORM swapchain: ImGui and the M0 clear write gamma-space colors directly.
    /// The world color pipeline (sRGB textures and targets) is decided in M1.
    /// </summary>
    public static VkSurfaceFormatKHR ChooseFormat(ReadOnlySpan<VkSurfaceFormatKHR> available)
    {
        if (available.IsEmpty)
            throw new ArgumentException("The surface reports no formats", nameof(available));

        foreach (var preferred in (ReadOnlySpan<VkFormat>)[VkFormat.B8G8R8A8UNorm, VkFormat.R8G8B8A8UNorm])
        {
            foreach (var candidate in available)
            {
                if (candidate.Format == preferred && candidate.ColorSpace == VkColorSpaceKHR.SRGBNonlinearKHR)
                    return candidate;
            }
        }

        return available[0];
    }

    /// <summary>FIFO is the only mode the spec guarantees, so it is the fallback.</summary>
    public static VkPresentModeKHR ChoosePresentMode(
        ReadOnlySpan<VkPresentModeKHR> available,
        VkPresentModeKHR preferred
    ) => available.Contains(preferred) ? preferred : VkPresentModeKHR.FifoKHR;

    /// <summary>A current extent of 0xFFFFFFFF (-1) lets the swapchain pick its size within the limits.</summary>
    public static VkExtent2D ChooseExtent(in VkSurfaceCapabilitiesKHR capabilities, int2 framebufferSize)
    {
        var current = capabilities.CurrentExtent;
        if (current.Width != -1 || current.Height != -1)
            return current;

        return new VkExtent2D(
            Math.Clamp(framebufferSize.X, capabilities.MinImageExtent.Width, capabilities.MaxImageExtent.Width),
            Math.Clamp(framebufferSize.Y, capabilities.MinImageExtent.Height, capabilities.MaxImageExtent.Height)
        );
    }

    /// <summary>A MaxImageCount of 0 means no upper limit.</summary>
    public static int ChooseImageCount(in VkSurfaceCapabilitiesKHR capabilities, int desired)
    {
        var count = Math.Max(capabilities.MinImageCount, desired);
        return capabilities.MaxImageCount > 0 ? Math.Min(count, capabilities.MaxImageCount) : count;
    }

    public static VkCompositeAlphaFlagsKHR ChooseCompositeAlpha(VkCompositeAlphaFlagsKHR supported)
    {
        foreach (
            var mode in (ReadOnlySpan<VkCompositeAlphaFlagsKHR>)
                [
                    VkCompositeAlphaFlagsKHR.OpaqueBitKHR,
                    VkCompositeAlphaFlagsKHR.PreMultipliedBitKHR,
                    VkCompositeAlphaFlagsKHR.PostMultipliedBitKHR,
                    VkCompositeAlphaFlagsKHR.InheritBitKHR,
                ]
        )
        {
            if ((supported & mode) != 0)
                return mode;
        }

        throw new ArgumentException("The surface supports no composite alpha mode", nameof(supported));
    }

    public static string PresentModeName(VkPresentModeKHR mode) =>
        mode switch
        {
            VkPresentModeKHR.FifoKHR => "FIFO",
            VkPresentModeKHR.FifoRelaxedKHR => "FIFO_RELAXED",
            VkPresentModeKHR.MailboxKHR => "MAILBOX",
            VkPresentModeKHR.ImmediateKHR => "IMMEDIATE",
            _ => "OTHER",
        };
}
