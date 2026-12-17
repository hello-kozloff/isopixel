using System.Globalization;
using Brutal.ImGuiApi;
using Brutal.Numerics;
using Isopixel.Core;
using Isopixel.Core.Models;
using Isopixel.Core.Iso;
using Isopixel.Render;
using Isopixel.Runtime;
using Isopixel.Runtime.Probe;
using Isopixel.Sim;
using Isopixel.World;
using Isopixel.Modules.BuildingInteriors;
using Isopixel.Modules.CharacterVisibility;
using Isopixel.Modules.Items;
using Isopixel.Persistence;

namespace Sample.Character;

/// <summary>
/// The character sample run by <see cref="GameHost"/>: the demo world, one player, wanderers, items, the visibility modules, and the
/// scripted walks, scenarios and tour the regression gate measures.
/// </summary>
internal sealed class CharacterGame(SampleOptions options) : IGame
{
    private const int DEFAULT_SCENE_SIZE = 256;
    private const int MIN_SPRITE_CAPACITY = 65536;
    private const int WORLD_SPRITE_CAPACITY = 262144;
    private const int MODEL_CAPACITY = 65536;
    private const float MODEL_PALETTE_FPS = 30f;

    private SampleOptions _options = options;
    private readonly bool _stress = options.StressSprites > 0;
    private int _sceneSize;
    private GameContext _host = null!;
    private ViewScenario? _scenario;
    private VisibilityTuning _tuning = null!;
    private TestScene _scene = null!;
    private WorldMap _world = null!;
    private ChunkMeshCache _meshes = null!;
    private WorldStats _worldStats = null!;
    private SpriteMasks _masks = null!;
    private EntityStore _store = null!;
    private EntitySimulation _sim = null!;
    private EntitySpriteBuilder _entitySprites = null!;
    private ItemSpriteBuilder _itemSprites = null!;
    private ModelRenderer? _modelRenderer;
    private ModelInstanceBuilder _modelBuilder = null!;
    private EntityPose _pose = null!;
    private PlayerInput _playerInput = null!;
    private EntityId _player = EntityId.None;
    private InventoryControls _inventoryControls = null!;
    private DayClock _dayClock = null!;
    private EntityLight _entityLight = null!;
    private SimulationDriver _driver = null!;
    private CameraController _controller = null!;
    private WorldEditor _editor = null!;
    private VisibilityPanel _visibilityPanel = null!;
    private SpriteMask _personMask = null!;
    private WaypointWalker? _tour;
    private MotionTrace? _trace;
    private (float Right, float Down) _probeWalk;
    private int _probeWalkFrames;
    private bool _probeWalking;

    public HostSetup Configure(HostOptions host)
    {
        _sceneSize = _stress ? (int)Math.Ceiling(Math.Sqrt(_options.StressSprites / (double)_options.Stack)) : DEFAULT_SCENE_SIZE;
        var spriteCapacity = _stress ? Math.Max(MIN_SPRITE_CAPACITY, _sceneSize * _sceneSize * (_options.Stack + 1) + 1024) : WORLD_SPRITE_CAPACITY;
        return new HostSetup(spriteCapacity);
    }

