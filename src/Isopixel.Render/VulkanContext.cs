using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Brutal;
using Brutal.GlfwApi;
using Brutal.Logging;
using Brutal.Strings;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Abstractions;

namespace Isopixel.Render;

/// <summary>
/// Owns the Vulkan instance, window surface, logical device and the single graphics+present queue.
/// Setup follows samples/Demo/DemoVulkan.cs and samples/Hello/HelloVulkanAbstractions.cs (BRUTAL 53e63be):
/// VulkanHelpers adds the MoltenVK portability extensions and flags on macOS.
/// </summary>
public sealed unsafe class VulkanContext : IDisposable
{
    /// <summary>Minimum device API version: dynamic rendering and synchronization2 are core in 1.3.</summary>
    public const int REQUIRED_API_VERSION = (int)VulkanHelpers.Api.VERSION_1_3;

    private static readonly LogCategory _log = LogCategory.Make("Vulkan");
    private static int _validationErrors;
    private static int _validationWarnings;

    private readonly VkDebugUtilsMessengerEXT _messenger;
    private bool _disposed;

    public VulkanContext(GlfwWindow window, bool enableValidation)
    {
        ArgumentNullException.ThrowIfNull(window);

        var extensions = new HashSet<string>();
        VulkanHelpers.AddPlatformRequiredExtensions(extensions);
        var glfwExtensions = Glfw.GetRequiredInstanceExtensions(out var glfwExtensionCount);
        for (var i = 0; i < glfwExtensionCount; i++)
            extensions.Add(Utf8.GetString(glfwExtensions[i]));

        var layers = new HashSet<string>();
        ValidationEnabled = enableValidation && VulkanHelpers.Validation.IsSupported;
        if (ValidationEnabled)
        {
            VulkanHelpers.AddValidationLayers(layers);
            extensions.Add(VK.EXT_DEBUG_UTILS_EXTENSION_NAME);
        }

        var messengerInfo = new VkDebugUtilsMessengerCreateInfoEXT
        {
            MessageSeverity =
                VkDebugUtilsMessageSeverityFlagsEXT.ErrorBitEXT | VkDebugUtilsMessageSeverityFlagsEXT.WarningBitEXT,
            MessageType =
                VkDebugUtilsMessageTypeFlagsEXT.GeneralBitEXT
                | VkDebugUtilsMessageTypeFlagsEXT.ValidationBitEXT
                | VkDebugUtilsMessageTypeFlagsEXT.PerformanceBitEXT,
            PfnUserCallback = new PfnVkDebugUtilsMessengerCallbackEXT(&OnDebugMessage),
        };

        try
        {
            Instance = CreateInstance(extensions, layers, ValidationEnabled ? &messengerInfo : null);
        }
        catch (VkResultError error) when (ValidationEnabled && error.Result == VkResult.ErrorLayerNotPresent)
        {
            // The manifest was found but its library failed to load. Homebrew's manifest names the dylib without
            // a path, so dyld needs /opt/homebrew/lib on DYLD_FALLBACK_LIBRARY_PATH (eng/run.sh sets it).
            _log.Warning(
                "Validation layer is installed but failed to load; continuing without validation. On macOS with Homebrew run via eng/run.sh or set DYLD_FALLBACK_LIBRARY_PATH=/opt/homebrew/lib"
            );
            ValidationEnabled = false;
            layers.Clear();
            extensions.Remove(VK.EXT_DEBUG_UTILS_EXTENSION_NAME);
            Instance = CreateInstance(extensions, layers, null);
        }

        if (ValidationEnabled)
            _messenger = Instance.CreateDebugUtilsMessengerEXT(messengerInfo, null);

        if (Glfw.CreateWindowSurface(Instance.VkHandle, window, out var surfaceHandle) != (int)VkResult.Success)
            throw new InvalidOperationException("Failed to create a Vulkan surface for the window");
        Surface = new VkSurfaceKHR((nint)surfaceHandle);

        (PhysicalDevice, QueueFamily) = SelectPhysicalDevice(Instance, Surface);
        Gpu = ReadGpuInfo(PhysicalDevice);

        var deviceExtensions = new HashSet<string>();
        VulkanHelpers.AddSwapchainExtensions(deviceExtensions);
        // VK_KHR_portability_subset on MoltenVK.
        VulkanHelpers.AddMandatoryIfSupportedDeviceExtensions(deviceExtensions, PhysicalDevice);

        // Both features are mandatory for any Vulkan 1.3 device, which SelectPhysicalDevice requires.
        var vulkan13Features = new VkPhysicalDeviceVulkan13Features { DynamicRendering = true, Synchronization2 = true };
        var priority = 1.0f;
        Device = PhysicalDevice.CreateDevice(
            new DeviceEx.CreateInfo
            {
                Extensions = deviceExtensions,
                QueueCreateInfos =
                [
                    new VkDeviceQueueCreateInfo
                    {
                        QueueFamilyIndex = QueueFamily,
                        QueueCount = 1,
                        QueuePriorities = &priority,
                    },
                ],
                Next = &vulkan13Features,
            }
        );
        Queue = Device.GetQueue(QueueFamily, 0);

        _log.Info(
            $"GPU {Gpu.DeviceName} ({Gpu.DeviceType}), Vulkan {Gpu.ApiVersion}, driver {Gpu.DriverName} {Gpu.DriverInfo}, validation {(ValidationEnabled ? "on" : "off")}"
        );
    }

