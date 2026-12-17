using System.Text.Json;
using Isopixel.Core.Content;

namespace Isopixel.World;

/// <summary>
/// Table of tile definitions; id <see cref="EMPTY"/> (0) means no tile. An entry's <c>"id"</c> is its stable id (saves store it, so
/// never renumber); without one it takes the previous entry's id plus one (the first gets 1). Ids may have gaps.
/// Parses a JSON text (no I/O here; <c>source</c> names the file in errors): <c>{ "schema": 1, "tiles": [ { "id"?, "name", "sprite"?, "offsetY"?, "layer"?,
/// "shape"?: "floor" | "wall" | "stairs", "solid"?, "walk"? (default true), "cost"? (number >= 1, default 1), "tags"?: [names],
/// "spriteWest"? (walls), "spriteCorner"?, "spritePost"? (walls: the joint sprites, see <see cref="TileDef"/>), "post"? (walls), "transparent"? (walls that let sight through), "climb"?: "+x" | "-x" | "+y" | "-y" (stairs),
/// "step"?, "steps"? (stairs: cell step of a flight of steps cells that climbs one level, default 0 of 1),
/// "opening"?: { "left", "right", "bottom", "top" } (walls: the window or doorway the cutaway outlines, see <see cref="WallOpening"/>) } ] }</c>.
/// Tags are interned into a 64-bit mask per registry (more than 64 distinct tags is an error); the tags <c>door</c> and <c>window</c> are for walls only and
/// <c>window</c> needs <c>transparent</c>. Unknown properties (also the old <c>"kind"</c> and <c>"water"</c>) and a missing or other schema version are
/// errors (<see cref="ContentException"/>).
/// </summary>
public sealed class TileRegistry
{
    public const ushort EMPTY = 0;

    private static readonly string[] _properties =
        ["id", "name", "sprite", "offsetY", "layer", "solid", "walk", "cost", "tags", "post", "transparent", "shape", "spriteWest", "spriteCorner", "spritePost", "climb", "step", "steps", "opening"];

    private static readonly string[] _openingProperties = ["left", "right", "bottom", "top"];

    /// <summary>The most distinct tags one registry holds (bits of <see cref="TileDef.Tags"/>).</summary>
    public const int MAX_TAGS = 64;

    private readonly TileDef?[] _defs;
    private readonly Dictionary<string, ushort> _byName = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _tags;

