using System.Diagnostics;
using Isopixel.Core;
using Isopixel.Core.Iso;
using Isopixel.Render;
using Isopixel.Sim;
using Isopixel.World;
using Isopixel.Modules.CharacterCamera;
using Isopixel.Modules.BuildingInteriors;
using Isopixel.Modules.CharacterVisibility;
using Isopixel.Runtime;

namespace Sample.Character;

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

    /// <summary>The visibility pipeline around the player (structure, vision, view cut, cutaway, sight, fades).</summary>
    public VisibilitySystem Visibility { get; } = new(tiles, sim.Store.Capacity);

    /// <summary>
    /// Runs the visibility pipeline for the followed player and returns the view cut to draw with; without a followed player (free
    /// camera) everything is switched off and drawn.
    /// </summary>
    public ViewCut UpdateVisibility(WorldMap world, float deltaSeconds)
    {
        var store = sim.Store;
        if (!input.Follow)
        {
            Visibility.Disable(store, player, tuning, deltaSeconds);
            return Visibility.View;
        }

        var view = Visibility.Update(world, store, player, tuning, deltaSeconds);
        if (Visibility.RelabelMs >= 0f)
            stats.RelabelMs.Add(Visibility.RelabelMs);
        if (Visibility.VisionMs >= 0f)
        {
            stats.VisionMs.Add(Visibility.VisionMs);
            stats.VisionRecomputes = Visibility.Vision.Recomputes;
        }

        if (Visibility.SightMs >= 0f)
            stats.SightMs.Add(Visibility.SightMs);
        return view;
    }

    /// <summary>The player's screen spot for the occlusion hole; null without a followed player (free camera) or when switched off with O.</summary>
    public SeeThroughHole? Occluder()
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
