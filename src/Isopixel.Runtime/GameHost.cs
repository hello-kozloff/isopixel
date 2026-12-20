using System.Diagnostics;
using System.Globalization;
using System.Text;
using Brutal.GlfwApi;
using Brutal.ImGuiApi;
using Brutal.Logging;
using Brutal.Numerics;
using Brutal.VulkanApi;
using Isopixel.Core.Imaging;
using Isopixel.Core.Iso;
using Isopixel.Core.Timing;
using Isopixel.Render;
using Isopixel.Runtime.Input;
using Isopixel.Runtime.Probe;
using Isopixel.Sim;
using Microsoft.Extensions.Logging;

namespace Isopixel.Runtime;

/// <summary>
/// Runs an &lt;see cref="IGame"/&gt;: GLFW, the Vulkan loader, ImGui, the window, Vulkan, the renderer, the BRUTAL logo splash
/// (licence 2.2) and the frame loop with pacing, streaming, statistics, captures and the smoke report.
/// </summary>
public static class GameHost
{
    private const string LOGO_SPRITE = "brutal_logo";
    private static readonly TimeSpan _splashDuration = TimeSpan.FromSeconds(2.5);

    /// <summary>
    /// Time excluded from steady-state allocation counts: startup, font atlas upload and JIT tier-up.
    /// Time-based because tier-up allocations scale with wall time, not frame count (seen with IMMEDIATE present).
    /// </summary>
    private static readonly TimeSpan _warmup = TimeSpan.FromSeconds(2);

    /// <summary>Runs &lt;paramref name="game"/&gt; until its window closes and disposes it. Returns 0, or 1 when validation reported errors.</summary>
    public static int Run(IGame game, HostOptions options)
    {
        ArgumentNullException.ThrowIfNull(game);
        ArgumentNullException.ThrowIfNull(options);

        // Before the logger takes the console writers: the probe's log command reads everything printed from here on.
        ProbeLog? probeLog = null;
        if (options.ProbePort > 0)
        {
            probeLog = new ProbeLog();
            probeLog.Install();
        }

        LogSystem.Initialize(builder =>
        {
            builder.SetMinimumLevel(LogLevel.Information);
            builder.AddConsole();
        });

        if (!Glfw.Init())
        {
            var errorCode = Glfw.GetError(out var errorMessage);
            throw new InvalidOperationException($"Failed to initialize GLFW: {errorCode}, {errorMessage}");
        }

        // GLFW can't find BRUTAL's Vulkan loader by itself; touching Vulkan first loads it (samples/Demo/DemoVulkan.cs).
        _ = Vulkan.GetInstanceProcAddr;

        var imguiContext = ImGui.CreateContext();
        try
        {
            return RunLoop(game, options, probeLog);
        }
        finally
        {
            ImGui.DestroyContext(imguiContext);
            Glfw.Terminate();
        }
    }

