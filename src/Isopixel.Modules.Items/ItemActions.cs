using Isopixel.Core;
using Isopixel.Sim;

namespace Isopixel.Modules.Items;

/// <summary>
/// Picking item stacks up into an inventory and dropping them (moved verbatim from EntitySimulation in E0). Items are entities of
/// the immobile definition <c>stackDef</c> (the game's item stack definition) with the store's item columns; these rules only use the public <see cref="EntityStore"/>.
/// </summary>
public static class ItemActions
{
    /// <summary>
    /// Picks up the nearest item stack within <paramref name="radius"/> tiles of an entity on its level into an inventory. A stack that does not
    /// fit entirely stays on the ground with what is left. Returns the item kind taken (0 when nothing was in reach or nothing fit).
    /// </summary>
    public static ushort PickUp(EntitySimulation sim, ushort stackDef, EntityId actor, Inventory inventory, float radius, out int taken)
    {
        taken = 0;
        if (!sim.Store.IsAlive(actor))
            return ItemRegistry.NONE;
        var s = sim.Store;
        var a = actor.Index;
        var best = -1;
        var bestDistance = radius * radius;
        for (var i = 0; i < s.HighWater; i++)
        {
            if (!s.IsAliveAt(i) || s.Def[i] != stackDef || s.Level[i] != s.Level[a])
                continue;
            var dx = s.X[i] - s.X[a];
            var dy = s.Y[i] - s.Y[a];
            var distance = dx * dx + dy * dy;
            if (distance <= bestDistance)
            {
                best = i;
                bestDistance = distance;
            }
        }

        if (best < 0)
            return ItemRegistry.NONE;
        var item = s.Item[best];
        var left = inventory.Add(item, s.Amount[best]);
        taken = s.Amount[best] - left;
        if (left == 0)
            sim.Store.Destroy(new EntityId(best, s.GenerationAt(best)));
        else
            s.Amount[best] = left;
        return taken > 0 ? item : ItemRegistry.NONE;
    }

    /// <summary>Drops up to <paramref name="amount"/> of a slot at the entity's feet. Returns how many were dropped.</summary>
    public static int Drop(EntitySimulation sim, ushort stackDef, EntityId actor, Inventory inventory, int slot, int amount)
    {
        if (!sim.Store.IsAlive(actor) || inventory.ItemAt(slot) == ItemRegistry.NONE)
            return 0;
        var item = inventory.ItemAt(slot);
        var dropped = inventory.Remove(slot, amount);
        if (dropped > 0)
            sim.Store.CreateItem(stackDef, item, dropped, sim.Store.X[actor.Index], sim.Store.Y[actor.Index], sim.Store.Level[actor.Index]);
        return dropped;
    }
}
