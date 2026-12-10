using System.Diagnostics;
using Game.Core;
using Game.Core.Iso;
using Game.Render;
using Game.Sim;
using Game.World;

namespace Game.Client;

/// <summary>
/// Runs the fixed-step simulation from the frame clock: accumulates frame time, steps whole ticks (at most
/// <see cref="MAX_TICKS_PER_FRAME"/>, so a stall never spirals), applies player input before each tick, and
/// exposes the interpolation factor for rendering. Also steers the camera to follow the player.
/// </summary>
internal sealed class SimulationDriver(EntitySimulation sim, EntityId player, PlayerInput input, WorldStats stats, VisibilityTuning tuning, TileRegistry tiles)
{
    private const int MAX_TICKS_PER_FRAME = 8;
    private const float PLAYER_CHEST_HEIGHT = 20f;

    private float _accumulator;
    private bool _wasFollowing;
    private (float X, float Y)? _latched;
    private (float X, float Y) _lastIntent;
    private bool _aiming;
    private float _aimX;
    private float _aimY;

    /// <summary>
    /// While aiming, the direction (world axes) from the player to the ground point under the cursor on the player's level;
    /// <paramref name="aimX"/>, <paramref name="aimY"/> are device pixels from the screen centre.
    /// </summary>
    private void UpdateAim(IsoCamera camera, float aimX, float aimY)
    {
        var store = sim.Store;
        _aiming = input.Aim && store.IsAlive(player) && float.IsFinite(aimX) && float.IsFinite(aimY);
        if (!_aiming)
            return;
        var i = player.Index;
        var height = store.RenderHeight(i, Alpha);
        var (cursorX, cursorY) = IsoProjection.ToWorld(camera.CenterX + aimX / camera.Zoom, camera.CenterY + aimY / camera.Zoom, height);
        _aimX = cursorX - store.RenderX(i, Alpha);
        _aimY = cursorY - store.RenderY(i, Alpha);
        if (_aimX * _aimX + _aimY * _aimY < 0.01f)
            (_aimX, _aimY) = (0f, 0f);
    }

    /// <summary>How far between the last two ticks the frame is, 0..1.</summary>
    public float Alpha { get; private set; }

    /// <summary>Buildings and rooms around the player.</summary>
    public StructureMap Structure { get; } = new();

    /// <summary>Room and who-sees-whom around the player.</summary>
    public Visibility Visibility { get; } = new();

    /// <summary>Walls cut down to stubs in front of the rooms the player looks into.</summary>
    public Cutaway Cutaway { get; } = new(tiles);

    private int _lastX = int.MinValue;
    private int _lastY;
    private int _lastLevel;
    private int _lastFacing = -1;
    private bool _lastCutaway;
    private bool _lastLevelCut;

    /// <summary>Levels hidden per building, and the buildings that collapse in front of the player.</summary>
    public ViewCut View { get; } = new();

    /// <summary>Line of sight and cone around the player, and the cells seen so far.</summary>
    public VisionField Vision { get; } = new(tiles);

    public SeenMemory Seen { get; } = new();

    /// <summary>Line of sight per cell for the sprite shader.</summary>
    public SightWindow Sight { get; } = new();

    /// <summary>Per-entity opacity: out of sight fades out, into sight fades in.</summary>
    public EntityFade Fade { get; } = new(sim.Store.Capacity);