    private static int RunLoop(IGame game, HostOptions options, ProbeLog? probeLog)
    {
        var setup = game.Configure(options);
        var probeRegistry = new ProbeRegistry();
        // Disposed before GLFW terminates: its connection threads call glfwPostEmptyEvent.
        using var probe = probeLog is null ? null : StartProbe(options.ProbePort, probeRegistry, probeLog);
        Glfw.WindowHint(GlfwWindowHint.ClientApi, Glfw.Constants.GLFW_NO_API);

        // Declared first so it is disposed last, after everything that renders to its surface.
        using var window = Glfw.CreateWindow(new GlfwWindow.CreateInfo { Title = options.Title, Size = options.WindowSize });
        IKeySource keys = new GlfwKeySource(window);
        if (probe is not null)
            keys = probe.WrapKeys(keys);
        var input = new InputMap(keys, options.Automation);
        window.OnScroll += (_, offset) => input.AddScroll((float)offset.Y);
        // Quit is an event (also during the splash and in automation runs), matched against the host.quit binding.
        // In an interactive world it opens the confirmation; a key pressed while typing belongs to the text field.
        var quit = new QuitDialog();
        probeRegistry.Expose("quitDialog", quit);
        window.OnKey += (handle, key, _, action, _) =>
        {
            if (action != GlfwKeyAction.Press || !input.IsBound(InputMap.QUIT, (int)key) || (quit.Enabled && ImGui.GetIO().WantTextInput))
                return;
            quit.Press();
            if (quit.Confirmed)
                handle.ShouldClose = true;
        };

        ImGui.GetIO().IniFilename = null;

        using var context = new VulkanContext(window, options.Validation);
        using var platform = new ImGuiPlatform(window, options.StockImGuiPlatform);

        // Declared before the renderer: the atlas texture must outlive the frames that sample it.
        using var texture = new TextureArray(context, setup.AtlasPageSize, setup.AtlasPages);
        var masks = new SpriteMasks(setup.AtlasPageSize);
        var atlas = new SpriteAtlas(texture);
        // BRUTAL license 2.2: the official logo, unaltered except for scaling (4096x896 shrunk 4x to fit a page).
        // Added first, so the game's sprites always follow it in the same pages.
        var logo = PngReader.Decode(File.ReadAllBytes(GameContext.ContentPath(Path.Combine("brand", "LOGO_BRUTAL_WHT.png"))));
        atlas.Add(LOGO_SPRITE, ImageScaling.BoxDownscale(logo, 4));
        using var renderer = new FrameRenderer(context, texture, window.FramebufferSize, options.PresentMode, setup.SpriteCapacity);

        var stats = new FrameStats();
        var worldStats = new WorldStats();
        var camera = new IsoCamera();
        var host = new GameContext(options, window, input, context, renderer, atlas, masks, camera, stats, worldStats, probeRegistry);
        try
        {
            probe?.Attach(host);
            game.Load(host);
            Loop(game, host, platform, probe, quit);
            if (options.SmokeFrames > 0)
                Console.WriteLine(BuildReport(context, renderer, stats, worldStats, host.Frames));
            game.WriteReport(Console.Out);
        }
        finally
        {
            // Before the renderer: the game's GPU objects (model renderers) go first.
            game.Dispose();
        }

        return VulkanContext.ValidationErrorCount == 0 ? 0 : 1;
    }

    private static ProbeHost StartProbe(int port, ProbeRegistry registry, ProbeLog log)
    {
        try
        {
            return new ProbeHost(port, registry, log);
        }
        catch (System.Net.Sockets.SocketException e)
        {
            throw new InvalidOperationException($"probe: cannot listen on 127.0.0.1:{port} ({e.SocketErrorCode}); another game with --probe is running? Use --probe-port N", e);
        }
    }