    public void Load(GameContext context)
    {
        _host = context;
        var renderer = context.Renderer;
        ContentLoader.LoadInput(context);
        var atlas = context.Atlas;
        _masks = context.Masks;
        var manifest = ContentLoader.LoadSprites(context);
        _scenario = _options.Scenario is null ? null : ViewScenarios.Get(_options.Scenario);
        _tuning = new VisibilityTuning();

        _scene = new TestScene(atlas, _sceneSize, _options.Stack);
        var tiles = TileSprites.Load();
        var (tileRegions, westRegions) = TileSprites.Regions(atlas, tiles);
        var items = ItemRegistry.Parse(File.ReadAllText(GameContext.ContentPath(Path.Combine("defs", "items.json"))), "defs/items.json");
        var itemRegions = new SpriteRegion[items.Count + 1];
        for (ushort id = 1; id <= items.Count; id++)
        {
            if (items.IsDefined(id))
                itemRegions[id] = atlas.Get(items[id].Sprite);
        }

        var generator = new TerrainGenerator(_options.Seed, tiles);
        // --map plays a builder map: the builder's flat ground with the saved chunks over it, no demo town.
        _world = _options.Map is null
            ? new WorldMap(generator)
            : new WorldMap(new SavedTerrain(new FlatGround(tiles), MapFile.Load(_options.Map, tiles, mustExist: true)));
        if (_options.Town && _options.Map is null && _options.StressSprites == 0)
        {
            if (_options is { StartX: 16, StartY: 16 })
                _options = _options with { StartX = DemoTown.START_X, StartY = DemoTown.START_Y };
            DemoTown.Build(_world, generator);
        }

        _meshes = new ChunkMeshCache(tiles, tileRegions, westRegions);
        _worldStats = context.WorldStats;
        // Stress mode draws its own scene and streams nothing.
        if (!_stress)
            context.UseWorld(_world, _meshes, !_options.KeepChunks);
        // Pools for streaming, filled up front so walking into new ground does not allocate.
        _world.Reserve(24);
        _meshes.Reserve(24, 2048);
        var animations = AnimationSet.Parse(File.ReadAllText(GameContext.ContentPath(Path.Combine("defs", "animations.json"))), "defs/animations.json", EntitySimulation.TICK_RATE);
        var animationFrames = new SpriteRegion[animations.Count][];
        for (var clip = 0; clip < animations.Count; clip++)
        {
            var names = animations[clip].Frames;
            animationFrames[clip] = new SpriteRegion[names.Length];
            for (var frame = 0; frame < names.Length; frame++)
                animationFrames[clip][frame] = atlas.Get(names[frame]);
        }

        var defs = EntityDefRegistry.Parse(File.ReadAllText(GameContext.ContentPath(Path.Combine("defs", "entities.json"))), "defs/entities.json");
        var person = defs.IdOf("person");
        var wanderer = defs.IdOf("wanderer");
        var stack = defs.IdOf("item_stack");
        _store = new EntityStore(Math.Max(1024, _options.Entities + 16));
        _sim = SampleSim.Create(_world, tiles, defs, animations, _store, _options.Seed);
        var stacks = ItemColumns.Register(_store, stack);
        _entitySprites = new EntitySpriteBuilder(_store, defs, animations, animationFrames);
        _itemSprites = new ItemSpriteBuilder(_store, stacks, itemRegions);
        var inventory = new Inventory(items, 12);
        var model = GlbReader.Parse(File.ReadAllBytes(ContentLoader.ModelPath(manifest, "person")));
        var palette = AnimationPalette.Build(model, MODEL_PALETTE_FPS);
        _modelRenderer = new ModelRenderer(context.Vulkan, model, palette, renderer.Swapchain.Format, FrameRenderer.FRAMES_IN_FLIGHT, MODEL_CAPACITY);
        renderer.Models = _modelRenderer;
        _modelBuilder = new ModelInstanceBuilder(_store, defs, animations, model, palette);
        _pose = new EntityPose(defs, _store.Capacity);
        _modelBuilder.Pose = _pose;
        // --fly moves the camera itself, so it must not follow the player.
        _playerInput = new PlayerInput(context.Input, _options.Automation) { Follow = !_options.Fly };
        if (!_stress)
        {
            _player = SpawnEntities(_world, _sim, person, wanderer, _options.Entities, _options.Seed, _options.Spread, _options.StartX, _options.StartY, _scenario?.Level ?? 0);
            if (_scenario is not null && _store.IsAlive(_player))
            {
                _store.Facing[_player.Index] = (byte)_scenario.Facing;
                _store.FaceX[_player.Index] = (sbyte)(Facing8.Dx(_scenario.Facing) - Facing8.Dy(_scenario.Facing) >= 0 ? 1 : -1);
            }

            ItemScatter.Around(_sim, stacks, items, _options.StartX, _options.StartY, 30, 3, _options.Seed);
        }

        _inventoryControls = new InventoryControls(context.Input, _sim, stacks, _player, inventory, items);

        _dayClock = new DayClock(context.Input, _options.Hour, _options.DaySeconds, _options.Automation);
        _entityLight = new EntityLight(_world);
        _driver = new SimulationDriver(_sim, _player, _playerInput, _worldStats, _tuning, tiles);
        var camera = context.Camera;
        var (centerX, centerY) = _stress
            ? IsoProjection.ToScreen(_sceneSize * 0.5f, _sceneSize * 0.5f, 0)
            : IsoProjection.ToScreen(_options.StartX + 0.5f, _options.StartY + 0.5f, _scenario?.Level ?? 0);
        camera.CenterX = centerX;
        // Scenarios start already settled on the player's chest, so frame N does not depend on how the follow converged.
        camera.CenterY = _scenario is null && !_options.Tour ? centerY : centerY - PlayerOccluder.CHEST_HEIGHT;
        // Default: 1.5 device pixels per art pixel per point of content scale (3 on Retina), close to the player like Project Zomboid.
        camera.SetZoom(_options.Zoom > 0 ? _options.Zoom : DefaultZoom(context.ContentScale.X));
        _controller = new CameraController(context);
        _editor = new WorldEditor(context, _world, tiles, _worldStats);

        _visibilityPanel = new VisibilityPanel(_tuning);
        _personMask = _masks.Get(animationFrames[0][0]) ?? throw new InvalidOperationException("No mask for the person sprite");
        _tour = _options.Tour ? new WaypointWalker(DemoTown.Tour) : null;
        _trace = _options.Tour ? new MotionTrace() : null;
        RegisterProbe(context.Probe, tiles);
    }

