using Isopixel.World;

namespace Isopixel.Modules.FogOfWar;

/// <summary>
/// Which cells the player has ever seen, per level (M7.5 fog of war; saved in M9). A torus of 8x8 chunk slots per level, each slot
/// tagged with the chunk it holds: marking a cell of another chunk in a slot forgets the old one, so memory stays bounded and needs no
/// allocation. Pure CPU, deterministic.
/// </summary>
public sealed class SeenMemory
{
    private const int SLOTS = 8;
    private const int WORDS_PER_SLOT = Chunk.SIZE * Chunk.SIZE / 64;

    private readonly ulong[] _bits = new ulong[Chunk.LEVELS * SLOTS * SLOTS * WORDS_PER_SLOT];
    private readonly int[] _tagX = new int[Chunk.LEVELS * SLOTS * SLOTS];
    private readonly int[] _tagY = new int[Chunk.LEVELS * SLOTS * SLOTS];
    private readonly bool[] _used = new bool[Chunk.LEVELS * SLOTS * SLOTS];

    /// <summary>Bumped whenever a cell becomes seen for the first time.</summary>
    public int Version { get; private set; }

    public void Mark(int x, int y, int level)
    {
        if ((uint)level >= Chunk.LEVELS)
            return;
        var slot = Slot(x, y, level);
        var cx = x >> Chunk.SHIFT;
        var cy = y >> Chunk.SHIFT;
        if (!_used[slot] || _tagX[slot] != cx || _tagY[slot] != cy)
        {
            Array.Clear(_bits, slot * WORDS_PER_SLOT, WORDS_PER_SLOT);
            (_tagX[slot], _tagY[slot], _used[slot]) = (cx, cy, true);
        }

        var bit = (y & Chunk.MASK) << Chunk.SHIFT | (x & Chunk.MASK);
        ref var word = ref _bits[slot * WORDS_PER_SLOT + (bit >> 6)];
        var mask = 1UL << (bit & 63);
        if ((word & mask) == 0)
        {
            word |= mask;
            Version++;
        }
    }

    public bool IsSeen(int x, int y, int level)
    {
        if ((uint)level >= Chunk.LEVELS)
            return false;
        var slot = Slot(x, y, level);
        if (!_used[slot] || _tagX[slot] != x >> Chunk.SHIFT || _tagY[slot] != y >> Chunk.SHIFT)
            return false;
        var bit = (y & Chunk.MASK) << Chunk.SHIFT | (x & Chunk.MASK);
        return (_bits[slot * WORDS_PER_SLOT + (bit >> 6)] & (1UL << (bit & 63))) != 0;
    }

    public void Clear()
    {
        Array.Clear(_used);
        Version++;
    }

    private static int Slot(int x, int y, int level) => (level * SLOTS + ((y >> Chunk.SHIFT) & (SLOTS - 1))) * SLOTS + ((x >> Chunk.SHIFT) & (SLOTS - 1));
}
