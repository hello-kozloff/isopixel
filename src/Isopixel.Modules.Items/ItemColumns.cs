using Isopixel.Core;
using Isopixel.Sim;

namespace Isopixel.Modules.Items;

/// <summary>
/// The Items module's columns on the entity store: for entities of the item stack definition <see cref="Def"/>, the item kind
/// (<see cref="Item"/>, an id of the <see cref="ItemRegistry"/>) and how many lie in the stack (<see cref="Amount"/>). Register once,
/// before the first entity is created.
/// </summary>
public sealed class ItemColumns
{
    public const string ITEM_COLUMN = "items.item";
    public const string AMOUNT_COLUMN = "items.amount";

    private ItemColumns(EntityStore store, ushort def)
    {
        Store = store;
        Def = def;
        Item = store.AddColumn<ushort>(ITEM_COLUMN);
        Amount = store.AddColumn<int>(AMOUNT_COLUMN);
    }

    public EntityStore Store { get; }

    /// <summary>The entity definition of item stacks (an immobile definition).</summary>
    public ushort Def { get; }

    /// <summary>The item kind per slot; 0 for entities that are not stacks.</summary>
    public ushort[] Item { get; }

    /// <summary>How many items lie in the stack, per slot.</summary>
    public int[] Amount { get; }

    /// <summary>Registers the columns on <paramref name="store"/> for stacks of definition <paramref name="def"/>.</summary>
    public static ItemColumns Register(EntityStore store, ushort def) => new(store, def);

    /// <summary>Whether slot <paramref name="index"/> holds a live item stack.</summary>
    public bool IsStack(int index) => Store.IsAliveAt(index) && Store.Def[index] == Def;

    /// <summary>Drops a stack of items at a position (items never collide, so any position is fine).</summary>
    public EntityId CreateItem(ushort item, int amount, float x, float y, int level)
    {
        var id = Store.Create(Def, x, y, level);
        Item[id.Index] = item;
        Amount[id.Index] = amount;
        return id;
    }
}
