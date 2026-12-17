using System.Text.Json;
using Isopixel.Core.Content;

namespace Isopixel.Sim;

/// <summary>How an entity of a definition is drawn by the engine's builders.</summary>
public enum EntityBody : byte
{
    /// <summary>A skinned 3D model (ModelInstanceBuilder); the sprite builder draws it too where a sprite is wanted (audits, captures).</summary>
    Model,

    /// <summary>Animated sprites (EntitySpriteBuilder).</summary>
    Sprite,

    /// <summary>The engine's builders skip it: a module draws it (item stacks).</summary>
    None,
}

/// <summary>
/// An entity definition as the content file defines it. <see cref="Id"/> is stable (saves store it). Mobile definitions move:
/// <see cref="Speed"/> is the walk speed an entity gets at spawn (tiles per second), <see cref="RunSpeed"/> the speed while running,
/// <see cref="JogFrom"/> the wanted speed from which the <see cref="Jog"/> clip plays instead of <see cref="Walk"/>. Clip names are
/// resolved against the animation set when the simulation is built. <see cref="Behaviour"/> names the rules a game binds.
/// </summary>
public sealed record EntityDef(
    ushort Id,
    string Name,
    bool Mobile,
    float Speed,
    float RunSpeed,
    float JogFrom,
    EntityBody Body,
    string? Idle,
    string? Walk,
    string? Jog,
    string? Behaviour
);

/// <summary>
/// Table of entity definitions, same id rules as tiles and items (id 0 is none, stable ids, gaps allowed, never renumber). Parses a JSON
/// text (no I/O here; <c>source</c> names the file in errors):
/// <c>{ "schema": 1, "entities": [ { "id"?, "name", "body": "model" | "sprite" | "none", "mobile"? (default true),
/// "speed", "runSpeed"? (default speed), "jogFrom"? (needed with a jog clip), "clips": { "idle", "walk", "jog"? (default walk) },
/// "behaviour"? } ] }</c>. Immobile definitions (<c>"mobile": false</c>) take no speeds, clips or behaviour.
/// </summary>
public sealed class EntityDefRegistry
{
    public const ushort NONE = 0;

    private static readonly string[] _properties = ["id", "name", "mobile", "speed", "runSpeed", "jogFrom", "body", "clips", "behaviour"];
    private static readonly string[] _clipProperties = ["idle", "walk", "jog"];
    private static readonly string[] _mobileOnly = ["speed", "runSpeed", "jogFrom", "clips", "behaviour"];

    private readonly EntityDef?[] _defs;
    private readonly int[] _index;
    private readonly Dictionary<string, ushort> _byName = new(StringComparer.Ordinal);

    private EntityDefRegistry(EntityDef?[] defs, int[] index, string source)
    {
        _defs = defs;
        _index = index;
        Source = source;
        foreach (var def in defs)
        {
            if (def is not null && !_byName.TryAdd(def.Name, def.Id))
                throw new ContentException(source, "", $"duplicate entity name '{def.Name}'");
        }
    }

    /// <summary>The file the definitions came from, for error messages.</summary>
    public string Source { get; }

    /// <summary>The highest valid id.</summary>
    public int Count => _defs.Length;

    public EntityDef this[ushort id] => IsDefined(id) ? _defs[id - 1]! : throw new ArgumentOutOfRangeException(nameof(id), id, "No such entity definition id");

    public bool IsDefined(int id) => id >= 1 && id <= _defs.Length && _defs[id - 1] is not null;

    public ushort IdOf(string name) => _byName.TryGetValue(name, out var id) ? id : throw new KeyNotFoundException($"No entity definition named '{name}'");

    /// <summary>The entry of a definition in its file (<c>entities[2] 'wanderer'</c>), for error messages.</summary>
    public string EntryOf(ushort id) => ContentException.EntryOf("entities", _index[id - 1], this[id].Name);

