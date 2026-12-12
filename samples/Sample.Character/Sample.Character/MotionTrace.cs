using System.Globalization;

namespace Sample.Character;

/// <summary>
/// Per-frame camera and player motion on screen for the --tour report, in device pixels. "Jerk" is the change of the per-frame step
/// (second difference): a camera that glides gives small values, a camera that stutters or wobbles gives spikes. Steps that reverse
/// direction while the player keeps walking show as reversals.
/// </summary>
internal sealed class MotionTrace
{
    private readonly List<float> _originX = new(65536);
    private readonly List<float> _originY = new(65536);
    private readonly List<float> _playerX = new(65536);
    private readonly List<float> _playerY = new(65536);

    public void Add(float originX, float originY, float playerScreenX, float playerScreenY)
    {
        _originX.Add(originX);
        _originY.Add(originY);
        _playerX.Add(playerScreenX);
        _playerY.Add(playerScreenY);
    }

    public string Report(int viewportWidth, int viewportHeight)
    {
        var c = CultureInfo.InvariantCulture;
        var (originJerk, originMax, reversals) = Jerk(_originX, _originY);
        var (playerJerk, playerMax, _) = Jerk(_playerX, _playerY);
        var offCentre = 0f;
        for (var i = 0; i < _playerX.Count; i++)
        {
            var dx = _playerX[i] - viewportWidth * 0.5f;
            var dy = _playerY[i] - viewportHeight * 0.5f;
            offCentre = MathF.Max(offCentre, MathF.Sqrt(dx * dx + dy * dy));
        }

        var spikes = new List<string>();
        for (var i = 0; i < playerJerk.Length && spikes.Count < 8; i++)
        {
            if (playerJerk[i] > 4f)
                spikes.Add(string.Create(c, $"{i + 2}:{playerJerk[i]:F1}"));
        }

        return string.Create(c, $"motion: spikes [{string.Join(' ', spikes)}] frames {_originX.Count}, camera jerk px p50 {Percentile(originJerk, 0.5f):F2} p99 {Percentile(originJerk, 0.99f):F2} max {originMax:F2}, reversals {reversals}; player on screen jerk px p50 {Percentile(playerJerk, 0.5f):F2} p99 {Percentile(playerJerk, 0.99f):F2} max {playerMax:F2}; player off centre max {offCentre:F0} px");
    }

    private static (float[] Jerk, float Max, int Reversals) Jerk(List<float> xs, List<float> ys)
    {
        var count = Math.Max(0, xs.Count - 2);
        var jerk = new float[count];
        var max = 0f;
        var reversals = 0;
        for (var i = 0; i < count; i++)
        {
            var ax = xs[i + 2] - 2f * xs[i + 1] + xs[i];
            var ay = ys[i + 2] - 2f * ys[i + 1] + ys[i];
            jerk[i] = MathF.Sqrt(ax * ax + ay * ay);
            max = MathF.Max(max, jerk[i]);
            var sx0 = xs[i + 1] - xs[i];
            var sx1 = xs[i + 2] - xs[i + 1];
            var sy0 = ys[i + 1] - ys[i];
            var sy1 = ys[i + 2] - ys[i + 1];
            if (sx0 * sx1 < 0f || sy0 * sy1 < 0f)
                reversals++;
        }

        return (jerk, max, reversals);
    }

    private static float Percentile(float[] values, float p)
    {
        if (values.Length == 0)
            return 0f;
        var sorted = (float[])values.Clone();
        Array.Sort(sorted);
        return sorted[Math.Min(sorted.Length - 1, (int)(p * sorted.Length))];
    }
}