    /// <summary>What the debug probe (--probe, ADR 0012) reaches in this sample: the engine registries, the sample's objects and player commands.</summary>
    private void RegisterProbe(ProbeRegistry probe, TileRegistry tiles)
    {
        probe.UseTiles(tiles);
        probe.UseSimulation(_sim);
        probe.Expose("game", this);
        probe.Expose("sampleOptions", _options);
        probe.Expose("tuning", _tuning);
        probe.Expose("driver", _driver);
        probe.Expose("visibility", _driver.Visibility);
        probe.Expose("playerInput", _playerInput);
        probe.Expose("dayClock", _dayClock);
        probe.Expose("editor", _editor);
        probe.Command("player", "The player: entity, position, level, follow and occlusion toggles, movement intent, the room and view cut around it.", "", _ => PlayerState());
        probe.Command("player.walk", "Walks the player in screen directions for N frames (as if WASD were held), then replies with where it ended.", "right?, down?: -1..1 (screen right, screen down), frames?: default 60", a =>
        {
            if (!_store.IsAlive(_player))
                throw new ProbeException("there is no player");
            _probeWalk = (Math.Clamp(a.GetFloat("right", 0f), -1f, 1f), Math.Clamp(a.GetFloat("down", 0f), -1f, 1f));
            _probeWalkFrames = Math.Clamp(a.GetInt("frames", 60), 1, 100_000);
            _probeWalking = true;
            return ProbePending.When(() => !_probeWalking, PlayerState);
        });
    }

    private object PlayerState()
    {
        if (!_store.IsAlive(_player))
            return new { alive = false };
        var i = _player.Index;
        var visibility = _driver.Visibility;
        return new
        {
            alive = true,
            index = i,
            x = MathF.Round(_store.X[i], 3),
            y = MathF.Round(_store.Y[i], 3),
            tile = new[] { (int)MathF.Floor(_store.X[i]), (int)MathF.Floor(_store.Y[i]) },
            level = _store.Level[i],
            lift = MathF.Round(_store.Lift[i], 3),
            facing = _store.Facing[i],
            follow = _playerInput.Follow,
            occlusion = _playerInput.Occlusion,
            intent = new[] { _playerInput.Intent.X, _playerInput.Intent.Y },
            aim = _playerInput.Aim,
            run = _playerInput.Run,
            hour = MathF.Round(_dayClock.Hour, 2),
            roomCells = visibility.Structure.RoomSize(visibility.Room),
            viewLevel = _worldStats.ViewLevel,
            collapsed = _worldStats.Collapsed,
            cutEdges = _worldStats.CutEdges,
        };
    }

