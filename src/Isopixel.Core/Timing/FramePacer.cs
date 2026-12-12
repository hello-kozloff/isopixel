namespace Isopixel.Core.Timing;

/// <summary>
/// Turns measured frame periods into the time step the game advances by. With vsync the display shows frames at whole multiples of its
/// refresh interval, but the measured period jitters around them (OS wake-up, the timestamp taken before the swapchain wait), and feeding
/// that jitter to the simulation, the interpolation and the camera makes motion uneven. A period within <see cref="TOLERANCE"/> of 1..4
/// refresh intervals becomes that many intervals; the difference is kept and paid back 1 percent per frame (a 1 ms jitter moves a step by
/// 0.01 ms), so game time does not drift from the wall clock. The interval is learned from the periods themselves (no display query): a running average of
/// the periods close to it, re-seeded when the periods stop matching (another display, vsync off). Pure CPU, no allocation.
/// </summary>
public sealed class FramePacer
{
    /// <summary>How far (as a share of the interval) a period may be from a multiple of it and still be snapped.</summary>
    public const float TOLERANCE = 0.15f;

    private const float LEARN_RATE = 0.005f;
    private const int RESEED_AFTER = 16;
    private const int MAX_MULTIPLE = 4;
    private const double PAYBACK = 0.01;

    private double _residual;
    private int _misses;
    private int _learned;

    /// <summary>The refresh interval learned so far in seconds, 0 before the first period.</summary>
    public double Interval { get; private set; }

    /// <summary>The time step for a frame that took <paramref name="measuredSeconds"/>.</summary>
    public double Step(double measuredSeconds)
    {
        if (!(measuredSeconds > 0))
            return 0;
        if (Interval <= 0)
        {
            Interval = measuredSeconds;
            _learned = 1;
            return measuredSeconds;
        }

        var multiple = Math.Round(measuredSeconds / Interval);
        if (multiple < 1 || multiple > MAX_MULTIPLE || Math.Abs(measuredSeconds - multiple * Interval) > TOLERANCE * Interval)
        {
            if (++_misses >= RESEED_AFTER)
            {
                Interval = measuredSeconds;
                _misses = 0;
                _learned = 1;
            }

            _residual = 0;
            return measuredSeconds;
        }

        _misses = 0;
        if (multiple == 1)
        {
            // A plain average of the first periods, then a slow running average.
            _learned++;
            Interval += (measuredSeconds - Interval) * Math.Max(LEARN_RATE, 1.0 / _learned);
        }
        var step = multiple * Interval;
        _residual += measuredSeconds - step;
        var payback = _residual * PAYBACK;
        _residual -= payback;
        return step + payback;
    }
}
