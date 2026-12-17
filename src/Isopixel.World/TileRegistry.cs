using System.Text.Json;
using Isopixel.Core.Content;

namespace Isopixel.World;

/// <summary>
/// Table of tile definitions; id <see cref="EMPTY"/> (0) means no tile. An entry's <c>"id"</c> is its stable id (saves store it, so
/// never renumber); without one it takes the previous entry's id plus one (the first gets 1). Ids may have gaps.
/// Parses a JSON text (no I/O here; <c>source</c> names the file in errors): <c>{ "schema": 1, "tiles": [ { "id"?, "name", "sprite"?, "offsetY"?, "layer"?, "solid"?, "water"?, "kind"?: "floor" | "wall" | "stairs",
/// "spriteWest"? (walls), "post"? (walls), "transparent"? (walls that let sight through), "climb"?: "+x" | "-x" | "+y" | "-y" (stairs),
/// "step"?, "steps"? (stairs: cell step of a flight of steps cells that climbs one level, default 0 of 1),
/// "opening"?: { "left", "right", "bottom", "top" } (walls: the window or doorway the cutaway outlines, see <see cref="WallOpening"/>) } ] }</c>.
/// Unknown properties and a missing or other schema version are errors (<see cref="ContentException"/>).
/// </summary>
public sealed class TileRegistry
{
    public const ushort EMPTY = 0;

    private static readonly string[] _properties =
        ["id", "name", "sprite", "offsetY", "layer", "solid", "water", "post", "transparent", "kind", "spriteWest", "climb", "step", "steps", "opening"];

    private static readonly string[] _openingProperties = ["left", "right", "bottom", "top"];

    private readonly TileDef?[] _defs;
    private readonly Dictionary<string, ushort> _byName = new(StringComparer.Ordinal);

    private TileRegistry(TileDef?[] defs, string source)
    {
        _defs = defs;
        foreach (var def in defs)
        {
            if (def is null)
                continue;
            if (!_byName.TryAdd(def.Name, def.Id))
                throw new ContentException(source, "", $"duplicate tile name '{def.Name}'");
        }
    }

    /// <summary>The highest valid id (equal to the number of tiles when ids have no gaps).</summary>
    public int Count => _defs.Length;

    public TileDef this[ushort id] => IsDefined(id) ? _defs[id - 1]! : throw new ArgumentOutOfRangeException(nameof(id), id, "No such tile id");

    /// <summary>Whether a tile has this id (false for 0 and for gaps).</summary>
    public bool IsDefined(int id) => id >= 1 && id <= _defs.Length && _defs[id - 1] is not null;

    public ushort IdOf(string name) => _byName.TryGetValue(name, out var id) ? id : throw new KeyNotFoundException($"No tile named '{name}'");

    public static TileRegistry Parse(string json, string source)
    {
        using var document = JsonContent.Parse(json, source);
        var root = document.RootElement;
        JsonContent.RequireRoot(root, source, "tiles");
        var tiles = JsonContent.RequireArray(root, "tiles", source);

        var count = tiles.GetArrayLength();
        if (count >= ushort.MaxValue)
            throw new ContentException(source, "", "too many tiles for 16-bit ids");

        var parsed = new List<TileDef>(count);
        var index = 0;
        var nextId = 1;
        foreach (var element in tiles.EnumerateArray())
        {
            var entry = ContentException.EntryOf("tiles", index);
            JsonContent.RejectUnknown(element, source, entry, _properties);
            var name = JsonContent.RequiredString(element, "name", source, entry);
            entry = ContentException.EntryOf("tiles", index, name);
            var id = JsonContent.GetInt(element, "id", nextId, source, entry);
            if (id is < 1 or >= ushort.MaxValue)
                throw new ContentException(source, entry, $"id {id} is outside 1..65534");
            nextId = id + 1;
            var sprite = JsonContent.OptionalString(element, "sprite", name, source, entry) ?? name;
            var offsetY = JsonContent.GetInt(element, "offsetY", 0, source, entry);
            var layer = JsonContent.GetInt(element, "layer", 0, source, entry);
            if (layer is < 0 or > 15)
                throw new ContentException(source, entry, $"layer {layer} is outside 0..15");
            var solid = JsonContent.GetBool(element, "solid", false, source, entry);
            var water = JsonContent.GetBool(element, "water", false, source, entry);
            var post = JsonContent.GetBool(element, "post", false, source, entry);
            var transparent = JsonContent.GetBool(element, "transparent", false, source, entry);
            var kind = JsonContent.OptionalString(element, "kind", null, source, entry) switch
            {
                null or "floor" => TileKind.Floor,
                "wall" => TileKind.Wall,
                "stairs" => TileKind.Stairs,
                var other => throw new ContentException(source, entry, $"unknown kind '{other}'"),
            };
            var spriteWest = JsonContent.OptionalString(element, "spriteWest", null, source, entry);
            if (kind == TileKind.Wall && spriteWest is null)
                throw new ContentException(source, entry, "a wall needs a 'spriteWest'");
            var climbX = 0;
            var climbY = 0;
            var step = 0;
            var steps = 1;
            if (kind == TileKind.Stairs)
            {
                (climbX, climbY) = JsonContent.OptionalString(element, "climb", null, source, entry) switch
                {
                    "+x" => (1, 0),
                    "-x" => (-1, 0),
                    "+y" => (0, 1),
                    "-y" => (0, -1),
                    _ => throw new ContentException(source, entry, "stairs need climb \"+x\", \"-x\", \"+y\" or \"-y\""),
                };
                step = JsonContent.GetInt(element, "step", 0, source, entry);
                steps = JsonContent.GetInt(element, "steps", 1, source, entry);
                if (steps is < 1 or > 8 || step < 0 || step >= steps)
                    throw new ContentException(source, entry, $"step {step} of {steps} (steps 1..8, step 0..steps-1)");
            }

            WallOpening? opening = null;
            if (element.TryGetProperty("opening", out var openingElement))
            {
                if (kind != TileKind.Wall)
                    throw new ContentException(source, entry, "only walls have an 'opening'");
                JsonContent.RejectUnknown(openingElement, source, entry + " opening", _openingProperties);
                var o = new WallOpening(Number(openingElement, "left", source, entry), Number(openingElement, "right", source, entry),
                    Number(openingElement, "bottom", source, entry), Number(openingElement, "top", source, entry));
                if (o.Left is < 0f or > 1f || o.Right is < 0f or > 1f || o.Left >= o.Right || o.Bottom < 0f || o.Top > 255f || o.Bottom >= o.Top)
                    throw new ContentException(source, entry, "opening needs 0 <= left < right <= 1 and 0 <= bottom < top <= 255");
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
                throw new ContentException(source, "", $"tiles '{other.Name}' and '{def.Name}' share id {def.Id}");
            defs[def.Id - 1] = def;
        }

        return new TileRegistry(defs, source);
    }

    private static float Number(JsonElement element, string property, string source, string entry) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.Number
            ? value.GetSingle()
            : throw new ContentException(source, entry, $"opening needs a number '{property}'");
}
