using System.Text.Json;

namespace Isopixel.Core.Content;

/// <summary>
/// Shared rules of the content definition files: a <c>"schema"</c> version at the root, no unknown properties, typed getters
/// that report the file, the entry and the property in a <see cref="ContentException"/>. Pure: callers pass the text's source
/// name, this class does no I/O.
/// </summary>
public static class JsonContent
{
    /// <summary>The schema version every definition file of this engine version is written in.</summary>
    public const int SCHEMA = 1;

    /// <summary>Parses <paramref name="json"/>; malformed JSON becomes a <see cref="ContentException"/> naming the file.</summary>
    public static JsonDocument Parse(string json, string source)
    {
        try
        {
            return JsonDocument.Parse(json);
        }
        catch (JsonException e)
        {
            throw new ContentException(source, "", $"not valid JSON ({e.Message})");
        }
    }

    /// <summary>
    /// Checks the root is an object with <c>"schema": 1</c> and only the <paramref name="allowed"/> properties besides it.
    /// </summary>
    public static void RequireRoot(JsonElement root, string source, params ReadOnlySpan<string> allowed)
    {
        if (root.ValueKind != JsonValueKind.Object)
            throw new ContentException(source, "", "the root must be an object");
        if (!root.TryGetProperty("schema", out var schema))
            throw new ContentException(source, "", $"missing \"schema\" (this engine reads schema {SCHEMA})");
        if (schema.ValueKind != JsonValueKind.Number || !schema.TryGetInt32(out var version) || version != SCHEMA)
            throw new ContentException(source, "", $"unsupported schema {schema.GetRawText()} (this engine reads schema {SCHEMA})");
        foreach (var property in root.EnumerateObject())
        {
            if (property.Name != "schema" && allowed.IndexOf(property.Name) < 0)
                throw new ContentException(source, "", $"unknown property '{property.Name}'");
        }
    }

    /// <summary>The root's array <paramref name="property"/>, or an error.</summary>
    public static JsonElement RequireArray(JsonElement root, string property, string source) =>
        root.TryGetProperty(property, out var array) && array.ValueKind == JsonValueKind.Array
            ? array
            : throw new ContentException(source, "", $"needs a '{property}' array");

    /// <summary>Throws when <paramref name="element"/> is not an object.</summary>
    public static void RequireObject(JsonElement element, string source, string entry)
    {
        if (element.ValueKind != JsonValueKind.Object)
            throw new ContentException(source, entry, "must be an object");
    }

    /// <summary>Throws when <paramref name="element"/> is not an object or has a property outside <paramref name="allowed"/>.</summary>
    public static void RejectUnknown(JsonElement element, string source, string entry, params ReadOnlySpan<string> allowed)
    {
        if (element.ValueKind != JsonValueKind.Object)
            throw new ContentException(source, entry, "must be an object");
        foreach (var property in element.EnumerateObject())
        {
            if (allowed.IndexOf(property.Name) < 0)
                throw new ContentException(source, entry, $"unknown property '{property.Name}'");
        }
    }

    /// <summary>A non-empty string property, or an error.</summary>
    public static string RequiredString(JsonElement element, string property, string source, string entry) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 } text
            ? text
            : throw new ContentException(source, entry, $"needs a non-empty string '{property}'");

    /// <summary>A string property, <paramref name="fallback"/> when it is missing or null.</summary>
    public static string? OptionalString(JsonElement element, string property, string? fallback, string source, string entry)
    {
        if (!element.TryGetProperty(property, out var value) || value.ValueKind == JsonValueKind.Null)
            return fallback;
        return value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : throw new ContentException(source, entry, $"'{property}' must be a string");
    }

    public static int GetInt(JsonElement element, string property, int fallback, string source, string entry)
    {
        if (!element.TryGetProperty(property, out var value))
            return fallback;
        return value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number)
            ? number
            : throw new ContentException(source, entry, $"'{property}' must be an integer");
    }

    /// <summary>A number read with <see cref="JsonElement.GetSingle"/> (the decimal rounded to the nearest float, as a C# literal).</summary>
    public static float GetFloat(JsonElement element, string property, float fallback, string source, string entry)
    {
        if (!element.TryGetProperty(property, out var value))
            return fallback;
        return value.ValueKind == JsonValueKind.Number
            ? value.GetSingle()
            : throw new ContentException(source, entry, $"'{property}' must be a number");
    }

    public static double GetDouble(JsonElement element, string property, double fallback, string source, string entry)
    {
        if (!element.TryGetProperty(property, out var value))
            return fallback;
        return value.ValueKind == JsonValueKind.Number
            ? value.GetDouble()
            : throw new ContentException(source, entry, $"'{property}' must be a number");
    }

    public static bool GetBool(JsonElement element, string property, bool fallback, string source, string entry)
    {
        if (!element.TryGetProperty(property, out var value))
            return fallback;
        return value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => throw new ContentException(source, entry, $"'{property}' must be true or false"),
        };
    }
}
