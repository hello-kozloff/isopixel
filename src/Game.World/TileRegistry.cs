using System.Text.Json;

namespace Game.World;

/// <summary>
/// Table of tile definitions. Ids follow file order starting at 1; id <see cref="EMPTY"/> (0) means no tile.
/// Parses a JSON text (no I/O here): <c>{ "tiles": [ { "name", "sprite", "offsetY"?, "layer"?, "solid"? } ] }</c>.
/// </summary>
public sealed class TileRegistry
{
    public const ushort EMPTY = 0;

    private readonly TileDef[] _defs;
    private readonly Dictionary<string, ushort> _byName = new(StringComparer.Ordinal);

    private TileRegistry(TileDef[] defs)
    {
        _defs = defs;
        foreach (var def in defs)
        {
            if (!_byName.TryAdd(def.Name, def.Id))
                throw new FormatException($"Duplicate tile name '{def.Name}'");
        }
    }

    /// <summary>Number of defined tiles (highest valid id).</summary>
    public int Count => _defs.Length;

    public TileDef this[ushort id] => id >= 1 && id <= _defs.Length ? _defs[id - 1] : throw new ArgumentOutOfRangeException(nameof(id), id, "No such tile id");

    public ushort IdOf(string name) => _byName.TryGetValue(name, out var id) ? id : throw new KeyNotFoundException($"No tile named '{name}'");

    public static TileRegistry Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        if (!document.RootElement.TryGetProperty("tiles", out var tiles) || tiles.ValueKind != JsonValueKind.Array)
            throw new FormatException("Tile file needs a 'tiles' array");

        var count = tiles.GetArrayLength();
        if (count >= ushort.MaxValue)
            throw new FormatException("Too many tiles for 16-bit ids");

        var defs = new TileDef[count];
        var index = 0;
        foreach (var element in tiles.EnumerateArray())
        {
            var name = Required(element, "name", index);
            var sprite = element.TryGetProperty("sprite", out var spriteElement) ? spriteElement.GetString() ?? name : name;
            var offsetY = element.TryGetProperty("offsetY", out var offsetElement) ? offsetElement.GetInt32() : 0;
            var layer = element.TryGetProperty("layer", out var layerElement) ? layerElement.GetInt32() : 0;
            if (layer is < 0 or > 15)
                throw new FormatException($"Tile '{name}': layer {layer} is outside 0..15");
            var solid = element.TryGetProperty("solid", out var solidElement) && solidElement.GetBoolean();
            defs[index] = new TileDef((ushort)(index + 1), name, sprite, offsetY, layer, solid);
            index++;
        }

        return new TileRegistry(defs);
    }

    private static string Required(JsonElement element, string property, int index) =>
        element.TryGetProperty(property, out var value) && value.GetString() is { Length: > 0 } text
            ? text
            : throw new FormatException($"Tile #{index} has no '{property}'");
}
