using System.Diagnostics;
using Game.Core;
using Game.Core.Iso;
using Game.Sim;

namespace Game.Client;

/// <summary>
/// Runs the fixed-step simulation from the frame clock: accumulates frame time, steps whole ticks (at most
/// <see cref="MAX_TICKS_PER_FRAME"/>, so a stall never spirals), applies player input before each tick, and
/// exposes the interpolation factor for rendering. Also steers the camera to follow the player.
/// </summary>
internal sealed class SimulationDriver(EntitySimulation sim, EntityId player, PlayerInput input, WorldStats stats)
{
    private const int MAX_TICKS_PER_FRAME = 5;
    private const float FOLLOW_RATE = 12f;
    private const float PLAYER_CHEST_HEIGHT = 20f;

    private float _accumulator;

    /// <summary>How far between the last two ticks the frame is, 0..1.</summary>
    public float Alpha { get; private set; }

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
            var (tx, ty) = IsoProjection.ToScreen(x, y, store.Level[i]);
            var k = 1f - MathF.Exp(-FOLLOW_RATE * deltaSeconds);
            camera.CenterX += (tx - camera.CenterX) * k;
            camera.CenterY += (ty - PLAYER_CHEST_HEIGHT - camera.CenterY) * k;
        }
    }
}