    private static void Loop(IGame game, GameContext host, ImGuiPlatform platform, ProbeHost? probe, QuitDialog quit)
    {
        var options = host.Options;
        var window = host.Window;
        var renderer = host.Renderer;
        var stats = host.FrameStats;
        var camera = host.Camera;
        var logoRegion = host.Atlas.Get(LOGO_SPRITE);
        // Smoke runs measure the world, so they skip the splash.
        var splash = !options.NoSplash && options.SmokeFrames == 0;
        var defaultClear = renderer.ClearColor;
        var overlay = new DebugOverlay(host.Vulkan.Gpu, host.Vulkan.ValidationEnabled);
        var pacer = new FramePacer();
        string? auditLine = null;
        var frames = 0;
        var runStart = Stopwatch.GetTimestamp();
        var lastFrameStart = runStart;

        while (!window.ShouldClose)
        {
            Glfw.PollEvents();
            // Probe calls run here, between frames, on the main thread: before the game reads input and updates.
            probe?.Pump(frames);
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
                runStart = Stopwatch.GetTimestamp(); // Warmup and the game's clock start with the world, not the splash.
            }

            quit.Enabled = !options.Automation && options.SmokeFrames == 0;
            var sceneStart = Stopwatch.GetTimestamp();
            var paced = pacer.Step(period / 1000.0);
            var deltaSeconds = options.FixedStep ? 1f / 120f : (float)Math.Min(paced, 0.1);
            if (probe is not null)
                deltaSeconds = probe.Apply(deltaSeconds);
            var auditFrame = options.CapturePath is not null && frames + 1 == options.CaptureFrame;
            var frame = new GameFrame(frames, deltaSeconds, period, framebuffer, window.ContentScale, runStart, auditFrame);
            host.Input.Update();
            probe?.AfterInputRead();
            game.Update(frame);

            // Read every frame: a start menu registers its world after the loop has begun.
            var streamer = host.Streamer;
            if (streamer is not null)
            {
                // The game's view of this frame: SnappedOrigin is pure, so this is the origin the game builds the scene at.
                var (originX, originY) = camera.SnappedOrigin(framebuffer.X, framebuffer.Y);
                streamer.Update(originX, originY, framebuffer.X / (float)camera.Zoom, framebuffer.Y / (float)camera.Zoom);
            }

            if (options.CaptureDir is not null && frames % options.CaptureEvery == 0)
                renderer.RequestCapture();
            var output = new SceneOutput(renderer.Sprites.Begin(renderer.FrameSlot));
            game.BuildScene(frame, ref output);
            if (output.AuditLine is not null)
            {
                renderer.RequestCapture();
                auditLine = output.AuditLine;
            }

            renderer.Sprites.SetCount(output.Count);
            if (output.HasSight)
                renderer.Sprites.SetSight(renderer.FrameSlot, output.Sight);
            else
                renderer.Sprites.ClearSight();
            stats.SpritesDrawn = output.Count;
            stats.SpritesTotal = output.Total;
            var sceneMs = Stopwatch.GetElapsedTime(sceneStart).TotalMilliseconds;

            var platformStart = Stopwatch.GetTimestamp();
            platform.NewFrame();
            var platformMs = Stopwatch.GetElapsedTime(platformStart).TotalMilliseconds;

            var uiStart = Stopwatch.GetTimestamp();
            ImGui.NewFrame();
            // Recycle the scratch memory of interpolated ImGui strings once per frame (samples/Hello/HelloImGui.cs).
            ImString.SharedStorage.Reset();
            if (game.ShowOverlay)
                overlay.Draw(stats, host.WorldStats, streamer is not null, renderer, camera, window.Size, window.FramebufferSize, window.ContentScale);
            game.DrawTools(frame);
            quit.Draw();
            if (quit.Confirmed)
                window.ShouldClose = true;
            ImGui.Render();
            var uiMs = Stopwatch.GetElapsedTime(uiStart).TotalMilliseconds;
            var probeCapture = probe is not null && renderer.CaptureRequested; // a probe screenshot copies the frame and allocates
            renderer.EndFrame(ImGui.GetDrawData(), output.View);
            var allocated = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;
            lastFrameStart = frameStart;
            frames++;
            host.Frames = frames;
            var steady = Stopwatch.GetElapsedTime(runStart, frameStart) > _warmup && auditLine is null && !probeCapture; // capture frames copy and allocate
            stats.Record(frames, period, platformMs, uiMs, sceneMs, renderer.LastTimings, allocated, steady);

            if (options.SmokeFrames > 0)
                DriveSmokeRun(options, window, frames);
            if (options.CaptureDir is not null && auditLine is null && renderer.TakeCapture() is { } frameImage)
            {
                Directory.CreateDirectory(options.CaptureDir);
                File.WriteAllBytes(Path.Combine(options.CaptureDir, string.Create(CultureInfo.InvariantCulture, $"frame_{frames:D5}.png")), PngWriter.Encode(frameImage));
                host.Captures++;
            }

            if (auditLine is not null && renderer.TakeCapture() is { } image)
            {
                File.WriteAllBytes(options.CapturePath!, PngWriter.Encode(image));
                Console.WriteLine(auditLine);
                Console.WriteLine($"capture: {options.CapturePath} {image.Width}x{image.Height} frame {frames}");
                window.ShouldClose = true;
            }
        }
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

