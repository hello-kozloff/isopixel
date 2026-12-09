using System.Diagnostics;
using System.Globalization;
using System.Text;
using Brutal.GlfwApi;
using Brutal.ImGuiApi;
using Brutal.ImGuiApi.Backends;
using Brutal.Numerics;
using Game.Render;

namespace Game.Client;

internal static class ClientApp
{
    /// <summary>
    /// Time excluded from steady-state allocation counts: startup, font atlas upload and JIT tier-up.
    /// Time-based because tier-up allocations scale with wall time, not frame count (seen with IMMEDIATE present).
    /// </summary>
    private static readonly TimeSpan _warmup = TimeSpan.FromSeconds(2);

    public static int Run(ClientOptions options)
    {
        Glfw.WindowHint(GlfwWindowHint.ClientApi, Glfw.Constants.GLFW_NO_API);

        // Declared first so it is disposed last, after everything that renders to its surface.
        using var window = Glfw.CreateWindow(new GlfwWindow.CreateInfo { Title = "Isopixel", Size = new int2(1600, 900) });
        window.OnKey += static (handle, key, _, _, _) =>
        {
            if (key == GlfwKey.Escape)
                handle.ShouldClose = true;
        };

        ImGui.GetIO().IniFilename = null;

        using var context = new VulkanContext(window, options.Validation);
        using var glfwBackend = new GlfwBackend(window, GlfwBackend.ClientApi.Vulkan);
        using var renderer = new FrameRenderer(context, window.FramebufferSize, options.PresentMode);

        var overlay = new DebugOverlay(context.Gpu, context.ValidationEnabled);
        var stats = new FrameStats();
        var frames = 0;
        var runStart = Stopwatch.GetTimestamp();
        var lastFrameStart = runStart;

        while (!window.ShouldClose)
        {
            Glfw.PollEvents();
            if (window.IsIconified)
            {
                Glfw.WaitEvents();
                continue;
            }

            var frameStart = Stopwatch.GetTimestamp();
            var allocatedBefore = GC.GetAllocatedBytesForCurrentThread();

            if (!renderer.BeginFrame(window.FramebufferSize))
                continue;

            var platformStart = Stopwatch.GetTimestamp();
            glfwBackend.NewFrame();
            var platformMs = Stopwatch.GetElapsedTime(platformStart).TotalMilliseconds;

            var uiStart = Stopwatch.GetTimestamp();
            ImGui.NewFrame();
            // Recycle the scratch memory of interpolated ImGui strings once per frame (samples/Hello/HelloImGui.cs).
            ImString.SharedStorage.Reset();

            overlay.Draw(stats, renderer, window.Size, window.FramebufferSize, window.ContentScale);

            ImGui.Render();
            var uiMs = Stopwatch.GetElapsedTime(uiStart).TotalMilliseconds;
            renderer.EndFrame(ImGui.GetDrawData());

            var allocated = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;
            var period = Stopwatch.GetElapsedTime(lastFrameStart, frameStart).TotalMilliseconds;
            lastFrameStart = frameStart;
            frames++;
            var steady = Stopwatch.GetElapsedTime(runStart, frameStart) > _warmup;
            stats.Record(frames, period, platformMs, uiMs, renderer.LastTimings, allocated, steady);

            if (options.SmokeFrames > 0)
                DriveSmokeRun(options, window, frames);
        }

        if (options.SmokeFrames > 0)
            Console.WriteLine(BuildReport(context, renderer, stats, frames));

        return VulkanContext.ValidationErrorCount == 0 ? 0 : 1;
    }

    private static void DriveSmokeRun(ClientOptions options, GlfwWindow window, int frames)
    {
        if (options.SmokeResize && frames == options.SmokeFrames / 2)
            window.Size = new int2(1280, 720);
        if (frames >= options.SmokeFrames)
            window.ShouldClose = true;
    }

    private static string BuildReport(VulkanContext context, FrameRenderer renderer, FrameStats stats, int frames)
    {
        var gpu = context.Gpu;
        var report = new StringBuilder();
        var c = CultureInfo.InvariantCulture;
        report.AppendLine("== isopixel smoke report ==");
        report.AppendLine(c, $"gpu: {gpu.DeviceName} ({gpu.DeviceType}) vendor 0x{gpu.VendorId:x} device 0x{gpu.DeviceId:x}");
        report.AppendLine(c, $"vulkan: {gpu.ApiVersion}, driver: {gpu.DriverName} {gpu.DriverInfo}");
        report.AppendLine(c, $"validation: {(context.ValidationEnabled ? "on" : "off")}, errors {VulkanContext.ValidationErrorCount}, warnings {VulkanContext.ValidationWarningCount}");
        var swapchain = renderer.Swapchain;
        report.AppendLine(c, $"swapchain: {swapchain.Extent.Width}x{swapchain.Extent.Height}, {swapchain.ImageCount} images, {swapchain.Format}, {SurfaceSelection.PresentModeName(swapchain.PresentMode)}, rebuilds {renderer.SwapchainRebuildCount}");
        report.AppendLine(c, $"frames: {frames} (stats over last {stats.PeriodMs.Count})");
        report.AppendLine(c, $"period ms: avg {stats.PeriodMs.Average():F3} p99 {stats.PeriodMs.Percentile(0.99f):F3} max {stats.PeriodMs.Max():F3}");
        report.AppendLine(c, $"cpu work ms: avg {stats.CpuWorkMs.Average():F3} p99 {stats.CpuWorkMs.Percentile(0.99f):F3} max {stats.CpuWorkMs.Max():F3}");
        report.AppendLine(c, $"  platform ms: avg {stats.PlatformMs.Average():F3} p99 {stats.PlatformMs.Percentile(0.99f):F3}, ui build ms: avg {stats.UiMs.Average():F3} p99 {stats.UiMs.Percentile(0.99f):F3}, record ms: avg {stats.RecordMs.Average():F3} p99 {stats.RecordMs.Percentile(0.99f):F3}");
        report.AppendLine(c, $"submit ms: avg {stats.SubmitMs.Average():F3} p99 {stats.SubmitMs.Percentile(0.99f):F3}");
        report.AppendLine(c, $"fence wait ms avg {stats.FenceWaitMs.Average():F3}, acquire ms avg {stats.AcquireMs.Average():F3} p99 {stats.AcquireMs.Percentile(0.99f):F3}, present ms avg {stats.PresentMs.Average():F3}");
        report.AppendLine(c, $"steady-state allocations: {stats.SteadyAllocatedBytes} B over {stats.SteadyFrames} frames, {stats.SteadyFramesWithAllocations} frames allocated (first: {string.Join(' ', stats.AllocatingFrames)})");
        report.AppendLine(c, $"gc collections: gen0 {GC.CollectionCount(0)} gen1 {GC.CollectionCount(1)} gen2 {GC.CollectionCount(2)}");
        return report.ToString();
    }
}
