namespace Isopixel.Sim;

/// <summary>
/// Walks an entity along a list of waypoints by steering its movement intent straight at the next one, easing off within the last
/// two ticks of a waypoint so it does not orbit it. A waypoint the walker stops making progress toward for <see cref="STUCK_SECONDS"/>
/// is skipped and counted. Used for the scripted town tour (captures, camera measurements) and headless walk-through tests.
/// Deterministic; allocates only the reached-tick list.
/// </summary>
public sealed class WaypointWalker((float X, float Y)[] waypoints)
{
    /// <summary>Distance (tiles) at which a waypoint counts as reached.</summary>
    public const float ARRIVAL = 0.12f;
    public const float STUCK_SECONDS = 2f;

    private int _next;
    private int _steps;
    private float _stuck;
    private float _lastX = float.NaN;
    private float _lastY;

    public bool Done => _next >= waypoints.Length;

    /// <summary>Index of the waypoint walked to.</summary>
    public int Next => _next;

    /// <summary>Waypoints skipped because the walker got stuck (0 on a good route).</summary>
    public List<int> Skipped { get; } = [];

    /// <summary>Step (call of <see cref="Steer"/>) at which each waypoint was reached.</summary>
    public List<int> Reached { get; } = [];

    /// <summary>The movement intent in world axes (length at most 1) toward the next waypoint from (x, y); 0 when done.</summary>
    public (float X, float Y) Steer(float x, float y, float deltaSeconds, float speed = EntitySimulation.PLAYER_SPEED)
    {
        _steps++;
        while (_next < waypoints.Length)
        {
            var (wx, wy) = waypoints[_next];
            var dx = wx - x;
            var dy = wy - y;
            var distance = MathF.Sqrt(dx * dx + dy * dy);
            if (distance > ARRIVAL)
            {
                _stuck = MathF.Abs(x - _lastX) + MathF.Abs(y - _lastY) < 1e-4f ? _stuck + deltaSeconds : 0f;
                (_lastX, _lastY) = (x, y);
                if (_stuck > STUCK_SECONDS)
                {
                    Skipped.Add(_next);
                    _next++;
                    _stuck = 0f;
                    continue;
                }

                var scale = MathF.Min(1f, distance / (speed * EntitySimulation.TICK_SECONDS * 2f)) / distance;
                return (dx * scale, dy * scale);
            }

            Reached.Add(_steps);
            _next++;
            _stuck = 0f;
        }

        return (0f, 0f);
    }
}
