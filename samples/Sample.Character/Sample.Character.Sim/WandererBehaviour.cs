using Isopixel.Core;
using Isopixel.Sim;

namespace Sample.Character;

/// <summary>
/// The sample's wanderers: every so often (0.5 to 3 s, hashed from the seed, the entity index and the tick) pick one of the
/// eight compass directions or stand still (4 in 12), and choose again on the next tick after bumping into something.
/// </summary>
public sealed class WandererBehaviour : IEntityBehaviour
{
    private const uint THINK_SALT = 0x6a09e667;
    private const int MIN_THINK_TICKS = EntitySimulation.TICK_RATE / 2;
    private const int THINK_SPREAD = EntitySimulation.TICK_RATE * 5 / 2;

    private static readonly (float X, float Y)[] _directions = BuildDirections();

    public void BeforeMove(EntitySimulation sim, int index)
    {
        if (sim.TickNumber >= sim.Store.ThinkAt[index])
            Think(sim, index);
    }

    public void AfterMove(EntitySimulation sim, int index, bool moved)
    {
        var s = sim.Store;
        if (!moved && (s.MoveX[index] != 0 || s.MoveY[index] != 0))
            s.ThinkAt[index] = sim.TickNumber; // bumped into something: choose again next tick
    }

    private static void Think(EntitySimulation sim, int i)
    {
        var s = sim.Store;
        var h = Hashing.Hash2(i, (int)sim.TickNumber, sim.Seed ^ THINK_SALT);
        var choice = (int)(h % 12);
        if (choice >= _directions.Length)
        {
            s.MoveX[i] = 0;
            s.MoveY[i] = 0;
        }
        else
        {
            s.MoveX[i] = _directions[choice].X;
            s.MoveY[i] = _directions[choice].Y;
        }

        s.ThinkAt[i] = sim.TickNumber + MIN_THINK_TICKS + (h >> 8) % THINK_SPREAD;
    }

    /// <summary>The eight compass directions in world axes, normalized.</summary>
    private static (float X, float Y)[] BuildDirections()
    {
        const float d = 0.70710678f;
        return [(1, 0), (-1, 0), (0, 1), (0, -1), (d, d), (-d, d), (d, -d), (-d, -d)];
    }
}
