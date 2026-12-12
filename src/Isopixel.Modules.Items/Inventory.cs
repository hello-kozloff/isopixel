
namespace Isopixel.Modules.Items;

/// <summary>
/// A fixed number of slots, each holding a stack of one item kind (up to that kind's stack limit). Adding fills partial stacks of the
/// same kind first, then empty slots. Not thread safe; never allocates after construction.
/// </summary>
public sealed class Inventory
{
    private readonly ushort[] _item;
    private readonly int[] _amount;
    private readonly ItemRegistry _items;

    public Inventory(ItemRegistry items, int slots)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(slots, 1);
        _items = items;
        _item = new ushort[slots];
        _amount = new int[slots];
    }

    public int Slots => _item.Length;

    public ushort ItemAt(int slot) => _item[slot];

    public int AmountAt(int slot) => _amount[slot];

    /// <summary>Total of one item kind over all slots.</summary>
    public int CountOf(ushort item)
    {
        var total = 0;
        for (var i = 0; i < _item.Length; i++)
            total += _item[i] == item ? _amount[i] : 0;
        return total;
    }

    /// <summary>Stores what fits; returns how many did not fit.</summary>
    public int Add(ushort item, int amount)
    {
        var max = _items[item].StackMax;
        for (var i = 0; i < _item.Length && amount > 0; i++)
        {
            if (_item[i] != item || _amount[i] >= max)
                continue;
            var moved = Math.Min(amount, max - _amount[i]);
            _amount[i] += moved;
            amount -= moved;
        }

        for (var i = 0; i < _item.Length && amount > 0; i++)
        {
            if (_item[i] != ItemRegistry.NONE)
                continue;
            var moved = Math.Min(amount, max);
            _item[i] = item;
            _amount[i] = moved;
            amount -= moved;
        }

        return amount;
    }

    /// <summary>Takes up to <paramref name="amount"/> out of a slot; returns how many were taken. The slot empties at zero.</summary>
    public int Remove(int slot, int amount)
    {
        var taken = Math.Min(amount, _amount[slot]);
        _amount[slot] -= taken;
        if (_amount[slot] == 0)
            _item[slot] = ItemRegistry.NONE;
        return taken;
    }
}
