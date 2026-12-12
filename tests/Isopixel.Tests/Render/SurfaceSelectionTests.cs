using Brutal.Numerics;
using Brutal.VulkanApi;
using Isopixel.Render;

namespace Isopixel.Tests.Render;

/// <summary>Swapchain policy only: plain structs, no Vulkan calls, no GPU.</summary>
public sealed class SurfaceSelectionTests
{
    [Fact]
    public void FixedCurrentExtentWins()
    {
        var capabilities = new VkSurfaceCapabilitiesKHR { CurrentExtent = new VkExtent2D(3200, 1800) };

        var extent = SurfaceSelection.ChooseExtent(capabilities, new int2(1600, 900));

        Assert.Equal(3200, extent.Width);
        Assert.Equal(1800, extent.Height);
    }

    [Fact]
    public void UndefinedCurrentExtentClampsTheFramebufferSize()
    {
        var capabilities = new VkSurfaceCapabilitiesKHR
        {
            CurrentExtent = new VkExtent2D(-1, -1),
            MinImageExtent = new VkExtent2D(64, 64),
            MaxImageExtent = new VkExtent2D(4096, 2048),
        };

        var extent = SurfaceSelection.ChooseExtent(capabilities, new int2(8000, 10));

        Assert.Equal(4096, extent.Width);
        Assert.Equal(64, extent.Height);
    }

    [Theory]
    [InlineData(2, 3, 3, 3)]
    [InlineData(2, 2, 3, 2)]
    [InlineData(4, 8, 3, 4)]
    [InlineData(2, 0, 5, 5)]
    public void ImageCountRespectsSurfaceLimits(int min, int max, int desired, int expected)
    {
        var capabilities = new VkSurfaceCapabilitiesKHR { MinImageCount = min, MaxImageCount = max };

        Assert.Equal(expected, SurfaceSelection.ChooseImageCount(capabilities, desired));
    }

    [Fact]
    public void UnsupportedPresentModeFallsBackToFifo()
    {
        ReadOnlySpan<VkPresentModeKHR> available = [VkPresentModeKHR.FifoKHR, VkPresentModeKHR.ImmediateKHR];

        Assert.Equal(VkPresentModeKHR.ImmediateKHR, SurfaceSelection.ChoosePresentMode(available, VkPresentModeKHR.ImmediateKHR));
        Assert.Equal(VkPresentModeKHR.FifoKHR, SurfaceSelection.ChoosePresentMode(available, VkPresentModeKHR.MailboxKHR));
    }

    [Fact]
    public void PrefersUnormBgraInSrgbColorSpace()
    {
        ReadOnlySpan<VkSurfaceFormatKHR> available =
        [
            new VkSurfaceFormatKHR { Format = VkFormat.B8G8R8A8SRGB, ColorSpace = VkColorSpaceKHR.SRGBNonlinearKHR },
            new VkSurfaceFormatKHR { Format = VkFormat.B8G8R8A8UNorm, ColorSpace = VkColorSpaceKHR.SRGBNonlinearKHR },
        ];

        Assert.Equal(VkFormat.B8G8R8A8UNorm, SurfaceSelection.ChooseFormat(available).Format);
    }

    [Fact]
    public void OpaqueCompositeAlphaIsPreferred()
    {
        var supported = VkCompositeAlphaFlagsKHR.InheritBitKHR | VkCompositeAlphaFlagsKHR.OpaqueBitKHR;

        Assert.Equal(VkCompositeAlphaFlagsKHR.OpaqueBitKHR, SurfaceSelection.ChooseCompositeAlpha(supported));
    }
}
