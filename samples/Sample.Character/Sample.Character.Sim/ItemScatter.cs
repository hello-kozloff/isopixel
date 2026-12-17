using Isopixel.Core;
using Isopixel.Sim;
using Isopixel.Modules.Items;

namespace Sample.Character;

/// <summary>Seeded placement of loose items on free ground: a pure function of the seed, the item table and the world tiles.</summary>
public static class ItemScatter
{
    private const uint SALT = 0x3c6ef372;

    /// <summary>
    /// Tries one item per cell of the square of <paramref name="radius"/> tiles around the centre with chance <paramref name="percent"/>,
    /// on cells a person can stand in (level 0 and, for roofed floors, level 1 and up are tried too), as entities of <paramref name="stackDef"/>.
    /// Returns how many stacks were created.
    /// </summary>
    public static int Around(EntitySimulation sim, ushort stackDef, ItemRegistry items, int centerX, int centerY, int radius, int percent, uint seed)
    {
        var created = 0;
        for (var y = centerY - radius; y <= centerY + radius; y++)
        {
            for (var x = centerX - radius; x <= centerX + radius; x++)
            {
                var h = Hashing.Hash2(x, y, seed ^ SALT);
                if (h % 100 >= percent)
                    continue;
                for (var level = 0; level < 2; level++)
                {
                    if (!sim.Standable(x, y, level) || sim.IsBlocked(x + 0.5f, y + 0.5f, level))
                        continue;
                    var item = (ushort)(1 + (h >> 8) % (uint)items.Count);
                    if (!items.IsDefined(item))
                        break;
                    var amount = 1 + (int)((h >> 16) % (uint)Math.Min(3, items[item].StackMax));
                    sim.Store.CreateItem(stackDef, item, amount, x + 0.5f, y + 0.5f, level);
                    created++;
                    break;
                }
            }
        }

        return created;
    }
}