    public void Update(in GameFrame frame)
    {
        var camera = _host.Camera;
        var framebuffer = frame.Framebuffer;
        var deltaSeconds = frame.DeltaSeconds;
        _dayClock.Update(deltaSeconds);
        _entityLight.Sun = _dayClock.Light;
        _worldStats.Hour = _dayClock.Hour;
        _controller.KeyPan = !_playerInput.Follow || _stress;
        _controller.ZoomAtCentre = _playerInput.Follow && !_stress;
        // Automation runs read no live input: no camera keys or mouse, no editor, no inventory keys, no mouse aim.
        if (!_options.Automation)
            _controller.Update(camera, deltaSeconds);
        if (_options.Walk)
            _playerInput.Scripted = WalkStep(frame.SecondsSinceWorldStart);
        if (_tour is not null && _store.IsAlive(_player))
        {
            var (towardX, towardY) = _tour.Steer(_store.X[_player.Index], _store.Y[_player.Index], deltaSeconds, _store.Speed[_player.Index]);
            // World (x, y) = (right + down, down - right).
            _playerInput.Scripted = ((towardX - towardY) * 0.5f, (towardX + towardY) * 0.5f);
            if (_tour.Done)
                _host.Close();
        }
        // probe player.walk: scripted screen directions for a number of frames, then the keys again.
        if (_probeWalkFrames > 0)
        {
            _playerInput.Scripted = _probeWalk;
            _probeWalkFrames--;
        }
        else if (_probeWalking)
        {
            _playerInput.Scripted = null;
            _probeWalking = false;
        }

        if (!_stress)
        {
            var mouse = _options.Automation ? new float2(float.NaN, float.NaN) : ImGui.GetIO().MousePos;
            _driver.Advance(deltaSeconds, camera, mouse.X * frame.ContentScale.X - framebuffer.X * 0.5f, mouse.Y * frame.ContentScale.Y - framebuffer.Y * 0.5f, framebuffer.X, framebuffer.Y);
        }
        if (_options.Fly)
            FlyCamera(camera, deltaSeconds);
        var (originX, originY) = camera.SnappedOrigin(framebuffer.X, framebuffer.Y);
        if (_trace is not null && _store.IsAlive(_player))
        {
            var p = _player.Index;
            var (psx, psy) = IsoProjection.ToScreen(_store.RenderX(p, _driver.Alpha), _store.RenderY(p, _driver.Alpha), _store.RenderHeight(p, _driver.Alpha));
            _trace.Add(originX * camera.Zoom, originY * camera.Zoom, (camera.SnapToPixel(psx) - originX) * camera.Zoom, (camera.SnapToPixel(psy) - originY) * camera.Zoom);
        }

        if (!_stress)
        {
            // Before the host streams the world: edits touch the world and the stats, not the sprite batch.
            if (!_options.Automation)
                _editor.Update(camera);
            DriveEdits(_options, _world, _worldStats, frame.Index, camera);
        }
    }

    public void BuildScene(in GameFrame frame, ref SceneOutput output)
    {
        var camera = _host.Camera;
        var renderer = _host.Renderer;
        var framebuffer = frame.Framebuffer;
        var deltaSeconds = frame.DeltaSeconds;
        var (originX, originY) = camera.SnappedOrigin(framebuffer.X, framebuffer.Y);
        var view = new SceneView(originX, originY, camera.Zoom);
        var instances = output.Sprites;
        int written;
        int total;
        if (_stress)
        {
            written = _scene.Build(instances, view, framebuffer.X, framebuffer.Y, frame.SecondsSinceWorldStart, false, out total);
        }
        else
        {
            var visibleWidth = framebuffer.X / (float)camera.Zoom;
            var visibleHeight = framebuffer.Y / (float)camera.Zoom;
            _meshes.ResetFrameStats();
            var visibilityStart = System.Diagnostics.Stopwatch.GetTimestamp();
            var viewCut = _driver.UpdateVisibility(_world, deltaSeconds);
            _worldStats.VisibilityMs.Add((float)System.Diagnostics.Stopwatch.GetElapsedTime(visibilityStart).TotalMilliseconds);
            const int viewLevel = Chunk.LEVELS - 1; // entities and items are cut per building through the view cut
            var visibility = _driver.Visibility;
            _worldStats.RoomCells = visibility.Structure.RoomSize(visibility.Room);
            _worldStats.CutEdges = visibility.Cutaway.ActiveCount;
            _worldStats.ViewLevel = viewCut.Enabled ? viewCut.Level : Chunk.LEVELS - 1;
            _worldStats.Collapsed = viewCut.Enabled ? viewCut.CollapsedCount : 0;
            var collectStart = System.Diagnostics.Stopwatch.GetTimestamp();
            written = _meshes.Collect(_world, instances, originX, originY, visibleWidth, visibleHeight, new ViewCutLevels(viewCut), new CutawayWalls(visibility.Cutaway), out total);
            _worldStats.CollectMs.Add((float)System.Diagnostics.Stopwatch.GetElapsedTime(collectStart).TotalMilliseconds);
            int entityTotal;
            if (_options.EntitySprites)
            {
                _entitySprites.PixelZoom = camera.Zoom;
                written += _entitySprites.Build(instances[written..], _driver.Alpha, originX, originY, visibleWidth, visibleHeight, viewLevel, visibility.Fade.Values, _entityLight, out entityTotal);
            }
            else
            {
                var modelInstances = renderer.Models!.Begin(renderer.FrameSlot);
                _modelBuilder.PixelZoom = camera.Zoom;
                _pose.Step(_store, deltaSeconds);
                var modelCount = _modelBuilder.Build(modelInstances, _driver.Alpha, originX, originY, visibleWidth, visibleHeight, viewLevel, visibility.Fade.Values, _entityLight, out entityTotal);
                renderer.Models.SetCount(modelCount);
            }

            if (!_options.Automation)
                _inventoryControls.Update();
            written += _itemSprites.Build(instances[written..], originX, originY, visibleWidth, visibleHeight, viewLevel, visibility.Fade.Values, _entityLight, out var itemTotal);
            entityTotal += itemTotal;
            total += entityTotal;
            var (centerWorldX, centerWorldY) = IsoProjection.ToWorld(camera.CenterX, camera.CenterY, 0);
            view = view with { DepthBias = IsoProjection.DepthBiasAround(centerWorldX, centerWorldY), Light = _dayClock.Light, Hole = _driver.Occluder(), DimBelow = viewCut.Enabled ? viewCut.Level : 0, Cursor = _tuning.CursorHole ? AimCursor(_playerInput, camera, originX, originY, _host.ContentScale) : null, WallThickness = _tuning.WallThickness };
            _worldStats.LoadedChunks = _world.ChunkCount;
            _worldStats.MeshCount = _meshes.MeshCount;
            if (frame.Index % 30 == 0)
                _worldStats.MeshBytes = _meshes.InstanceBytes;
            _worldStats.RebuildsThisFrame = _meshes.Rebuilds;
            _worldStats.TotalRebuilds = _meshes.TotalRebuilds;
            _worldStats.HiddenSprites = _meshes.LastHidden;
            if (frame.AuditFrame)
            {
                var auditSprites = instances[..Math.Min(written, instances.Length)].ToArray();
                output.AuditLine = Audit(auditSprites, _masks, _personMask, _sim, _player, visibility.Vision, view.Hole, _meshes.LastHidden, viewCut, _options.Scenario ?? "-");
            }
        }

        output.SetSpriteCount(written, total);
        output.View = view;
        if (!_stress && _driver.Visibility.Sight is { Enabled: true } sight)
            output.SetSight(sight.Mask);
    }

