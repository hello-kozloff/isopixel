namespace Isopixel.Core.Content;

/// <summary>
/// A content definition file is wrong: names the file (<see cref="File"/>), the entry (<see cref="Entry"/>, for example
/// <c>tiles[17] 'water'</c>, empty for the root) and what is wrong, as in
/// <c>tiles.json: tiles[17] 'water': unknown property 'water'</c>.
/// </summary>
public sealed class ContentException(string source, string entry, string message)
    : FormatException(entry.Length == 0 ? $"{source}: {message}" : $"{source}: {entry}: {message}")
{
    public string File { get; } = source;

    public string Entry { get; } = entry;

    /// <summary>The entry name for element <paramref name="index"/> of array <paramref name="array"/>, with its name when known.</summary>
    public static string EntryOf(string array, int index, string? name = null) =>
        name is null ? $"{array}[{index}]" : $"{array}[{index}] '{name}'";
}
