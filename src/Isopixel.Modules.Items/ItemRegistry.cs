using Isopixel.Core.Content;

namespace Isopixel.Modules.Items;

/// <summary>An item kind as the content file defines it. <see cref="Id"/> is stable (saves store it); <see cref="StackMax"/> is how many fit in one inventory slot.</summary>
public sealed record ItemDef(ushort Id, string Name, string Sprite, int StackMax);

/// <summary>
/// Table of item definitions, same schema rules as the tile registry: id 0 means no item, an entry's <c>"id"</c> is stable and may leave gaps,
/// without one it is the previous id plus one. Parses a JSON text (no I/O here):
/// <c>{ "schema": 1, "items": [ { "id"?, "name", "sprite"?, "stack"? } ] }</c>; <c>stack</c> defaults to 1.
/// Unknown properties and a missing or other schema version are errors (<see cref="ContentException"/>).
/// </summary>
public sealed class ItemRegistry
{
    public const ushort NONE = 0;

    private static readonly string[] _properties = ["id", "name", "sprite", "stack"];

    private readonly ItemDef?[] _defs;
    private readonly Dictionary<string, ushort> _byName = new(StringComparer.Ordinal);

    private ItemRegistry(ItemDef?[] defs, string source)
    {
        _defs = defs;
        foreach (var def in defs)
        {
            if (def is not null && !_byName.TryAdd(def.Name, def.Id))
                throw new ContentException(source, "", $"duplicate item name '{def.Name}'");
        }
    }

    /// <summary>The highest valid id.</summary>
    public int Count => _defs.Length;

    public ItemDef this[ushort id] => IsDefined(id) ? _defs[id - 1]! : throw new ArgumentOutOfRangeException(nameof(id), id, "No such item id");

    public bool IsDefined(int id) => id >= 1 && id <= _defs.Length && _defs[id - 1] is not null;

    public ushort IdOf(string name) => _byName.TryGetValue(name, out var id) ? id : throw new KeyNotFoundException($"No item named '{name}'");

    public static ItemRegistry Parse(string json, string source)
    {
        using var document = JsonContent.Parse(json, source);
        var root = document.RootElement;
        JsonContent.RequireRoot(root, source, "items");
        var items = JsonContent.RequireArray(root, "items", source);

        var parsed = new List<ItemDef>(items.GetArrayLength());
        var nextId = 1;
        var index = 0;
        foreach (var element in items.EnumerateArray())
        {
            var entry = ContentException.EntryOf("items", index);
            JsonContent.RequireObject(element, source, entry);
            var name = JsonContent.RequiredString(element, "name", source, entry);
            entry = ContentException.EntryOf("items", index, name);
            JsonContent.RejectUnknown(element, source, entry, _properties);
            var id = JsonContent.GetInt(element, "id", nextId, source, entry);
            if (id is < 1 or >= ushort.MaxValue)
                throw new ContentException(source, entry, $"id {id} is outside 1..65534");
            nextId = id + 1;
            var sprite = JsonContent.OptionalString(element, "sprite", name, source, entry) ?? name;
            var stack = JsonContent.GetInt(element, "stack", 1, source, entry);
            if (stack is < 1 or > 999)
                throw new ContentException(source, entry, $"stack {stack} is outside 1..999");
            parsed.Add(new ItemDef((ushort)id, name, sprite, stack));
            index++;
        }

        var highest = 0;
        foreach (var def in parsed)
            highest = Math.Max(highest, def.Id);
        var defs = new ItemDef?[highest];
        foreach (var def in parsed)
        {
            if (defs[def.Id - 1] is { } other)
                throw new ContentException(source, "", $"items '{other.Name}' and '{def.Name}' share id {def.Id}");
            defs[def.Id - 1] = def;
        }

        return new ItemRegistry(defs, source);
    }
}