    public void DrawTools(in GameFrame frame)
    {
        if (!_stress)
            _visibilityPanel.Draw(_host.Camera, frame.Framebuffer, _host.ContentScale, _driver.Visibility);
        if (!_stress)
            _inventoryControls.Draw();
    }

    public void WriteReport(TextWriter output)
    {
        if (_tour is null)
            return;
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"tour: {(_tour.Done ? "done" : "stopped")} at waypoint {_tour.Next}, skipped {_tour.Skipped.Count} ({string.Join(' ', _tour.Skipped)}), {_host.Frames} frames, {_host.Captures} captures, reached at frames {string.Join(' ', _tour.Reached)}"));
        output.WriteLine(_trace!.Report(_host.FramebufferSize.X, _host.FramebufferSize.Y));
    }

    public void Dispose() => _modelRenderer?.Dispose();

    /// <summary>Every PNG of assets/test in ordinal file order, after the host's splash logo: the order fixes the atlas pages.</summary>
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

    /// <summary>The zoom step nearest to 1.5 x the content scale.</summary>
    internal static int DefaultZoom(float contentScale)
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
    private static EntityId SpawnEntities(WorldMap world, EntitySimulation sim, ushort person, ushort wanderer, int wanderers, uint seed, int spreadOverride, int startX, int startY, int startLevel)
    {
        var spread = spreadOverride > 0 ? spreadOverride : Math.Max(24, (int)(Math.Sqrt(wanderers) * 2));
        var chunkRadius = spread / Chunk.SIZE + 2;
        var startChunk = ChunkCoord.OfTile(startX, startY);
        for (var cy = startChunk.Y - chunkRadius; cy <= startChunk.Y + chunkRadius; cy++)
        {
            for (var cx = startChunk.X - chunkRadius; cx <= startChunk.X + chunkRadius; cx++)
                world.GetOrCreate(new ChunkCoord(cx, cy), out _);
        }

        var player = sim.SpawnNear(person, startX + 0.5f, startY + 0.5f, startLevel);
        for (var i = 0; i < wanderers; i++)
        {
            var x = startX + (int)(Hashing.Hash2(i, 1, seed) % (uint)(2 * spread)) - spread;
            var y = startY + (int)(Hashing.Hash2(i, 2, seed) % (uint)(2 * spread)) - spread;
            sim.SpawnNear(wanderer, x, y, 0, spreadOverride > 0 ? 6 : 2);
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
    private static void DriveEdits(SampleOptions options, WorldMap world, WorldStats stats, int frame, IsoCamera camera)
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
}