    /// <summary>
    /// Refreshes the structure map, <see cref="Visibility"/>, <see cref="View"/> and <see cref="Cutaway"/>, and returns the view cut
    /// to draw with (disabled without a followed player or with the level cut switched off: everything is drawn). The structure
    /// map relabels when the player changes chunk or level or a chunk around them changes; room, collapse and cut edges are
    /// picked again when the player changes cell or facing, the map relabels, or a collapse starts or ends. The view level is
    /// the whole <c>Level</c>: on stairs the next floor appears on arrival.
    /// </summary>
    public ViewCut UpdateVisibility(WorldMap world, float deltaSeconds)
    {
        var store = sim.Store;
        if (!input.Follow || !store.IsAlive(player))
        {
            Visibility.Disable();
            View.Disable();
            Vision.Disable();
            Sight.Disable();
            Fade.Update(store, player, null, null, deltaSeconds);
            Cutaway.Clear();
            Cutaway.StubHeight = tuning.CutawayStub;
            Cutaway.Step(deltaSeconds, tuning.CutawaySeconds);
            _lastX = int.MinValue;
            return View;
        }

        var i = player.Index;
        var x = (int)MathF.Floor(store.X[i]);
        var y = (int)MathF.Floor(store.Y[i]);
        var level = store.Level[i];
        var start = Stopwatch.GetTimestamp();
        var relabelled = Structure.Update(world, x, y, level);
        if (relabelled)
            stats.RelabelMs.Add((float)Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        var facing = store.Facing[i];
        var sighted = false;
        if (tuning.LineOfSight)
        {
            var visionStart = Stopwatch.GetTimestamp();
            sighted = Vision.Update(world, store.X[i], store.Y[i], level, facing, Facing8.Dx(facing), Facing8.Dy(facing), Seen);
            if (!sighted && relabelled && Vision.Enabled && level > 0)
                Sight.Update(Vision, Seen, Structure);
            if (sighted)
            {
                stats.VisionMs.Add((float)Stopwatch.GetElapsedTime(visionStart).TotalMilliseconds);
                var sightStart = Stopwatch.GetTimestamp();
                Sight.Update(Vision, Seen, Structure);
                stats.SightMs.Add((float)Stopwatch.GetElapsedTime(sightStart).TotalMilliseconds);
                stats.VisionRecomputes = Vision.Recomputes;
            }
        }
        else if (Vision.Enabled)
        {
            Vision.Disable();
            Sight.Disable();
            sighted = true;
        }

        var refresh = false;
        if (sighted || relabelled || x != _lastX || y != _lastY || level != _lastLevel || facing != _lastFacing || tuning.Cutaway != _lastCutaway || tuning.LevelCut != _lastLevelCut)
        {
            Visibility.Update(world, Structure, x, y, level);
            if (tuning.LevelCut)
                View.Update(Structure, x, y, level, Vision);
            else
                View.Disable();
            (_lastX, _lastY, _lastLevel, _lastFacing, _lastCutaway, _lastLevelCut) = (x, y, level, facing, tuning.Cutaway, tuning.LevelCut);
            refresh = true;
        }

        refresh |= View.Step(deltaSeconds, tuning.LevelFadeSeconds);
        if (refresh)
        {
            if (tuning.Cutaway)
            {
                Cutaway.Update(world, Structure, x, y, level, Facing8.Dx(facing), Facing8.Dy(facing), Vision);
                for (var b = 1; b <= Structure.BuildingCount; b++)
                {
                    if (b != View.Own && View.IsCollapsed(b))
                        Cutaway.AddBuilding(world, Structure, b);
                }
            }
            else
            {
                Cutaway.Clear();
            }
        }

        Cutaway.StubHeight = tuning.CutawayStub;
        Cutaway.Step(deltaSeconds, tuning.CutawaySeconds);
        Sight.Animate(deltaSeconds);
        Fade.Update(store, player, Vision, View, deltaSeconds);
        return View;
    }

    /// <summary>The player's screen spot for the occlusion hole; null without a followed player (free camera) or when switched off with O.</summary>
    public PlayerOccluder? Occluder()
    {
        var store = sim.Store;
        if (!input.Follow || !input.Occlusion || !tuning.Hole || !store.IsAlive(player))
            return null;
        var i = player.Index;
        return PlayerOccluder.At(store.RenderX(i, Alpha), store.RenderY(i, Alpha), store.RenderHeight(i, Alpha), store.Level[i]) with { HoleRadius = tuning.HoleRadius, CoreAlpha = tuning.HoleMinAlpha };
    }

    /// <summary>Follow camera: spring, look-ahead and aim pan.</summary>
    public CameraRig Rig { get; } = new();

    /// <summary>
    /// Steps the simulation, then the follow camera toward the player's chest plus the look-ahead along the walking direction and,
    /// while aiming, the pan toward the cursor (<paramref name="aimX"/>, <paramref name="aimY"/>: device pixels from the screen centre).
    /// </summary>
    public void Advance(float deltaSeconds, IsoCamera camera, float aimX = 0f, float aimY = 0f, int viewportWidth = 0, int viewportHeight = 0)
    {
        input.Update();
        UpdateAim(camera, aimX, aimY);
        // A key tapped between two ticks still moves the player one tick: a fresh press waits for the next tick. Held keys are not
        // latched, so a release stops the walker at the next tick.
        if (input.Intent != default && _lastIntent == default)
            _latched = input.Intent;
        _lastIntent = input.Intent;
        _accumulator += deltaSeconds;
        var ticks = 0;
        while (_accumulator >= EntitySimulation.TICK_SECONDS && ticks < MAX_TICKS_PER_FRAME)
        {
            var intent = input.Intent != default ? input.Intent : _latched ?? default;
            _latched = null;
            sim.SetIntent(player, intent.X, intent.Y);
            sim.SetRunning(player, input.Run);
            sim.SetAim(player, _aiming, _aimX, _aimY);
            var start = Stopwatch.GetTimestamp();
            sim.Tick();
            stats.TickMs.Add((float)Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            _accumulator -= EntitySimulation.TICK_SECONDS;
            ticks++;
        }

        if (ticks == MAX_TICKS_PER_FRAME)
            _accumulator = 0f; // dropped behind: give up the backlog

        Alpha = Math.Clamp(_accumulator / EntitySimulation.TICK_SECONDS, 0f, 1f);
        stats.TicksThisFrame = ticks;
        stats.Entities = sim.Store.Count;
        stats.Follow = input.Follow;

        var store = sim.Store;
        var following = input.Follow && store.IsAlive(player);
        if (following)
        {
            var i = player.Index;
            var (tx, ty) = IsoProjection.ToScreen(store.RenderX(i, Alpha), store.RenderY(i, Alpha), store.RenderHeight(i, Alpha));
            camera.Anchor = (tx, ty);
            // Walking velocity on screen (art px/s) from the last tick.
            var vx = (store.X[i] - store.PrevX[i]) / EntitySimulation.TICK_SECONDS;
            var vy = (store.Y[i] - store.PrevY[i]) / EntitySimulation.TICK_SECONDS;
            Rig.Locked = tuning.CameraLocked;
            Rig.Frequency = tuning.CameraFrequency;
            Rig.LookAheadSeconds = tuning.LookAheadSeconds;
            var (px, py) = input.Aim && viewportWidth > 0 ? CameraRig.AimPan(aimX, aimY, viewportWidth, viewportHeight) : (0f, 0f);
            var chestY = ty - PLAYER_CHEST_HEIGHT;
            if (!_wasFollowing)
                Rig.Snap(camera, tx, chestY);
            else
                Rig.Follow(camera, tx, chestY, (vx - vy) * (IsoProjection.TILE_WIDTH / 2f), (vx + vy) * (IsoProjection.TILE_HEIGHT / 2f), px / camera.Zoom, py / camera.Zoom, deltaSeconds);
        }
        else
        {
            camera.Anchor = null;
        }

        _wasFollowing = following;
    }
}
