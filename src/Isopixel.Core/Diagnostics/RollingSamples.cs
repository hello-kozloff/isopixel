namespace Isopixel.Core.Diagnostics;

/// <summary>
/// Fixed-capacity ring buffer of float samples (frame times, tick times) with summary statistics.
/// Allocates only in the constructor: <see cref="Add"/> and the statistics do not allocate.
/// </summary>
public sealed class RollingSamples
{
    private readonly float[] _samples;
    private readonly float[] _scratch;
    private int _next;
    private int _count;

    public RollingSamples(int capacity)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
        _samples = new float[capacity];
        _scratch = new float[capacity];
    }

    public int Capacity => _samples.Length;

    public int Count => _count;

    /// <summary>
    /// Samples in storage order. Once the buffer has wrapped, the oldest sample is at
    /// <see cref="OldestIndex"/>, which is the offset a ring-aware plot needs.
    /// </summary>
    public ReadOnlySpan<float> Values => _samples.AsSpan(0, _count);

    public int OldestIndex => _count < _samples.Length ? 0 : _next;

    public float Last => _count == 0 ? 0f : _samples[(_next - 1 + _samples.Length) % _samples.Length];

    public void Add(float value)
    {
        _samples[_next] = value;
        _next = (_next + 1) % _samples.Length;
        if (_count < _samples.Length)
            _count++;
    }

    public void Clear()
    {
        _next = 0;
        _count = 0;
    }

    public float Average()
    {
        if (_count == 0)
            return 0f;

        var sum = 0d;
        foreach (var sample in Values)
            sum += sample;
        return (float)(sum / _count);
    }

    public float Max()
    {
        if (_count == 0)
            return 0f;

        var max = float.MinValue;
        foreach (var sample in Values)
            max = MathF.Max(max, sample);
        return max;
    }

    /// <summary>Nearest-rank percentile, <paramref name="fraction"/> in [0, 1].</summary>
    public float Percentile(float fraction)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(fraction, 0f);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(fraction, 1f);
        if (_count == 0)
            return 0f;

        var sorted = _scratch.AsSpan(0, _count);
        Values.CopyTo(sorted);
        sorted.Sort();
        var rank = (int)MathF.Ceiling(fraction * _count) - 1;
        return sorted[Math.Clamp(rank, 0, _count - 1)];
    }
}
