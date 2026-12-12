using System.Text.Json;

namespace Isopixel.World;

/// <summary>
/// Table of tile definitions; id <see cref="EMPTY"/> (0) means no tile. An entry's <c>"id"</c> is its stable id (saves store it, so
/// never renumber); without one it takes the previous entry's id plus one (the first gets 1). Ids may have gaps.
/// Parses a JSON text (no I/O here): <c>{ "tiles": [ { "id"?, "name", "sprite", "offsetY"?, "layer"?, "solid"?, "water"?, "kind"?: "floor" | "wall" | "stairs",
/// "spriteWest"? (walls), "post"? (walls), "transparent"? (walls that let sight through), "climb"?: "+x" | "-x" | "+y" | "-y" (stairs),
/// "step"?, "steps"? (stairs: cell step of a flight of steps cells that climbs one level, default 0 of 1),
/// "opening"?: { "left", "right", "bottom", "top" } (walls: the window or doorway the cutaway outlines, see <see cref="WallOpening"/>) } ] }</c>.
/// </summary>
public sealed class TileRegistry
{
    public const ushort EMPTY = 0;

    private readonly TileDef?[] _defs;
    private readonly Dictionary<string, ushort> _byName = new(StringComparer.Ordinal);

    private TileRegistry(TileDef?[] defs)
    {
        _defs = defs;
        foreach (var def in defs)
        {
            if (def is null)
                continue;
            if (!_byName.TryAdd(def.Name, def.Id))
                throw new FormatException($"Duplicate tile name '{def.Name}'");
        }
    }

    /// <summary>The highest valid id (equal to the number of tiles when ids have no gaps).</summary>
    public int Count => _defs.Length;

    public TileDef this[ushort id] => IsDefined(id) ? _defs[id - 1]! : throw new ArgumentOutOfRangeException(nameof(id), id, "No such tile id");

    /// <summary>Whether a tile has this id (false for 0 and for gaps).</summary>
    public bool IsDefined(int id) => id >= 1 && id <= _defs.Length && _defs[id - 1] is not null;

    public ushort IdOf(string name) => _byName.TryGetValue(name, out var id) ? id : throw new KeyNotFoundException($"No tile named '{name}'");

    public static TileRegistry Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        if (!document.RootElement.TryGetProperty("tiles", out var tiles) || tiles.ValueKind != JsonValueKind.Array)
            throw new FormatException("Tile file needs a 'tiles' array");

        var count = tiles.GetArrayLength();
        if (count >= ushort.MaxValue)
            throw new FormatException("Too many tiles for 16-bit ids");

        var parsed = new List<TileDef>(count);
        var index = 0;
        var nextId = 1;
        foreach (var element in tiles.EnumerateArray())
        {
            var name = Required(element, "name", index);
            var id = element.TryGetProperty("id", out var idElement) ? idElement.GetInt32() : nextId;
            if (id is < 1 or >= ushort.MaxValue)
                throw new FormatException($"Tile '{name}': id {id} is outside 1..65534");
            nextId = id + 1;
            var sprite = element.TryGetProperty("sprite", out var spriteElement) ? spriteElement.GetString() ?? name : name;
            var offsetY = element.TryGetProperty("offsetY", out var offsetElement) ? offsetElement.GetInt32() : 0;
            var layer = element.TryGetProperty("layer", out var layerElement) ? layerElement.GetInt32() : 0;
            if (layer is < 0 or > 15)
                throw new FormatException($"Tile '{name}': layer {layer} is outside 0..15");
            var solid = element.TryGetProperty("solid", out var solidElement) && solidElement.GetBoolean();
            var water = element.TryGetProperty("water", out var waterElement) && waterElement.GetBoolean();
            var post = element.TryGetProperty("post", out var postElement) && postElement.GetBoolean();
            var transparent = element.TryGetProperty("transparent", out var transparentElement) && transparentElement.GetBoolean();
            var kind = element.TryGetProperty("kind", out var kindElement)
                ? kindElement.GetString() switch
                {
                    "floor" => TileKind.Floor,
                    "wall" => TileKind.Wall,
                    "stairs" => TileKind.Stairs,
                    var other => throw new FormatException($"Tile '{name}': unknown kind '{other}'"),
                }
                : TileKind.Floor;
            var spriteWest = element.TryGetProperty("spriteWest", out var westElement) ? westElement.GetString() : null;
            if (kind == TileKind.Wall && spriteWest is null)
                throw new FormatException($"Wall '{name}' needs a spriteWest");
            var climbX = 0;
            var climbY = 0;
            if (kind == TileKind.Stairs)
            {
                (climbX, climbY) = (element.TryGetProperty("climb", out var climbElement) ? climbElement.GetString() : null) switch
                {
                    "+x" => (1, 0),
                    "-x" => (-1, 0),
                    "+y" => (0, 1),
                    "-y" => (0, -1),
                    _ => throw new FormatException($"Stairs '{name}' needs climb \"+x\", \"-x\", \"+y\" or \"-y\""),
                };
            }

            var step = 0;
            var steps = 1;
            if (kind == TileKind.Stairs)
            {
                step = element.TryGetProperty("step", out var stepElement) ? stepElement.GetInt32() : 0;
                steps = element.TryGetProperty("steps", out var stepsElement) ? stepsElement.GetInt32() : 1;
                if (steps is < 1 or > 8 || step < 0 || step >= steps)
                    throw new FormatException($"Stairs '{name}': step {step} of {steps} (steps 1..8, step 0..steps-1)");
            }

            WallOpening? opening = null;
            if (element.TryGetProperty("opening", out var openingElement))
            {
                if (kind != TileKind.Wall)
                    throw new FormatException($"Tile '{name}': only walls have an opening");
                var o = new WallOpening(Number(openingElement, "left", name), Number(openingElement, "right", name),
                    Number(openingElement, "bottom", name), Number(openingElement, "top", name));
                if (o.Left is < 0f or > 1f || o.Right is < 0f or > 1f || o.Left >= o.Right || o.Bottom < 0f || o.Top > 255f || o.Bottom >= o.Top)
                    throw new FormatException($"Wall '{name}': opening needs 0 <= left < right <= 1 and 0 <= bottom < top <= 255");
                opening = o;
            }

            parsed.Add(new TileDef((ushort)id, name, sprite, offsetY, layer, solid, kind, spriteWest, climbX, climbY, water, post, transparent, step, steps, opening));
            index++;
        }

        var highest = 0;
        foreach (var def in parsed)
            highest = Math.Max(highest, def.Id);
        var defs = new TileDef?[highest];
        foreach (var def in parsed)
        {
            if (defs[def.Id - 1] is { } other)
                throw new FormatException($"Tiles '{other.Name}' and '{def.Name}' share id {def.Id}");
            defs[def.Id - 1] = def;
        }

        return new TileRegistry(defs);
    }

    private static float Number(JsonElement element, string property, string name) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.Number
            ? value.GetSingle()
            : throw new FormatException($"Wall '{name}': opening needs a number '{property}'");

    private static string Required(JsonElement element, string property, int index) =>
        element.TryGetProperty(property, out var value) && value.GetString() is { Length: > 0 } text
            ? text
            : throw new FormatException($"Tile #{index} has no '{property}'");
}
