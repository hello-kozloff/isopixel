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
    private const int MAX_TICKS_PER_FRAME = 5;
    private const float FOLLOW_RATE = 12f;
    private const float PLAYER_CHEST_HEIGHT = 20f;

    private float _accumulator;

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

    /// <summary>
    /// Refreshes <see cref="Visibility"/> and returns the highest level to draw: while the player stands under a ceiling
    /// (inside a building) levels above theirs are hidden so roofs and upper floors do not cover them; outside, everything is drawn.
    /// The structure map relabels when the player changes chunk or level or a chunk around them changes; the room is taken again
    /// whenever the player changes cell or the map relabels.
    /// </summary>
    public int UpdateVisibility(WorldMap world, float deltaSeconds)
    {
        var store = sim.Store;
        if (!input.Follow || !store.IsAlive(player))
        {
            Visibility.Disable();
            Cutaway.Clear();
            Cutaway.StubHeight = tuning.CutawayStub;
            Cutaway.Step(deltaSeconds, tuning.CutawaySeconds);
            _lastX = int.MinValue;
            return Chunk.LEVELS - 1;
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
        if (relabelled || x != _lastX || y != _lastY || level != _lastLevel || facing != _lastFacing || tuning.Cutaway != _lastCutaway)
        {
            Visibility.Update(world, Structure, x, y, level);
            if (tuning.Cutaway)
                Cutaway.Update(world, Structure, x, y, level, Facing8.Dx(facing), Facing8.Dy(facing));
            else
                Cutaway.Clear();
            (_lastX, _lastY, _lastLevel, _lastFacing, _lastCutaway) = (x, y, level, facing, tuning.Cutaway);
        }

        Cutaway.StubHeight = tuning.CutawayStub;
        Cutaway.Step(deltaSeconds, tuning.CutawaySeconds);
        return tuning.LevelCut && world.HasCeiling(x, y, level) ? level : Chunk.LEVELS - 1;
    }

    /// <summary>The player's screen spot for the occlusion hole; null without a followed player (free camera) or when switched off with O.</summary>
    public PlayerOccluder? Occluder()
    {
        var store = sim.Store;
        if (!input.Follow || !input.Occlusion || !tuning.Hole || !store.IsAlive(player))
            return null;
        var i = player.Index;
        var x = store.PrevX[i] + (store.X[i] - store.PrevX[i]) * Alpha;
        var y = store.PrevY[i] + (store.Y[i] - store.PrevY[i]) * Alpha;
        return PlayerOccluder.At(x, y, store.Level[i] + store.Lift[i], store.Level[i]) with { HoleRadius = tuning.HoleRadius, CoreAlpha = tuning.HoleMinAlpha };
    }

    public void Advance(float deltaSeconds, IsoCamera camera)
    {
        input.Update();
        _accumulator += deltaSeconds;
        var ticks = 0;
        while (_accumulator >= EntitySimulation.TICK_SECONDS && ticks < MAX_TICKS_PER_FRAME)
        {
            sim.SetIntent(player, input.Intent.X, input.Intent.Y);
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
        if (input.Follow && store.IsAlive(player))
        {
            var i = player.Index;
            var x = store.PrevX[i] + (store.X[i] - store.PrevX[i]) * Alpha;
            var y = store.PrevY[i] + (store.Y[i] - store.PrevY[i]) * Alpha;
            var (tx, ty) = IsoProjection.ToScreen(x, y, store.Level[i] + store.Lift[i]);
            var k = 1f - MathF.Exp(-FOLLOW_RATE * deltaSeconds);
            camera.CenterX += (tx - camera.CenterX) * k;
            camera.CenterY += (ty - PLAYER_CHEST_HEIGHT - camera.CenterY) * k;
        }
    }
}
