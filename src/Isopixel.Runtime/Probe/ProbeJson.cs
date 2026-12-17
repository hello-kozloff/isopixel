using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Isopixel.Runtime.Probe;

/// <summary>JSON for probe replies: results become nodes on the main thread (they may point at live state), the server thread writes them.</summary>
internal static class ProbeJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        IncludeFields = true,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
        ReferenceHandler = ReferenceHandler.IgnoreCycles,
        MaxDepth = 32,
        Converters = { new JsonStringEnumConverter() },
    };

    public static JsonNode? ToNode(object? value) => value switch
    {
        null => null,
        JsonNode node => node,
        _ => JsonSerializer.SerializeToNode(value, value.GetType(), Options),
    };

    /// <summary>Converts a JSON argument to <paramref name="type"/> (numbers, strings, booleans, enum names, arrays, records).</summary>
    public static object? Convert(JsonElement value, Type type)
    {
        try
        {
            return value.Deserialize(type, Options);
        }
        catch (Exception e) when (e is JsonException or NotSupportedException or InvalidOperationException)
        {
            throw new ProbeException($"cannot convert {value.GetRawText()} to {type.Name}: {e.Message}");
        }
    }

    public static string Reply(JsonElement? id, bool ok, JsonNode? result, string? error, int frame)
    {
        var reply = new JsonObject();
        if (id is { } value)
            reply["id"] = JsonNode.Parse(value.GetRawText());
        reply["ok"] = ok;
        reply["frame"] = frame;
        if (ok)
            reply["result"] = result;
        else
            reply["error"] = error;
        return reply.ToJsonString(Options);
    }
}
