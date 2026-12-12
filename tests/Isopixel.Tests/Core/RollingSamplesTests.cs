using Isopixel.Core.Diagnostics;

namespace Isopixel.Tests.Core;

public sealed class RollingSamplesTests
{
    [Fact]
    public void EmptyBufferReportsZeros()
    {
        var samples = new RollingSamples(4);

        Assert.Equal(0, samples.Count);
        Assert.Equal(0f, samples.Average());
        Assert.Equal(0f, samples.Max());
        Assert.Equal(0f, samples.Percentile(0.99f));
        Assert.Equal(0f, samples.Last);
    }

    [Fact]
    public void StatisticsCoverOnlyTheLatestCapacitySamples()
    {
        var samples = new RollingSamples(4);
        foreach (var value in (ReadOnlySpan<float>)[100f, 1f, 2f, 3f, 4f])
            samples.Add(value);

        Assert.Equal(4, samples.Count);
        Assert.Equal(2.5f, samples.Average());
        Assert.Equal(4f, samples.Max());
        Assert.Equal(4f, samples.Last);
    }

    [Fact]
    public void OldestIndexPointsAtTheOldestSampleAfterWrap()
    {
        var samples = new RollingSamples(3);
        samples.Add(1f);
        samples.Add(2f);
        Assert.Equal(0, samples.OldestIndex);

        samples.Add(3f);
        samples.Add(4f); // Overwrites 1, the oldest is now 2 at index 1.

        Assert.Equal(1, samples.OldestIndex);
        Assert.Equal(2f, samples.Values[samples.OldestIndex]);
    }

    [Theory]
    [InlineData(0.0f, 1f)]
    [InlineData(0.5f, 50f)]
    [InlineData(0.99f, 99f)]
    [InlineData(1.0f, 100f)]
    public void PercentileUsesNearestRank(float fraction, float expected)
    {
        var samples = new RollingSamples(100);
        for (var i = 100; i >= 1; i--)
            samples.Add(i);

        Assert.Equal(expected, samples.Percentile(fraction));
    }

    [Fact]
    public void SteadyStateUseDoesNotAllocate()
    {
        var samples = new RollingSamples(240);
        Exercise(samples); // Warm up: JIT and tiering.

        var before = GC.GetAllocatedBytesForCurrentThread();
        Exercise(samples);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(0, allocated);

        static void Exercise(RollingSamples samples)
        {
            for (var i = 0; i < 1000; i++)
            {
                samples.Add(i % 17);
                _ = samples.Average();
                _ = samples.Max();
                _ = samples.Percentile(0.99f);
            }
        }
    }
}