    private TileRegistry(TileDef?[] defs, Dictionary<string, int> tags, string source)
    {
        _defs = defs;
        _tags = tags;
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

    /// <summary>The tag of this name; throws when no tile of this registry carries it.</summary>
    public TileTag Tag(string name) => TryTag(name, out var tag) ? tag : throw new KeyNotFoundException($"No tile has the tag '{name}'");

    /// <summary>The tag of this name, or false (and the default tag, which no tile has) when no tile carries it.</summary>
    public bool TryTag(string name, out TileTag tag)
    {
        tag = _tags.TryGetValue(name, out var bit) ? new TileTag(1UL << bit) : default;
        return tag.Mask != 0;
    }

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
        var tags = new Dictionary<string, int>(StringComparer.Ordinal);
        var index = 0;
        var nextId = 1;
        foreach (var element in tiles.EnumerateArray())
        {
            var entry = ContentException.EntryOf("tiles", index);
            JsonContent.RequireObject(element, source, entry);
            var name = JsonContent.RequiredString(element, "name", source, entry);
            entry = ContentException.EntryOf("tiles", index, name);
            if (element.TryGetProperty("water", out _))
                throw new ContentException(source, entry, "unknown property 'water' (schema 1 uses \"walk\": false and \"tags\": [\"water\"])");
            if (element.TryGetProperty("kind", out _))
                throw new ContentException(source, entry, "unknown property 'kind' (schema 1 uses \"shape\")");
            JsonContent.RejectUnknown(element, source, entry, _properties);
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
            var walk = JsonContent.GetBool(element, "walk", true, source, entry);
            var cost = JsonContent.GetFloat(element, "cost", 1f, source, entry);
            if (!(cost >= 1f) || float.IsInfinity(cost))
                throw new ContentException(source, entry, $"cost {cost} must be a finite number >= 1");
            var post = JsonContent.GetBool(element, "post", false, source, entry);
            var transparent = JsonContent.GetBool(element, "transparent", false, source, entry);
            var shape = JsonContent.OptionalString(element, "shape", null, source, entry) switch
            {
                null or "floor" => TileShape.Floor,
                "wall" => TileShape.Wall,
                "stairs" => TileShape.Stairs,
                var other => throw new ContentException(source, entry, $"unknown shape '{other}' (floor, wall or stairs)"),
            };
            var mask = Tags(element, tags, source, entry);
            if ((mask & Bit(tags, "door")) != 0 && shape != TileShape.Wall)
                throw new ContentException(source, entry, "the tag 'door' is for walls only");
            if ((mask & Bit(tags, "window")) != 0 && (shape != TileShape.Wall || !transparent))
                throw new ContentException(source, entry, "the tag 'window' is for transparent walls only");
            var spriteWest = JsonContent.OptionalString(element, "spriteWest", null, source, entry);
            if (shape == TileShape.Wall && spriteWest is null)
                throw new ContentException(source, entry, "a wall needs a 'spriteWest'");
            var spriteCorner = JsonContent.OptionalString(element, "spriteCorner", null, source, entry);
            var spritePost = JsonContent.OptionalString(element, "spritePost", null, source, entry);
            if (shape != TileShape.Wall && (spriteCorner is not null || spritePost is not null))
                throw new ContentException(source, entry, "only walls have a 'spriteCorner' or 'spritePost'");
            var climbX = 0;
            var climbY = 0;
            var step = 0;
            var steps = 1;
            if (shape == TileShape.Stairs)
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
                if (shape != TileShape.Wall)
                    throw new ContentException(source, entry, "only walls have an 'opening'");
                JsonContent.RejectUnknown(openingElement, source, entry + " opening", _openingProperties);
                var o = new WallOpening(Number(openingElement, "left", source, entry), Number(openingElement, "right", source, entry),
                    Number(openingElement, "bottom", source, entry), Number(openingElement, "top", source, entry));
                if (o.Left is < 0f or > 1f || o.Right is < 0f or > 1f || o.Left >= o.Right || o.Bottom < 0f || o.Top > 255f || o.Bottom >= o.Top)
                    throw new ContentException(source, entry, "opening needs 0 <= left < right <= 1 and 0 <= bottom < top <= 255");
                opening = o;
            }

            parsed.Add(new TileDef((ushort)id, name, sprite, offsetY, layer, solid, shape, spriteWest, climbX, climbY, walk, post, transparent, step, steps, opening, cost, mask, spriteCorner, spritePost));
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

        return new TileRegistry(defs, tags, source);
    }

    private static ulong Bit(Dictionary<string, int> tags, string name) => tags.TryGetValue(name, out var bit) ? 1UL << bit : 0;

    private static ulong Tags(JsonElement element, Dictionary<string, int> tags, string source, string entry)
    {
        if (!element.TryGetProperty("tags", out var array))
            return 0;
        if (array.ValueKind != JsonValueKind.Array)
            throw new ContentException(source, entry, "'tags' must be an array of names");
        ulong mask = 0;
        foreach (var tag in array.EnumerateArray())
        {
            if (tag.ValueKind != JsonValueKind.String || tag.GetString() is not { Length: > 0 } name)
                throw new ContentException(source, entry, "'tags' must be an array of names");
            if (!tags.TryGetValue(name, out var bit))
            {
                if (tags.Count == MAX_TAGS)
                    throw new ContentException(source, entry, $"tag '{name}' is one more than the {MAX_TAGS} distinct tags a tile file may use");
                bit = tags.Count;
                tags.Add(name, bit);
            }

            mask |= 1UL << bit;
        }

        return mask;
    }

    private static float Number(JsonElement element, string property, string source, string entry) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.Number
            ? value.GetSingle()
            : throw new ContentException(source, entry, $"opening needs a number '{property}'");
}
