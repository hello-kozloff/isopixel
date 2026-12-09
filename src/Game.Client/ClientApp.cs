using System.Diagnostics;
using System.Globalization;
using System.Text;
using Brutal.GlfwApi;
using Brutal.ImGuiApi;
using Brutal.Numerics;
using Game.Core.Imaging;
using Game.Core.Iso;
using Game.Render;

namespace Game.Client;

internal static class ClientApp
{
    /// <summary>
    /// Time excluded from steady-state allocation counts: startup, font atlas upload and JIT tier-up.
    /// Time-based because tier-up allocations scale with wall time, not frame count (seen with IMMEDIATE present).
    /// </summary>
    private const string LOGO_SPRITE = "brutal_logo";
    private static readonly TimeSpan _splashDuration = TimeSpan.FromSeconds(2.5);
    private const int ATLAS_PAGE_SIZE = 2048;
    private const int ATLAS_PAGES = 4;
    private const int DEFAULT_SCENE_SIZE = 256;
    private const int MIN_SPRITE_CAPACITY = 65536;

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
        using var platform = new ImGuiPlatform(window, options.StockImGuiPlatform);

        // Declared before the renderer: the atlas texture must outlive the frames that sample it.
        using var texture = new TextureArray(context, ATLAS_PAGE_SIZE, ATLAS_PAGES);
        var atlas = LoadTestAtlas(texture);
        var sceneSize = options.StressSprites > 0 ? (int)Math.Ceiling(Math.Sqrt(options.StressSprites / (double)options.Stack)) : DEFAULT_SCENE_SIZE;
        var spriteCapacity = Math.Max(MIN_SPRITE_CAPACITY, sceneSize * sceneSize * (options.Stack + 1) + 1024);
        using var renderer = new FrameRenderer(context, texture, window.FramebufferSize, options.PresentMode, spriteCapacity);

        var scene = new TestScene(atlas, sceneSize, options.Stack);
        var camera = new IsoCamera();
        var (centerX, centerY) = IsoProjection.ToScreen(sceneSize * 0.5f, sceneSize * 0.5f, 0);
        camera.CenterX = centerX;
        camera.CenterY = centerY;
        camera.SetZoom(options.Zoom > 0 ? options.Zoom : (int)Math.Round(window.ContentScale.X));
        var controller = new CameraController(window);
        var logoRegion = atlas.Get(LOGO_SPRITE);
        // Smoke runs measure the world, so they skip the splash.
        var splash = options.Splash && options.SmokeFrames == 0;
        var defaultClear = renderer.ClearColor;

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
            var period = Stopwatch.GetElapsedTime(lastFrameStart, frameStart).TotalMilliseconds;

            if (!renderer.BeginFrame(window.FramebufferSize))
                continue;

            var framebuffer = window.FramebufferSize;
            var splashing = splash && Stopwatch.GetElapsedTime(runStart) < _splashDuration;
            if (splashing)
            {
                DrawSplash(renderer, logoRegion, framebuffer, out var splashView);
                platform.NewFrame();
                ImGui.NewFrame();
                ImGui.Render();
                renderer.EndFrame(ImGui.GetDrawData(), splashView);
                lastFrameStart = frameStart;
                continue;
            }

            if (splash)
            {
                splash = false;
                renderer.ClearColor = defaultClear;
                runStart = Stopwatch.GetTimestamp(); // Warmup and the person's animation start with the world, not the splash.
            }

            var sceneStart = Stopwatch.GetTimestamp();
            var deltaSeconds = (float)Math.Min(period, 100.0) / 1000f;
            controller.Update(camera, deltaSeconds);
            var (originX, originY) = camera.SnappedOrigin(framebuffer.X, framebuffer.Y);
            var view = new SceneView(originX, originY, camera.Zoom);
            var instances = renderer.Sprites.Begin(renderer.FrameSlot);
            var seconds = Stopwatch.GetElapsedTime(runStart).TotalSeconds;
            var written = scene.Build(instances, view, framebuffer.X, framebuffer.Y, seconds, options.StressSprites == 0, out var total);
            renderer.Sprites.SetCount(written);
            stats.SpritesDrawn = written;
            stats.SpritesTotal = total;
            var sceneMs = Stopwatch.GetElapsedTime(sceneStart).TotalMilliseconds;

            var platformStart = Stopwatch.GetTimestamp();
            platform.NewFrame();
            var platformMs = Stopwatch.GetElapsedTime(platformStart).TotalMilliseconds;

