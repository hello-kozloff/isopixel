using Brutal.ImGuiApi;
using Isopixel.Core;
using Isopixel.Core.Atlas;
using Isopixel.Core.Iso;
using Isopixel.Core.Models;
using Isopixel.Modules.BuildingInteriors;
using Isopixel.Modules.CharacterVisibility;
using Isopixel.Render;
using Isopixel.Runtime;
using Isopixel.Sim;
using Isopixel.World;

namespace Sample.Character;

/// <summary>
/// The builder's play test: a player spawned into the map being built, with the character sample's movement, follow camera,
/// visibility (room cut, wall cutaway, see-through hole) and 3D person, and nothing else (no wanderers, items or clock: noon).
/// <see cref="Enter"/> starts a fresh simulation at a tile, <see cref="Exit"/> drops it and gives the camera back where the player
/// stood. The world is the builder's own: what is built is what is walked, and edits made before a run show at once.
/// The input actions are registered at load (the host allows no new ones once frames run), so builder-input.json binds them too.
/// </summary>
internal sealed class BuilderPlay : IDisposable
{
    private const int STORE_CAPACITY = 64;
    private const float PLAY_HOUR = 12f;
    private const uint SEED = 1;

    private readonly GameContext _host;
    private readonly WorldMap _world;
    private readonly TileRegistry _tiles;
    private readonly ChunkMeshCache _meshes;
    private readonly WorldStats _stats;
    private readonly EntityDefRegistry _defs;
    private readonly AnimationSet _animations;
    private readonly ushort _person;
    private readonly ModelData _model;
    private readonly AnimationPalette _palette;
    private readonly VisibilityTuning _tuning = new();
    private readonly PlayerInput _input;
    private readonly EntityLight _light;
    private ModelRenderer? _models;
    private EntitySimulation? _sim;
    private SimulationDriver? _driver;
    private ModelInstanceBuilder? _modelBuilder;
    private EntityPose? _pose;
    private EntityId _player = EntityId.None;

    public BuilderPlay(GameContext context, WorldMap world, TileRegistry tiles, ChunkMeshCache meshes, SpriteManifest manifest)
    {
        _host = context;
        _world = world;
        _tiles = tiles;
        _meshes = meshes;
        _stats = context.WorldStats;
        _animations = AnimationSet.Parse(File.ReadAllText(GameContext.ContentPath(Path.Combine("defs", "animations.json"))), "defs/animations.json", EntitySimulation.TICK_RATE);
        _defs = EntityDefRegistry.Parse(File.ReadAllText(GameContext.ContentPath(Path.Combine("defs", "entities.json"))), "defs/entities.json");
        _person = _defs.IdOf("person");
        _model = GlbReader.Parse(File.ReadAllBytes(ContentLoader.ModelPath(manifest, "person")));
        _palette = AnimationPalette.Build(_model, 30f);
        _input = new PlayerInput(context.Input);
        _light = new EntityLight(world) { Sun = SceneLight.AtHour(PLAY_HOUR) };
    }

    public bool Active => _sim is not null;

    /// <summary>The player's level while playing (the builder edits that level after <see cref="Exit"/>).</summary>
    public int Level => _sim is not null && _sim.Store.IsAlive(_player) ? _sim.Store.Level[_player.Index] : 0;

    /// <summary>The player while playing (position, level), for the probe; null in the builder.</summary>
    public object? State()
    {
        if (_sim is null || !_sim.Store.IsAlive(_player))
            return null;
        var store = _sim.Store;
        var i = _player.Index;
        return new { x = MathF.Round(store.X[i], 3), y = MathF.Round(store.Y[i], 3), level = store.Level[i], follow = _input.Follow };
    }

    /// <summary>Spawns the player on the free cell nearest to (x, y) on <paramref name="level"/>; false (and nothing changes) when there is none.</summary>
    public bool Enter(float x, float y, int level)
    {
        var store = new EntityStore(STORE_CAPACITY);
        var sim = SampleSim.Create(_world, _tiles, _defs, _animations, store, SEED);
        // The cells around the spawn point must exist before the search looks at them.
        var chunk = ChunkCoord.OfTile((int)MathF.Floor(x), (int)MathF.Floor(y));
        for (var cy = chunk.Y - 1; cy <= chunk.Y + 1; cy++)
        {
            for (var cx = chunk.X - 1; cx <= chunk.X + 1; cx++)
                _world.GetOrCreate(new ChunkCoord(cx, cy), out _);
        }

        var player = sim.SpawnNear(_person, x, y, level);
        if (!store.IsAlive(player))
            return false;

        _sim = sim;
        _player = player;
        _input.Follow = true;
        _driver = new SimulationDriver(sim, player, _input, _stats, _tuning, _tiles);
        _pose = new EntityPose(_defs, store.Capacity);
        _modelBuilder = new ModelInstanceBuilder(store, _defs, _animations, _model, _palette) { Pose = _pose };
        var renderer = _host.Renderer;
        _models ??= new ModelRenderer(_host.Vulkan, _model, _palette, renderer.Swapchain.Format, FrameRenderer.FRAMES_IN_FLIGHT, STORE_CAPACITY);
        renderer.Models = _models;
        _host.Probe.UseSimulation(sim);
        return true;
    }