    public static EntityDefRegistry Parse(string json, string source)
    {
        using var document = JsonContent.Parse(json, source);
        var root = document.RootElement;
        JsonContent.RequireRoot(root, source, "entities");
        var entities = JsonContent.RequireArray(root, "entities", source);

        var parsed = new List<(EntityDef Def, int Index)>(entities.GetArrayLength());
        var nextId = 1;
        var index = 0;
        foreach (var element in entities.EnumerateArray())
        {
            var entry = ContentException.EntryOf("entities", index);
            JsonContent.RequireObject(element, source, entry);
            var name = JsonContent.RequiredString(element, "name", source, entry);
            entry = ContentException.EntryOf("entities", index, name);
            JsonContent.RejectUnknown(element, source, entry, _properties);
            var id = JsonContent.GetInt(element, "id", nextId, source, entry);
            if (id is < 1 or >= ushort.MaxValue)
                throw new ContentException(source, entry, $"id {id} is outside 1..65534");
            nextId = id + 1;
            var body = JsonContent.OptionalString(element, "body", null, source, entry) switch
            {
                "model" => EntityBody.Model,
                "sprite" => EntityBody.Sprite,
                "none" => EntityBody.None,
                null => throw new ContentException(source, entry, "needs a 'body': \"model\", \"sprite\" or \"none\""),
                var other => throw new ContentException(source, entry, $"unknown body '{other}' (model, sprite or none)"),
            };
            var mobile = JsonContent.GetBool(element, "mobile", true, source, entry);
            EntityDef def;
            if (!mobile)
            {
                foreach (var property in _mobileOnly)
                {
                    if (element.TryGetProperty(property, out _))
                        throw new ContentException(source, entry, $"an immobile definition takes no '{property}'");
                }

                def = new EntityDef((ushort)id, name, false, 0f, 0f, float.PositiveInfinity, body, null, null, null, null);
            }
            else
            {
                if (!element.TryGetProperty("speed", out _))
                    throw new ContentException(source, entry, "a mobile definition needs a 'speed'");
                var speed = JsonContent.GetFloat(element, "speed", 0f, source, entry);
                var runSpeed = JsonContent.GetFloat(element, "runSpeed", speed, source, entry);
                if (!(speed > 0f) || !(runSpeed > 0f) || float.IsInfinity(speed) || float.IsInfinity(runSpeed))
                    throw new ContentException(source, entry, "'speed' and 'runSpeed' must be finite numbers above 0");
                if (!element.TryGetProperty("clips", out var clips) || clips.ValueKind != JsonValueKind.Object)
                    throw new ContentException(source, entry, "a mobile definition needs 'clips' { \"idle\", \"walk\", \"jog\"? }");
                JsonContent.RejectUnknown(clips, source, entry + " clips", _clipProperties);
                var idle = JsonContent.RequiredString(clips, "idle", source, entry + " clips");
                var walk = JsonContent.RequiredString(clips, "walk", source, entry + " clips");
                var jog = JsonContent.OptionalString(clips, "jog", null, source, entry + " clips");
                if (jog is not null && !element.TryGetProperty("jogFrom", out _))
                    throw new ContentException(source, entry, "a jog clip needs 'jogFrom' (the wanted speed it plays from)");
                var jogFrom = JsonContent.GetFloat(element, "jogFrom", float.PositiveInfinity, source, entry);
                if (!(jogFrom > 0f))
                    throw new ContentException(source, entry, "'jogFrom' must be above 0");
                var behaviour = JsonContent.OptionalString(element, "behaviour", null, source, entry);
                def = new EntityDef((ushort)id, name, true, speed, runSpeed, jogFrom, body, idle, walk, jog ?? walk, behaviour);
            }

            parsed.Add((def, index));
            index++;
        }

        var highest = 0;
        foreach (var (def, _) in parsed)
            highest = Math.Max(highest, def.Id);
        var defs = new EntityDef?[highest];
        var indices = new int[highest];
        foreach (var (def, at) in parsed)
        {
            if (defs[def.Id - 1] is { } other)
                throw new ContentException(source, "", $"entities '{other.Name}' and '{def.Name}' share id {def.Id}");
            defs[def.Id - 1] = def;
            indices[def.Id - 1] = at;
        }

        return new EntityDefRegistry(defs, indices, source);
    }
}
