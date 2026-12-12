namespace Isopixel.Tests;

/// <summary>
/// Steady-state allocation checks. GetAllocatedBytesForCurrentThread can shift by up to an allocation context (about 8 KB) when a GC
/// triggered by tests running in parallel lands inside the measured window, so the body is measured a few times and the smallest
/// count is reported: code that really allocates does so on every attempt.
/// </summary>
internal static class Allocations
{
    public static long Fewest(Action body, int attempts = 5)
    {
        body(); // warm up
        var fewest = long.MaxValue;
        for (var i = 0; i < attempts && fewest != 0; i++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            body();
            fewest = Math.Min(fewest, GC.GetAllocatedBytesForCurrentThread() - before);
        }

        return fewest;
    }
}
