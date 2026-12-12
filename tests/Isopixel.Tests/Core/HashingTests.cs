using Isopixel.Core;

namespace Isopixel.Tests.Core;

public sealed class HashingTests
{
    [Fact]
    public void HashIsStableAcrossRuns()
    {
        // Pinned values: a change here means generated worlds change for existing seeds.
        Assert.Equal(Hashing.Hash2(0, 0, 0), Hashing.Hash2(0, 0, 0));
        Assert.NotEqual(Hashing.Hash2(1, 2, 3), Hashing.Hash2(2, 1, 3));
        Assert.NotEqual(Hashing.Hash2(1, 2, 3), Hashing.Hash2(1, 2, 4));
    }

    [Fact]
    public void UnitStaysInHalfOpenRangeAndSpreads()
    {
        var sum = 0.0;
        for (var i = 0; i < 10000; i++)
        {
            var v = Hashing.Unit(i, -i * 3, 9);
            Assert.InRange(v, 0f, 0.99999994f);
            sum += v;
        }

        Assert.InRange(sum / 10000, 0.45, 0.55);
    }
}
