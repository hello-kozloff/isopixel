using System.Diagnostics;
using System.Globalization;
using System.Text;
using Brutal.GlfwApi;
using Brutal.ImGuiApi;
using Brutal.Numerics;
using Isopixel.Core;
using Isopixel.Core.Imaging;
using Isopixel.Core.Models;
using Isopixel.Core.Iso;
using Isopixel.Core.Timing;
using Isopixel.Render;
using Isopixel.Sim;
using Isopixel.World;
using Isopixel.Modules.BuildingInteriors;
using Isopixel.Modules.CharacterVisibility;
using Isopixel.Modules.Items;

namespace Sample.Character;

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
    private const int WORLD_SPRITE_CAPACITY = 262144;
    private const int MODEL_CAPACITY = 65536;
    private const float MODEL_PALETTE_FPS = 30f;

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
        var masks = new SpriteMasks(ATLAS_PAGE_SIZE);
        var atlas = LoadTestAtlas(texture, masks);
        var scenario = options.Scenario is null ? null : ViewScenarios.Get(options.Scenario);
        var tuning = new VisibilityTuning();
        var sceneSize = options.StressSprites > 0 ? (int)Math.Ceiling(Math.Sqrt(options.StressSprites / (double)options.Stack)) : DEFAULT_SCENE_SIZE;
        var spriteCapacity = options.StressSprites > 0 ? Math.Max(MIN_SPRITE_CAPACITY, sceneSize * sceneSize * (options.Stack + 1) + 1024) : WORLD_SPRITE_CAPACITY;
        using var renderer = new FrameRenderer(context, texture, window.FramebufferSize, options.PresentMode, spriteCapacity);

        var stress = options.StressSprites > 0;
        var scene = new TestScene(atlas, sceneSize, options.Stack);
        var tiles = TileRegistry.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "assets", "defs", "tiles.json")));
        var tileRegions = new SpriteRegion[tiles.Count + 1];
        var westRegions = new SpriteRegion[tiles.Count + 1];
        for (ushort id = 1; id <= tiles.Count; id++)
        {
            if (!tiles.IsDefined(id))
                continue;
            tileRegions[id] = atlas.Get(tiles[id].Sprite);
            if (tiles[id].SpriteWest is { } west)
                westRegions[id] = atlas.Get(west);
        }
        var items = ItemRegistry.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "assets", "defs", "items.json")));
        var itemRegions = new SpriteRegion[items.Count + 1];
        for (ushort id = 1; id <= items.Count; id++)
        {
            if (items.IsDefined(id))
                itemRegions[id] = atlas.Get(items[id].Sprite);
        }

        var generator = new TerrainGenerator(options.Seed, tiles);
        var world = new WorldMap(generator);
        if (options.Town && options.StressSprites == 0)
        {
            if (options is { StartX: 16, StartY: 16 })
                options = options with { StartX = DemoTown.START_X, StartY = DemoTown.START_Y };
            DemoTown.Build(world, generator);
        }

        var meshes = new ChunkMeshCache(tiles, tileRegions, westRegions);
        var worldStats = new WorldStats();
        var streamer = new WorldStreamer(world, meshes, worldStats, !options.KeepChunks, options.Automation);
        // Pools for streaming, filled up front so walking into new ground does not allocate.
        world.Reserve(24);
        meshes.Reserve(24, 2048);
        var animations = AnimationSet.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "assets", "defs", "animations.json")), EntitySimulation.TICK_RATE);
        var animationFrames = new SpriteRegion[animations.Count][];
        for (var clip = 0; clip < animations.Count; clip++)
        {
            var names = animations[clip].Frames;
            animationFrames[clip] = new SpriteRegion[names.Length];
            for (var frame = 0; frame < names.Length; frame++)
                animationFrames[clip][frame] = atlas.Get(names[frame]);
        }

        var store = new EntityStore(Math.Max(1024, options.Entities + 16));
        var sim = SampleSim.Create(world, tiles, animations, store, options.Seed);
        var entitySprites = new EntitySpriteBuilder(store, animations, animationFrames);
        var itemSprites = new ItemSpriteBuilder(store, itemRegions);
        var inventory = new Inventory(items, 12);
        var model = GlbReader.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "assets", "models", "person.glb")));
        var palette = AnimationPalette.Build(model, MODEL_PALETTE_FPS);
        using var modelRenderer = new ModelRenderer(context, model, palette, renderer.Swapchain.Format, FrameRenderer.FRAMES_IN_FLIGHT, MODEL_CAPACITY);
        renderer.Models = modelRenderer;
        var modelBuilder = new ModelInstanceBuilder(store, animations, model, palette);
        var pose = new EntityPose(store.Capacity);
        modelBuilder.Pose = pose;
        // --fly moves the camera itself, so it must not follow the player.
        var playerInput = new PlayerInput(window, options.Automation) { Follow = !options.Fly };
        var player = EntityId.None;
        if (!stress)
        {
            player = SpawnEntities(world, sim, options.Entities, options.Seed, options.Spread, options.StartX, options.StartY, scenario?.Level ?? 0);
            if (scenario is not null && store.IsAlive(player))
            {
                store.Facing[player.Index] = (byte)scenario.Facing;
                store.FaceX[player.Index] = (sbyte)(Facing8.Dx(scenario.Facing) - Facing8.Dy(scenario.Facing) >= 0 ? 1 : -1);
            }

            ItemScatter.Around(sim, items, options.StartX, options.StartY, 30, 3, options.Seed);
        }

        var inventoryControls = new InventoryControls(window, sim, player, inventory, items);

        var dayClock = new DayClock(window, options.Hour, options.DaySeconds, options.Automation);
        var entityLight = new EntityLight(world);
        var driver = new SimulationDriver(sim, player, playerInput, worldStats, tuning, tiles);
        var camera = new IsoCamera();
        var (centerX, centerY) = stress
            ? IsoProjection.ToScreen(sceneSize * 0.5f, sceneSize * 0.5f, 0)
            : IsoProjection.ToScreen(options.StartX + 0.5f, options.StartY + 0.5f, scenario?.Level ?? 0);
        camera.CenterX = centerX;
        // Scenarios start already settled on the player's chest, so frame N does not depend on how the follow converged.
        camera.CenterY = scenario is null && !options.Tour ? centerY : centerY - PlayerOccluder.CHEST_HEIGHT;
        // Default: 1.5 device pixels per art pixel per point of content scale (3 on Retina), close to the player like Project Zomboid.
        camera.SetZoom(options.Zoom > 0 ? options.Zoom : DefaultZoom(window.ContentScale.X));
        var controller = new CameraController(window);
        var editor = new WorldEditor(window, world, tiles, worldStats);
        var logoRegion = atlas.Get(LOGO_SPRITE);
        // Smoke runs measure the world, so they skip the splash.
        var splash = options.Splash && options.SmokeFrames == 0;
        var defaultClear = renderer.ClearColor;

        var overlay = new DebugOverlay(context.Gpu, context.ValidationEnabled);
        var visibilityPanel = new VisibilityPanel(tuning);
        var personMask = masks.Get(animationFrames[0][0]) ?? throw new InvalidOperationException("No mask for the person sprite");
        SpriteInstance[]? auditSprites = null;
        var auditLine = "";
        var stats = new FrameStats();
        var pacer = new FramePacer();
        var tour = options.Tour ? new WaypointWalker(DemoTown.Tour) : null;
        var trace = options.Tour ? new MotionTrace() : null;
        var captureCount = 0;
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
            // Scenarios step a fixed 1/120 s per frame, so frame N shows the same world on every run.
            var paced = pacer.Step(period / 1000.0);
            var deltaSeconds = scenario is not null || tour is not null ? 1f / 120f : (float)Math.Min(paced, 0.1);
            dayClock.Update(deltaSeconds);
            entityLight.Sun = dayClock.Light;
            worldStats.Hour = dayClock.Hour;
            controller.KeyPan = !playerInput.Follow || stress;
            controller.ZoomAtCentre = playerInput.Follow && !stress;
            // Automation runs read no live input: no camera keys or mouse, no editor, no inventory keys, no mouse aim.
            if (!options.Automation)
                controller.Update(camera, deltaSeconds);
            if (options.Walk)
                playerInput.Scripted = WalkStep(Stopwatch.GetElapsedTime(runStart).TotalSeconds);
            if (tour is not null && store.IsAlive(player))
            {
                var (towardX, towardY) = tour.Steer(store.X[player.Index], store.Y[player.Index], deltaSeconds);
                // World (x, y) = (right + down, down - right).
                playerInput.Scripted = ((towardX - towardY) * 0.5f, (towardX + towardY) * 0.5f);
                if (tour.Done)
                    window.ShouldClose = true;
            }
            if (!stress)
            {
                var mouse = options.Automation ? new float2(float.NaN, float.NaN) : ImGui.GetIO().MousePos;
                driver.Advance(deltaSeconds, camera, mouse.X * window.ContentScale.X - framebuffer.X * 0.5f, mouse.Y * window.ContentScale.Y - framebuffer.Y * 0.5f, framebuffer.X, framebuffer.Y);
            }
            if (options.Fly)
                FlyCamera(camera, deltaSeconds);
            var (originX, originY) = camera.SnappedOrigin(framebuffer.X, framebuffer.Y);
            if (trace is not null && store.IsAlive(player))
            {
                var p = player.Index;
                var (psx, psy) = IsoProjection.ToScreen(store.RenderX(p, driver.Alpha), store.RenderY(p, driver.Alpha), store.RenderHeight(p, driver.Alpha));
                trace.Add(originX * camera.Zoom, originY * camera.Zoom, (camera.SnapToPixel(psx) - originX) * camera.Zoom, (camera.SnapToPixel(psy) - originY) * camera.Zoom);
            }

            if (options.CaptureDir is not null && frames % options.CaptureEvery == 0)
                renderer.RequestCapture();
            var view = new SceneView(originX, originY, camera.Zoom);
            var instances = renderer.Sprites.Begin(renderer.FrameSlot);
            var seconds = Stopwatch.GetElapsedTime(runStart).TotalSeconds;
            int written;
            int total;
            if (stress)
            {
                written = scene.Build(instances, view, framebuffer.X, framebuffer.Y, seconds, false, out total);
            }
            else
            {
                var visibleWidth = framebuffer.X / (float)camera.Zoom;
                var visibleHeight = framebuffer.Y / (float)camera.Zoom;
                if (!options.Automation)
                    editor.Update(camera);
                DriveEdits(options, world, worldStats, frames, camera);
                streamer.Update(originX, originY, visibleWidth, visibleHeight);
                meshes.ResetFrameStats();
                var visibilityStart = Stopwatch.GetTimestamp();
                var viewCut = driver.UpdateVisibility(world, deltaSeconds);
                worldStats.VisibilityMs.Add((float)Stopwatch.GetElapsedTime(visibilityStart).TotalMilliseconds);
                const int viewLevel = Chunk.LEVELS - 1; // entities and items are cut per building through the view cut
                var visibility = driver.Visibility;
                worldStats.RoomCells = visibility.Structure.RoomSize(visibility.Room);
                worldStats.CutEdges = visibility.Cutaway.ActiveCount;
                worldStats.ViewLevel = viewCut.Enabled ? viewCut.Level : Chunk.LEVELS - 1;
                worldStats.Collapsed = viewCut.Enabled ? viewCut.CollapsedCount : 0;
                var collectStart = Stopwatch.GetTimestamp();
                written = meshes.Collect(world, instances, originX, originY, visibleWidth, visibleHeight, new ViewCutLevels(viewCut), new CutawayWalls(visibility.Cutaway), out total);
                worldStats.CollectMs.Add((float)Stopwatch.GetElapsedTime(collectStart).TotalMilliseconds);
                int entityTotal;
                if (options.EntitySprites)
                {
                    entitySprites.PixelZoom = camera.Zoom;
                    written += entitySprites.Build(instances[written..], driver.Alpha, originX, originY, visibleWidth, visibleHeight, viewLevel, visibility.Fade.Values, entityLight, out entityTotal);
                }
                else
                {
                    var modelInstances = renderer.Models!.Begin(renderer.FrameSlot);
                    modelBuilder.PixelZoom = camera.Zoom;
                    pose.Step(store, deltaSeconds);
                    var modelCount = modelBuilder.Build(modelInstances, driver.Alpha, originX, originY, visibleWidth, visibleHeight, viewLevel, visibility.Fade.Values, entityLight, out entityTotal);
                    renderer.Models.SetCount(modelCount);
                }

                if (!options.Automation)
                    inventoryControls.Update();
                written += itemSprites.Build(instances[written..], originX, originY, visibleWidth, visibleHeight, viewLevel, visibility.Fade.Values, entityLight, out var itemTotal);
                entityTotal += itemTotal;
                total += entityTotal;
                var (centerWorldX, centerWorldY) = IsoProjection.ToWorld(camera.CenterX, camera.CenterY, 0);
                view = view with { DepthBias = IsoProjection.DepthBiasAround(centerWorldX, centerWorldY), Light = dayClock.Light, Hole = driver.Occluder(), DimBelow = viewCut.Enabled ? viewCut.Level : 0, Cursor = tuning.CursorHole ? AimCursor(playerInput, camera, originX, originY, window.ContentScale) : null };
                worldStats.LoadedChunks = world.ChunkCount;
                worldStats.MeshCount = meshes.MeshCount;
                if (frames % 30 == 0)
                    worldStats.MeshBytes = meshes.InstanceBytes;
                worldStats.RebuildsThisFrame = meshes.Rebuilds;
                worldStats.TotalRebuilds = meshes.TotalRebuilds;
                worldStats.HiddenSprites = meshes.LastHidden;
                if (options.CapturePath is not null && frames + 1 == options.CaptureFrame)
                {
                    renderer.RequestCapture();
                    auditSprites = instances[..Math.Min(written, instances.Length)].ToArray();
                    auditLine = Audit(auditSprites, masks, personMask, sim, player, visibility.Vision, view.Hole, meshes.LastHidden, viewCut, options.Scenario ?? "-");
                }
            }

            renderer.Sprites.SetCount(written);
            if (!stress && driver.Visibility.Sight is { Enabled: true } sight)
                renderer.Sprites.SetSight(renderer.FrameSlot, sight.Mask);
            else
                renderer.Sprites.ClearSight();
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
            overlay.Draw(stats, worldStats, !stress, renderer, camera, window.Size, window.FramebufferSize, window.ContentScale);
            if (!stress)
                visibilityPanel.Draw(camera, framebuffer, window.ContentScale, driver.Visibility);
            if (!stress)
                inventoryControls.Draw();
            ImGui.Render();
            var uiMs = Stopwatch.GetElapsedTime(uiStart).TotalMilliseconds;
            renderer.EndFrame(ImGui.GetDrawData(), view);
            var allocated = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;
            lastFrameStart = frameStart;
            frames++;
            var steady = Stopwatch.GetElapsedTime(runStart, frameStart) > _warmup && auditSprites is null; // capture frames copy and allocate
            stats.Record(frames, period, platformMs, uiMs, sceneMs, renderer.LastTimings, allocated, steady);

            if (options.SmokeFrames > 0)
                DriveSmokeRun(options, window, frames);
            if (options.CaptureDir is not null && auditSprites is null && renderer.TakeCapture() is { } frameImage)
            {
                Directory.CreateDirectory(options.CaptureDir);
                File.WriteAllBytes(Path.Combine(options.CaptureDir, string.Create(CultureInfo.InvariantCulture, $"frame_{frames:D5}.png")), PngWriter.Encode(frameImage));
                captureCount++;
            }

            if (auditSprites is not null && renderer.TakeCapture() is { } image)
            {
                File.WriteAllBytes(options.CapturePath!, PngWriter.Encode(image));
                Console.WriteLine(auditLine);
                Console.WriteLine($"capture: {options.CapturePath} {image.Width}x{image.Height} frame {frames}");
                window.ShouldClose = true;
            }
        }

        if (options.SmokeFrames > 0)
            Console.WriteLine(BuildReport(context, renderer, stats, worldStats, frames));
        if (tour is not null)
        {
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"tour: {(tour.Done ? "done" : "stopped")} at waypoint {tour.Next}, skipped {tour.Skipped.Count} ({string.Join(' ', tour.Skipped)}), {frames} frames, {captureCount} captures, reached at frames {string.Join(' ', tour.Reached)}"));
            Console.WriteLine(trace!.Report(window.FramebufferSize.X, window.FramebufferSize.Y));
        }

        return VulkanContext.ValidationErrorCount == 0 ? 0 : 1;
    }

    /// <summary>
    /// Occlusion metrics of a captured frame (see <see cref="OcclusionAudit"/>): the player's visible share with and without the hole,
    /// the average of probe people standing around the player (0 for a probe the visibility rules would not draw), cut and hidden sprites.
    /// </summary>
    private static string Audit(SpriteInstance[] sprites, SpriteMasks masks, SpriteMask person, EntitySimulation sim, EntityId player, VisionField vision, SeeThroughHole? hole, int hidden, ViewCut viewCut, string name)
    {
        var store = sim.Store;
        if (!store.IsAlive(player))
            return "audit: no player";
        var i = player.Index;
        var level = (int)store.Level[i];
        var target = Silhouette.At(store.X[i], store.Y[i], level + store.Lift[i], level, person);
        var withHole = OcclusionAudit.VisibleFraction(sprites, masks, target, hole);
        var withoutHole = OcclusionAudit.VisibleFraction(sprites, masks, target, null);
        var px = (int)MathF.Floor(store.X[i]);
        var py = (int)MathF.Floor(store.Y[i]);
        var probes = 0;
        var probeSum = 0f;
        for (var dy = -4; dy <= 4; dy += 2)
        {
            for (var dx = -4; dx <= 4; dx += 2)
            {
                var cx = px + dx;
                var cy = py + dy;
                if ((dx == 0 && dy == 0) || !sim.Standable(cx, cy, level) || sim.IsBlocked(cx + 0.5f, cy + 0.5f, level))
                    continue;
                probes++;
                if (EntityFade.Sees(vision, viewCut, cx + 0.5f, cy + 0.5f, level))
                    probeSum += OcclusionAudit.VisibleFraction(sprites, masks, Silhouette.At(cx + 0.5f, cy + 0.5f, level, level, person), hole);
            }
        }

        // Sprites drawn above the player's level (walls and tiles carry their cell): roofs and upper floors of other buildings.
        var upper = 0;
        foreach (ref readonly var s in sprites.AsSpan())
        {
            if (s.Cell >> 31 != 0 && (int)((s.Cell >> 24) & 15) > level)
                upper++;
        }

        var collapsed = viewCut.Enabled ? viewCut.CollapsedCount : 0;
        var c = CultureInfo.InvariantCulture;
        return string.Create(c, $"audit scenario={name} player={withHole:F3} player_nohole={withoutHole:F3} probes={(probes == 0 ? 1f : probeSum / probes):F3} probe_count={probes} cut={OcclusionAudit.CountCut(sprites)} hidden={hidden} upper={upper} collapsed={collapsed} sprites={sprites.Length}");
    }

    /// <summary>The mouse in art pixels while aiming (Space), for the cursor hole; null otherwise.</summary>
    private static (float X, float Y)? AimCursor(PlayerInput input, IsoCamera camera, float originX, float originY, float2 contentScale)
    {
        if (!input.Aim)
            return null;
        var mouse = ImGui.GetIO().MousePos;
        if (!float.IsFinite(mouse.X * contentScale.X) || !float.IsFinite(mouse.Y * contentScale.Y) || mouse.X < -1e6f || mouse.Y < -1e6f)
            return null;
        return (originX + mouse.X * contentScale.X / camera.Zoom, originY + mouse.Y * contentScale.Y / camera.Zoom);
    }

    private static SpriteAtlas LoadTestAtlas(TextureArray texture, SpriteMasks masks)
    {
        var atlas = new SpriteAtlas(texture);
        // BRUTAL license 2.2: the official logo, unaltered except for scaling (4096x896 shrunk 4x to fit a page).
        var logo = PngReader.Decode(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "assets", "brand", "LOGO_BRUTAL_WHT.png")));
        atlas.Add(LOGO_SPRITE, ImageScaling.BoxDownscale(logo, 4));
        var directory = Path.Combine(AppContext.BaseDirectory, "assets", "test");
        foreach (var path in Directory.GetFiles(directory, "*.png").Order(StringComparer.Ordinal))
        {
            var image = PngReader.Decode(File.ReadAllBytes(path));
            masks.Add(atlas.Add(Path.GetFileNameWithoutExtension(path), image), image);
        }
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

    /// <summary>The zoom step nearest to 1.5 x the content scale.</summary>
    private static int DefaultZoom(float contentScale)
    {
        var wanted = 1.5f * Math.Max(1f, contentScale);
        var best = IsoCamera.ZoomSteps[0];
        foreach (var step in IsoCamera.ZoomSteps)
        {
            if (MathF.Abs(step - wanted) < MathF.Abs(best - wanted))
                best = step;
        }

        return best;
    }

    /// <summary>Preloads chunks around the spawn point, then spawns the player and the wanderers on free tiles.</summary>
    private static EntityId SpawnEntities(WorldMap world, EntitySimulation sim, int wanderers, uint seed, int spreadOverride, int startX, int startY, int startLevel)
    {
        var spread = spreadOverride > 0 ? spreadOverride : Math.Max(24, (int)(Math.Sqrt(wanderers) * 2));
        var chunkRadius = spread / Chunk.SIZE + 2;
        var startChunk = ChunkCoord.OfTile(startX, startY);
        for (var cy = startChunk.Y - chunkRadius; cy <= startChunk.Y + chunkRadius; cy++)
        {
            for (var cx = startChunk.X - chunkRadius; cx <= startChunk.X + chunkRadius; cx++)
                world.GetOrCreate(new ChunkCoord(cx, cy), out _);
        }

        var player = sim.SpawnNear(EntityKind.Player, startX + 0.5f, startY + 0.5f, startLevel);
        for (var i = 0; i < wanderers; i++)
        {
            var x = startX + (int)(Hashing.Hash2(i, 1, seed) % (uint)(2 * spread)) - spread;
            var y = startY + (int)(Hashing.Hash2(i, 2, seed) % (uint)(2 * spread)) - spread;
            sim.SpawnNear(EntityKind.Wanderer, x, y, 0, spreadOverride > 0 ? 6 : 2);
        }

        return player;
    }

    /// <summary>Diagonal camera flight, about 40 tiles per second, so the streamer keeps crossing chunk borders.</summary>
    private static void FlyCamera(IsoCamera camera, float deltaSeconds)
    {
        camera.CenterX += 1280f * deltaSeconds;
        camera.CenterY += 640f * deltaSeconds;
    }

    /// <summary>Random placements and removals at level 0 near the camera: each hit dirties one chunk mesh.</summary>
    private static void DriveEdits(ClientOptions options, WorldMap world, WorldStats stats, int frame, IsoCamera camera)
    {
        if (options.EditsPerFrame == 0)
            return;
        var (centerX, centerY) = IsoProjection.ToWorld(camera.CenterX, camera.CenterY, 0);
        for (var i = 0; i < options.EditsPerFrame; i++)
        {
            var hash = Hashing.Hash2(frame, i, 77);
            var x = (int)centerX + (int)(hash & 31) - 16;
            var y = (int)centerY + (int)(hash >> 5 & 31) - 16;
            var tile = (ushort)(hash >> 10 & 1) == 0 ? (ushort)1 : (ushort)4;
            if (world.SetTile(x, y, 0, tile))
                stats.Edits++;
        }
    }

    /// <summary>The --walk loop: up, right, down, left on screen, 1.5 s each (screen right, screen down).</summary>
    private static (float Right, float Down) WalkStep(double seconds) => ((int)(seconds / 1.5) & 3) switch
    {
        0 => (0f, -1f),
        1 => (1f, 0f),
        2 => (0f, 1f),
        _ => (-1f, 0f),
    };

    private static void DriveSmokeRun(ClientOptions options, GlfwWindow window, int frames)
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
