using System.Text;
using System.Text.Json;
using Isopixel.Core.Content;
using Isopixel.World;

namespace Isopixel.Runtime;

/// <summary>One group of the editor's palette: its header label (null-terminated UTF-8, with the tile count) and its tiles in order.</summary>
public sealed record TilePaletteGroup(string Name, byte[] Label, ushort[] Tiles);

/// <summary>
/// The editor's tile palette in groups, from a content file:
/// <c>{ "schema": 1, "groups": [ { "name": "Ground", "tiles": ["grass_a", ..] }, .. ] }</c>. A tile in no group lands in a last
/// "Other" group, so a new tile always shows; a tile name the registry lacks, or a tile in two groups, is a <see cref="ContentException"/>.
/// </summary>
public sealed class TilePalette
{
    private readonly TilePaletteGroup[] _groups;
    private readonly byte[][] _labels;

    private TilePalette(TilePaletteGroup[] groups, TileRegistry tiles)
    {
        _groups = groups;
        _labels = new byte[tiles.Count + 1][];
        for (ushort id = 1; id <= tiles.Count; id++)
        {
            if (tiles.IsDefined(id))
                _labels[id] = Encoding.UTF8.GetBytes(tiles[id].Name + "\0");
        }
    }

    public int Count => _groups.Length;

    public TilePaletteGroup this[int index] => _groups[index];

    /// <summary>The tile's name as a null-terminated UTF-8 label.</summary>
    public ReadOnlySpan<byte> Label(ushort id) => _labels[id];

    /// <summary>Floors, walls and stairs, in registry order.</summary>
    public static TilePalette ByShape(TileRegistry tiles)
    {
        ArgumentNullException.ThrowIfNull(tiles);
        var groups = new List<TilePaletteGroup>();
        foreach (var (shape, name) in new[] { (TileShape.Floor, "Floors"), (TileShape.Wall, "Walls"), (TileShape.Stairs, "Stairs") })
        {
            var ids = new List<ushort>();
            for (ushort id = 1; id <= tiles.Count; id++)
            {
                if (tiles.IsDefined(id) && tiles[id].Shape == shape)
                    ids.Add(id);
            }

            if (ids.Count > 0)
                groups.Add(Group(name, ids));
        }

        return new TilePalette([.. groups], tiles);
    }

    public static TilePalette Parse(string json, string source, TileRegistry tiles)
    {
        ArgumentNullException.ThrowIfNull(tiles);
        using var document = JsonContent.Parse(json, source);
        var root = document.RootElement;
        JsonContent.RequireRoot(root, source, "groups");
        var array = JsonContent.RequireArray(root, "groups", source);
        var placed = new bool[tiles.Count + 1];
        var groups = new List<TilePaletteGroup>();
        var index = 0;
        foreach (var element in array.EnumerateArray())
        {
            var entry = ContentException.EntryOf("groups", index++);
            JsonContent.RequireObject(element, source, entry);
            JsonContent.RejectUnknown(element, source, entry, "name", "tiles");
            var name = JsonContent.RequiredString(element, "name", source, entry);
            entry = ContentException.EntryOf("groups", index - 1, name);
            if (!element.TryGetProperty("tiles"u8, out var list) || list.ValueKind != JsonValueKind.Array)
                throw new ContentException(source, entry, "needs a 'tiles' list of tile names");
            var ids = new List<ushort>();
            foreach (var item in list.EnumerateArray())
            {
                var tile = item.ValueKind == JsonValueKind.String ? item.GetString()! : item.GetRawText();
                var id = Find(tiles, tile);
                if (id == TileRegistry.EMPTY)
                    throw new ContentException(source, entry, $"unknown tile '{tile}'");
                if (placed[id])
                    throw new ContentException(source, entry, $"tile '{tile}' is already in a group");
                placed[id] = true;
                ids.Add(id);
            }

            groups.Add(Group(name, ids));
        }

        var other = new List<ushort>();
        for (ushort id = 1; id <= tiles.Count; id++)
        {
            if (tiles.IsDefined(id) && !placed[id])
                other.Add(id);
        }

        if (other.Count > 0)
            groups.Add(Group("Other", other));
        return new TilePalette([.. groups], tiles);
    }

    private static TilePaletteGroup Group(string name, List<ushort> ids) =>
        new(name, Encoding.UTF8.GetBytes($"{name} ({ids.Count})\0"), [.. ids]);

    private static ushort Find(TileRegistry tiles, string name)
    {
        for (ushort id = 1; id <= tiles.Count; id++)
        {
            if (tiles.IsDefined(id) && tiles[id].Name == name)
                return id;
        }

        return TileRegistry.EMPTY;
    }
}