            var uiStart = Stopwatch.GetTimestamp();
            ImGui.NewFrame();
            // Recycle the scratch memory of interpolated ImGui strings once per frame (samples/Hello/HelloImGui.cs).
            ImString.SharedStorage.Reset();
            overlay.Draw(stats, renderer, camera, window.Size, window.FramebufferSize, window.ContentScale);
            ImGui.Render();
            var uiMs = Stopwatch.GetElapsedTime(uiStart).TotalMilliseconds;
            renderer.EndFrame(ImGui.GetDrawData(), view);
            var allocated = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;
            lastFrameStart = frameStart;
            frames++;
            var steady = Stopwatch.GetElapsedTime(runStart, frameStart) > _warmup;
            stats.Record(frames, period, platformMs, uiMs, sceneMs, renderer.LastTimings, allocated, steady);

            if (options.SmokeFrames > 0)
                DriveSmokeRun(options, window, frames);
        }

        if (options.SmokeFrames > 0)
            Console.WriteLine(BuildReport(context, renderer, stats, frames));

        return VulkanContext.ValidationErrorCount == 0 ? 0 : 1;
    }

    private static SpriteAtlas LoadTestAtlas(TextureArray texture)
    {
        var atlas = new SpriteAtlas(texture);
        // BRUTAL license 2.2: the official logo, unaltered except for scaling (4096x896 shrunk 4x to fit a page).
        var logo = PngReader.Decode(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "assets", "brand", "LOGO_BRUTAL_WHT.png")));
        atlas.Add(LOGO_SPRITE, ImageScaling.BoxDownscale(logo, 4));
        var directory = Path.Combine(AppContext.BaseDirectory, "assets", "test");
        foreach (var path in Directory.GetFiles(directory, "*.png").Order(StringComparer.Ordinal))
            atlas.Add(Path.GetFileNameWithoutExtension(path), PngReader.Decode(File.ReadAllBytes(path)));
        return atlas;
    }

    /// <summary>The logo centered on black at the largest integer zoom that keeps it within 60% of the width.</summary>
    private static void DrawSplash(FrameRenderer renderer, in SpriteRegion logo, int2 framebuffer, out SceneView view)
    {
        renderer.ClearColor = new float4(0f, 0f, 0f, 1f);
        var zoom = Math.Max(1, (int)(framebuffer.X * 0.6f / logo.Width));
        var instances = renderer.Sprites.Begin(renderer.FrameSlot);
        instances[0] = new SpriteInstance
        {
            X = (framebuffer.X / (float)zoom - logo.Width) * 0.5f,
            Y = (framebuffer.Y / (float)zoom - logo.Height) * 0.5f,
            Width = logo.Width,
            Height = logo.Height,
            U0 = logo.U0,
            V0 = logo.V0,
            U1 = logo.U1,
            V1 = logo.V1,
            Layer = logo.Page,
            Depth = 1f,
            Tint = SpriteInstance.WHITE,
        };
        renderer.Sprites.SetCount(1);
        view = new SceneView(0f, 0f, zoom);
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
        report.AppendLine(c, $"sprites: {stats.SpritesDrawn} drawn of {stats.SpritesTotal} in scene, dropped {renderer.Sprites.Dropped}, capacity {renderer.Sprites.Capacity}, scene build ms avg {stats.SceneMs.Average():F3} p99 {stats.SceneMs.Percentile(0.99f):F3}");
        report.AppendLine(c, $"  platform ms: avg {stats.PlatformMs.Average():F3} p99 {stats.PlatformMs.Percentile(0.99f):F3}, ui build ms: avg {stats.UiMs.Average():F3} p99 {stats.UiMs.Percentile(0.99f):F3}, record ms: avg {stats.RecordMs.Average():F3} p99 {stats.RecordMs.Percentile(0.99f):F3}");
        report.AppendLine(c, $"submit ms: avg {stats.SubmitMs.Average():F3} p99 {stats.SubmitMs.Percentile(0.99f):F3}");
        report.AppendLine(c, $"fence wait ms avg {stats.FenceWaitMs.Average():F3}, acquire ms avg {stats.AcquireMs.Average():F3} p99 {stats.AcquireMs.Percentile(0.99f):F3}, present ms avg {stats.PresentMs.Average():F3}");
        report.AppendLine(c, $"steady-state allocations: {stats.SteadyAllocatedBytes} B over {stats.SteadyFrames} frames, {stats.SteadyFramesWithAllocations} frames allocated (first: {string.Join(' ', stats.AllocatingFrames)})");
        report.AppendLine(c, $"gc collections: gen0 {GC.CollectionCount(0)} gen1 {GC.CollectionCount(1)} gen2 {GC.CollectionCount(2)}");
        return report.ToString();
    }
}