    public Instance Instance { get; }

    public VkSurfaceKHR Surface { get; }

    public PhysicalDevice PhysicalDevice { get; }

    public DeviceEx Device { get; }

    public Queue Queue { get; }

    public int QueueFamily { get; }

    public GpuInfo Gpu { get; }

    public bool ValidationEnabled { get; private set; }

    public static int ValidationErrorCount => Volatile.Read(ref _validationErrors);

    public static int ValidationWarningCount => Volatile.Read(ref _validationWarnings);

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        Device.WaitIdle();
        Device.Dispose();
        Instance.DestroySurfaceKHR(Surface, null);
        if (!_messenger.IsNull())
            Instance.DestroyDebugUtilsMessengerEXT(_messenger, null);
        Instance.Dispose();
    }

    private static Instance CreateInstance(HashSet<string> extensions, HashSet<string> layers, void* next) =>
        Vulkan.CreateInstance(
            new Instance.CreateInfo
            {
                AppInfo = new VkApplicationInfo { ApiVersion = REQUIRED_API_VERSION },
                Flags = VulkanHelpers.GetPlatformRequiredInstanceCreateFlags(),
                EnabledExtensions = extensions,
                EnabledLayers = layers,
                // The messenger create info is chained so instance creation and destruction are validated too.
                Next = next,
            }
        );

    private static (PhysicalDevice Device, int QueueFamily) SelectPhysicalDevice(Instance instance, VkSurfaceKHR surface)
    {
        PhysicalDevice? best = null;
        var bestFamily = -1;
        var bestScore = -1;

        foreach (var candidate in instance.PhysicalDevices)
        {
            var properties = candidate.GetProperties();
            if (properties.ApiVersion < REQUIRED_API_VERSION)
                continue;
            if (!candidate.SupportsExtension(VK.KHR_SWAPCHAIN_EXTENSION_NAME))
                continue;

            // One queue draws and presents (samples/Demo/DemoVulkan.cs).
            // Setup path, runs once per device: a small array beats stackalloc in a loop (CA2014).
            var families = new VkQueueFamilyProperties[candidate.GetQueueFamilyProperties_Count()];
            candidate.GetQueueFamilyProperties_Write(families);
            var family = -1;
            for (var i = 0; i < families.Length && family < 0; i++)
            {
                if ((families[i].QueueFlags & VkQueueFlags.GraphicsBit) != 0 && candidate.GetSurfaceSupportKHR(i, surface))
                    family = i;
            }

            if (family < 0)
                continue;

            var score = properties.DeviceType switch
            {
                VkPhysicalDeviceType.DiscreteGpu => 2,
                VkPhysicalDeviceType.IntegratedGpu => 1,
                _ => 0,
            };
            if (score > bestScore)
                (best, bestFamily, bestScore) = (candidate, family, score);
        }

        return best is null
            ? throw new InvalidOperationException(
                "No Vulkan 1.3 device with swapchain support and a graphics+present queue was found"
            )
            : (best, bestFamily);
    }

    private static GpuInfo ReadGpuInfo(PhysicalDevice physicalDevice)
    {
        var driver = new VkPhysicalDeviceDriverProperties();
        var properties2 = new VkPhysicalDeviceProperties2 { Next = &driver };
        physicalDevice.GetProperties2(ref properties2);
        var properties = properties2.Properties;

        return new GpuInfo(
            FixedUtf8(properties.DeviceName),
            properties.DeviceType.ToString(),
            FormatVersion(properties.ApiVersion),
            FixedUtf8(driver.DriverName),
            FixedUtf8(driver.DriverInfo),
            properties.VendorID,
            properties.DeviceID
        );
    }

    private static string FixedUtf8(byte* text) => Encoding.UTF8.GetString(Utf8.GetNullTerminatedSpan(text));

    internal static string FormatVersion(int version) =>
        $"{(version >> 22) & 0x7F}.{(version >> 12) & 0x3FF}.{version & 0xFFF}";

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static Bool32 OnDebugMessage(
        VkDebugUtilsMessageSeverityFlagsEXT severity,
        VkDebugUtilsMessageTypeFlagsEXT types,
        VkDebugUtilsMessengerCallbackDataEXT* callbackData,
        void* userData
    )
    {
        try
        {
            var message = Utf8.GetString(callbackData->Message);
            if ((severity & VkDebugUtilsMessageSeverityFlagsEXT.ErrorBitEXT) != 0)
            {
                Interlocked.Increment(ref _validationErrors);
                _log.Error(message);
            }
            else
            {
                Interlocked.Increment(ref _validationWarnings);
                _log.Warning(message);
            }
        }
#pragma warning disable CA1031 // An exception must never unwind into the Vulkan loader.
        catch
        {
        }
#pragma warning restore CA1031

        return false;
    }
}
