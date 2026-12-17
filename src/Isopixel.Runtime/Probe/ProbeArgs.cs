using System.Globalization;
using System.Text.Json;

namespace Isopixel.Runtime.Probe;

/// <summary>
/// The arguments of one probe call: a JSON object, read by name. Numbers also arrive as strings (the command line client sends
/// what it cannot parse as text), so the readers accept both. A missing required argument or a wrong type is a <see cref="ProbeException"/>.
/// </summary>
public sealed class ProbeArgs
{
    private readonly JsonElement _root;

    public ProbeArgs(JsonElement root)
    {
        _root = root.ValueKind == JsonValueKind.Object ? root : default;
    }

    public static ProbeArgs Empty { get; } = new(default);

    /// <summary>Parses a JSON object text (tests and tools).</summary>
    public static ProbeArgs Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        return new ProbeArgs(document.RootElement.Clone());
    }

    public bool Has(string name) => TryGet(name, out _);

    /// <summary>The raw value of an argument, or null when it is missing or JSON null.</summary>
    public JsonElement? Raw(string name) => TryGet(name, out var value) ? value : null;

    public int GetInt(string name) => TryGet(name, out var value) ? ToInt(name, value) : throw Missing(name, "an integer");

    public int GetInt(string name, int fallback) => TryGet(name, out var value) ? ToInt(name, value) : fallback;

    public float GetFloat(string name) => TryGet(name, out var value) ? ToFloat(name, value) : throw Missing(name, "a number");

    public float GetFloat(string name, float fallback) => TryGet(name, out var value) ? ToFloat(name, value) : fallback;

    public bool GetBool(string name, bool fallback) => TryGet(name, out var value) ? ToBool(name, value) : fallback;

    public string GetString(string name) => TryGet(name, out var value) ? ToText(value) : throw Missing(name, "a string");

    public string? GetString(string name, string? fallback) => TryGet(name, out var value) ? ToText(value) : fallback;

    /// <summary>A required argument that is either a number or a name (a tile or a definition): the number, or -1 and the name.</summary>
    public (int Id, string? Name) IdOrName(string name)
    {
        if (!TryGet(name, out var value))
            throw Missing(name, "an id or a name");
        if (value.ValueKind == JsonValueKind.Number)
            return (ToInt(name, value), null);
        var text = ToText(value);
        return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) ? (id, null) : (-1, text);
    }

    /// <summary>Argument names present, for error messages.</summary>
    public IEnumerable<string> Names
    {
        get
        {
            if (_root.ValueKind != JsonValueKind.Object)
                yield break;
            foreach (var property in _root.EnumerateObject())
                yield return property.Name;
        }
    }

    private bool TryGet(string name, out JsonElement value)
    {
        if (_root.ValueKind == JsonValueKind.Object && _root.TryGetProperty(name, out value) && value.ValueKind != JsonValueKind.Null)
            return true;
        value = default;
        return false;
    }

    private static ProbeException Missing(string name, string what) => new($"missing argument '{name}' ({what})");

    private static int ToInt(string name, JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number))
            return number;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var real) && real == Math.Floor(real) && Math.Abs(real) <= int.MaxValue)
            return (int)real;
        if (value.ValueKind == JsonValueKind.String && int.TryParse(value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out number))
            return number;
        throw new ProbeException($"argument '{name}' must be an integer, got {value.GetRawText()}");
    }

    private static float ToFloat(string name, JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Number)
            return value.GetSingle();
        if (value.ValueKind == JsonValueKind.String && float.TryParse(value.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
            return number;
        throw new ProbeException($"argument '{name}' must be a number, got {value.GetRawText()}");
    }

    private static bool ToBool(string name, JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        JsonValueKind.String when bool.TryParse(value.GetString(), out var flag) => flag,
        JsonValueKind.Number => value.GetDouble() != 0,
        _ => throw new ProbeException($"argument '{name}' must be true or false, got {value.GetRawText()}"),
    };

    private static string ToText(JsonElement value) => value.ValueKind == JsonValueKind.String ? value.GetString()! : value.GetRawText();
}