    private static void DriveSmokeRun(HostOptions options, GlfwWindow window, int frames)
    {
        if (options.SmokeResize && frames == options.SmokeFrames / 2)
            window.Size = new int2(1280, 720);
        if (frames >= options.SmokeFrames)
            window.ShouldClose = true;
    }

    private static string BuildReport(VulkanContext context, FrameRenderer renderer, FrameStats stats, WorldStats worldStats, int frames)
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
        if (worldStats is { LoadedChunks: > 0 })
        {
            report.AppendLine(c, $"world: {worldStats.LoadedChunks} chunks loaded, {worldStats.GeneratedChunks} generated, {worldStats.EvictedChunks} evicted, generate ms/batch avg {worldStats.GenerateMs.Average():F3} max {worldStats.GenerateMs.Max():F3}");
            report.AppendLine(c, $"entities: {worldStats.Entities}, tick ms avg {worldStats.TickMs.Average():F3} p99 {worldStats.TickMs.Percentile(0.99f):F3} max {worldStats.TickMs.Max():F3} ({EntitySimulation.TICK_RATE} Hz, budget {1000f / EntitySimulation.TICK_RATE:F0} ms)");
            report.AppendLine(c, $"  collect ms avg {worldStats.CollectMs.Average():F3} max {worldStats.CollectMs.Max():F3}, visibility ms avg {worldStats.VisibilityMs.Average():F3} max {worldStats.VisibilityMs.Max():F3}");
            report.AppendLine(c, $"  vision recomputes: {worldStats.VisionRecomputes} over the run, ms avg {worldStats.VisionMs.Average():F3} p50 {worldStats.VisionMs.Percentile(0.5f):F3} max {worldStats.VisionMs.Max():F3}, sight window ms avg {worldStats.SightMs.Average():F3} p50 {worldStats.SightMs.Percentile(0.5f):F3} max {worldStats.SightMs.Max():F3}");
            report.AppendLine(c, $"  structure relabels: {worldStats.RelabelMs.Count} in window, ms avg {worldStats.RelabelMs.Average():F3} max {worldStats.RelabelMs.Max():F3}");
            report.AppendLine(c, $"  meshes: {worldStats.MeshCount} cached, {worldStats.MeshBytes / 1024} KiB, rebuilds {worldStats.TotalRebuilds} total, edits {worldStats.Edits}");
        }

        report.AppendLine(c, $"  platform ms: avg {stats.PlatformMs.Average():F3} p99 {stats.PlatformMs.Percentile(0.99f):F3}, ui build ms: avg {stats.UiMs.Average():F3} p99 {stats.UiMs.Percentile(0.99f):F3}, record ms: avg {stats.RecordMs.Average():F3} p99 {stats.RecordMs.Percentile(0.99f):F3}");
        report.AppendLine(c, $"submit ms: avg {stats.SubmitMs.Average():F3} p99 {stats.SubmitMs.Percentile(0.99f):F3}");
        report.AppendLine(c, $"fence wait ms avg {stats.FenceWaitMs.Average():F3}, acquire ms avg {stats.AcquireMs.Average():F3} p99 {stats.AcquireMs.Percentile(0.99f):F3}, present ms avg {stats.PresentMs.Average():F3}");
        report.AppendLine(c, $"steady-state allocations: {stats.SteadyAllocatedBytes} B over {stats.SteadyFrames} frames, {stats.SteadyFramesWithAllocations} frames allocated (first: {string.Join(' ', stats.AllocatingFrames)})");
        report.AppendLine(c, $"gc collections: gen0 {GC.CollectionCount(0)} gen1 {GC.CollectionCount(1)} gen2 {GC.CollectionCount(2)}");
        return report.ToString();
    }
}
