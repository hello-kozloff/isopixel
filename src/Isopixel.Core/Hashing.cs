using System.Runtime.CompilerServices;

namespace Isopixel.Core;

/// <summary>Stateless integer hashing for deterministic procedural content: same inputs, same output on every platform.</summary>
public static class Hashing
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint Hash2(int x, int y, uint seed)
    {
        var h = (uint)x * 374761393u + (uint)y * 668265263u + seed * 2246822519u;
        h = (h ^ (h >> 13)) * 1274126177u;
        return h ^ (h >> 16);
    }

    /// <summary>Hash mapped to [0, 1).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Unit(int x, int y, uint seed) => (Hash2(x, y, seed) >> 8) * (1f / (1 << 24));
}