    /// <summary>Drops the player and the simulation; the camera stays where it was, free again.</summary>
    public void Exit()
    {
        if (_sim is null)
            return;
        _models?.SetCount(0);
        _host.Renderer.Models = null;
        _host.Camera.Anchor = null;
        _sim = null;
        _driver = null;
        _modelBuilder = null;
        _pose = null;
        _player = EntityId.None;
        _stats.Entities = 0;
        _stats.Follow = false;
    }

    /// <summary>Steps the simulation and the follow camera. With follow off (F) the movement keys pan the camera instead.</summary>
    public void Update(in GameFrame frame, CameraController controller)
    {
        var camera = _host.Camera;
        controller.KeyPan = !_input.Follow;
        controller.ZoomAtCentre = _input.Follow;
        controller.Update(camera, frame.DeltaSeconds);
        var framebuffer = frame.Framebuffer;
        var mouse = ImGui.GetIO().MousePos;
        _driver!.Advance(frame.DeltaSeconds, camera, mouse.X * frame.ContentScale.X - framebuffer.X * 0.5f, mouse.Y * frame.ContentScale.Y - framebuffer.Y * 0.5f, framebuffer.X, framebuffer.Y);
    }

    /// <summary>The world as the character sees it (view cut and cutaway around the player), the person model, the noon light.</summary>
    public void BuildScene(in GameFrame frame, ref SceneOutput output)
    {
        var camera = _host.Camera;
        var framebuffer = frame.Framebuffer;
        var (originX, originY) = camera.SnappedOrigin(framebuffer.X, framebuffer.Y);
        var visibleWidth = framebuffer.X / (float)camera.Zoom;
        var visibleHeight = framebuffer.Y / (float)camera.Zoom;
        var driver = _driver!;
        _meshes.ResetFrameStats();
        var viewCut = driver.UpdateVisibility(_world, frame.DeltaSeconds);
        var visibility = driver.Visibility;
        var written = _meshes.Collect(_world, output.Sprites, originX, originY, visibleWidth, visibleHeight, new ViewCutLevels(viewCut), new CutawayWalls(visibility.Cutaway), out var total);

        var renderer = _host.Renderer;
        var modelInstances = renderer.Models!.Begin(renderer.FrameSlot);
        _modelBuilder!.PixelZoom = camera.Zoom;
        _pose!.Step(_sim!.Store, frame.DeltaSeconds);
        var models = _modelBuilder.Build(modelInstances, driver.Alpha, originX, originY, visibleWidth, visibleHeight, Chunk.LEVELS - 1, visibility.Fade.Values, _light, out var modelTotal);
        renderer.Models.SetCount(models);

        output.SetSpriteCount(written, total + modelTotal);
        var (centerWorldX, centerWorldY) = IsoProjection.ToWorld(camera.CenterX, camera.CenterY, 0);
        output.View = new SceneView(originX, originY, camera.Zoom, IsoProjection.DepthBiasAround(centerWorldX, centerWorldY), _light.Sun)
        {
            Hole = driver.Occluder(),
            DimBelow = viewCut.Enabled ? viewCut.Level : 0,
            WallThickness = _tuning.WallThickness,
        };
        if (visibility.Sight is { Enabled: true } sight)
            output.SetSight(sight.Mask);
        _stats.Hour = PLAY_HOUR;
        _stats.ViewLevel = viewCut.Enabled ? viewCut.Level : Chunk.LEVELS - 1;
        _stats.RoomCells = visibility.Structure.RoomSize(visibility.Room);
        _stats.CutEdges = visibility.Cutaway.ActiveCount;
        _stats.Collapsed = viewCut.Enabled ? viewCut.CollapsedCount : 0;
    }

    public void Dispose()
    {
        if (_host.Renderer.Models == _models)
            _host.Renderer.Models = null;
        _models?.Dispose();
        _models = null;
    }
}
