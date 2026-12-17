using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Isopixel.Runtime.Probe;

/// <summary>
/// Reflection over the probe's named objects (<see cref="ProbeRegistry.Expose"/>), behind the <c>inspect</c>, <c>set</c> and <c>invoke</c> commands.
/// A path is a root name followed by members and indexes:
/// <c>store.X[3]</c>, <c>tuning.HoleRadius</c>, <c>game._driver.Rig</c>. Members are properties and fields, public by default, private ones
/// too with <c>all</c>; indexes work on arrays, lists and dictionaries (string or integer keys). <see cref="Render"/> turns a value into JSON
/// down to a depth; <see cref="Set"/> assigns through the path, writing modified structs back into their parents; <see cref="Call"/> invokes a
/// method with JSON arguments. Getters that throw show as <c>"&lt;error: ..&gt;"</c> instead of failing the call.
/// </summary>
internal sealed class ProbeInspector(ProbeRegistry registry)
{
    private const int MAX_ITEMS = 256;

    private abstract record Segment;

    private sealed record Member(string Name) : Segment;

    private sealed record Index(string Key) : Segment;

    public JsonNode? Get(string path, int depth, bool all, int offset, int count)
    {
        if (string.IsNullOrEmpty(path))
            return Roots();
        var (root, segments) = Parse(path);
        var value = root;
        foreach (var segment in segments)
            value = Read(value, segment, all);
        return Render(value, depth, all, offset, count);
    }

    /// <summary>The exposed roots and their types.</summary>
    public JsonObject Roots()
    {
        var roots = new JsonObject();
        foreach (var (name, target) in registry.Roots.OrderBy(r => r.Key, StringComparer.Ordinal))
            roots[name] = TypeName(target.GetType());
        return roots;
    }

    public JsonNode? Set(string path, JsonElement value, bool all)
    {
        var (root, segments) = Parse(path);
        if (segments.Count == 0)
            throw new ProbeException("cannot replace a root; set one of its members");
        Assign(root, segments, 0, value, all);
        var current = root;
        foreach (var segment in segments)
            current = Read(current, segment, all);
        return Render(current, 1, all, 0, 32);
    }

    public JsonNode? Call(string path, JsonElement args, bool all)
    {
        var (root, segments) = Parse(path);
        if (segments.Count == 0 || segments[^1] is not Member method)
            throw new ProbeException("a call path ends with a method name: 'camera.SetZoom'");
        var target = root;
        for (var i = 0; i < segments.Count - 1; i++)
            target = Read(target, segments[i], all);
        if (target is null)
            throw new ProbeException($"'{path}': the object is null");
        var values = args.ValueKind == JsonValueKind.Array ? args.EnumerateArray().ToArray() : args.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null ? [] : [args];
        var flags = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | (all ? BindingFlags.NonPublic : 0);
        var candidates = target.GetType().GetMethods(flags).Where(m => m.Name == method.Name && !m.ContainsGenericParameters).ToArray();
        if (candidates.Length == 0)
            throw new ProbeException($"{TypeName(target.GetType())} has no method '{method.Name}'{(all ? "" : " (private ones need all: true)")}");
        var errors = new List<string>();
        foreach (var candidate in candidates.OrderBy(m => m.GetParameters().Length))
        {
            var parameters = candidate.GetParameters();
            if (values.Length > parameters.Length || values.Length < parameters.Count(p => !p.IsOptional))
                continue;
            try
            {
                var converted = new object?[parameters.Length];
                for (var i = 0; i < parameters.Length; i++)
                {
                    var type = parameters[i].ParameterType.IsByRef ? parameters[i].ParameterType.GetElementType()! : parameters[i].ParameterType;
                    converted[i] = i < values.Length ? ProbeJson.Convert(values[i], type) : parameters[i].DefaultValue;
                }

                var result = candidate.Invoke(target, converted);
                return candidate.ReturnType == typeof(void) ? null : Render(result, 2, false, 0, 64);
            }
            catch (ProbeException e)
            {
                errors.Add($"{Signature(candidate)}: {e.Message}");
            }
        }

        throw new ProbeException($"no overload of {method.Name} takes {values.Length} argument(s) like these: {string.Join("; ", errors.DefaultIfEmpty(string.Join("; ", candidates.Select(Signature))))}");
    }

    /// <summary>JSON for a value: scalars as themselves, enums by name, collections as arrays (a window of items), objects as their members.</summary>
    public static JsonNode? Render(object? value, int depth, bool all, int offset = 0, int count = 32)
    {
        switch (value)
        {
            case null:
                return null;
            case JsonNode node:
                return node.DeepClone();
            case string text:
                return text;
            case bool flag:
                return flag;
            case char c:
                return c.ToString();
            case float f:
                return float.IsFinite(f) ? JsonValue.Create(f) : f.ToString(CultureInfo.InvariantCulture);
            case double d:
                return double.IsFinite(d) ? JsonValue.Create(d) : d.ToString(CultureInfo.InvariantCulture);
            case Enum e:
                return e.ToString();
            case Type type:
                return TypeName(type);
            case Delegate del:
                return $"delegate {del.Method.DeclaringType?.Name}.{del.Method.Name}";
            case IntPtr or UIntPtr:
                return value.ToString();
        }

        var valueType = value.GetType();
        if (valueType.IsPrimitive || value is decimal)
            return JsonValue.Create(System.Convert.ToDecimal(value, CultureInfo.InvariantCulture));

        if (value is IDictionary dictionary)
        {
            if (depth <= 0)
                return $"{TypeName(valueType)} ({dictionary.Count} entries)";
            var map = new JsonObject { ["$count"] = dictionary.Count };
            var n = 0;
            foreach (DictionaryEntry entry in dictionary)
            {
                if (n++ >= Math.Min(count, MAX_ITEMS))
                    break;
                map[System.Convert.ToString(entry.Key, CultureInfo.InvariantCulture) ?? "null"] = Render(entry.Value, depth - 1, all);
            }

            return map;
        }

        if (value is IEnumerable sequence)
        {
            var total = value is ICollection collection ? collection.Count : -1;
            if (depth <= 0)
                return total >= 0 ? $"{TypeName(valueType)} ({total} items)" : TypeName(valueType);
            var items = new JsonArray();
            var i = 0;
            var take = Math.Clamp(count, 0, MAX_ITEMS);
            foreach (var item in sequence)
            {
                if (i >= offset + take)
                {
                    if (total >= 0)
                        break;
                    i++;
                    if (i > offset + take + 10_000)
                        break;
                    continue;
                }

                if (i >= offset)
                    items.Add(Render(item, depth - 1, all));
                i++;
            }

            if (total < 0 && i <= offset + take)
                total = i;
            if (offset == 0 && total >= 0 && total <= take)
                return items;
            return new JsonObject { ["$count"] = total, ["$offset"] = offset, ["items"] = items };
        }

        if (depth <= 0)
            return TypeName(valueType);
        var result = new JsonObject { ["$type"] = TypeName(valueType) };
        foreach (var member in Members(valueType, all))
        {
            if (result.ContainsKey(member.Name))
                continue;
            try
            {
                result[member.Name] = Render(GetValue(member, value), depth - 1, all);
            }
            catch (Exception e)
            {
                result[member.Name] = $"<error: {(e is TargetInvocationException { InnerException: { } inner } ? inner.Message : e.Message)}>";
            }
        }

        return result;
    }

    private (object Root, List<Segment> Segments) Parse(string path)
    {
        var segments = new List<Segment>();
        var rootEnd = path.IndexOfAny(['.', '[']);
        var rootName = rootEnd < 0 ? path : path[..rootEnd];
        if (!registry.Roots.TryGetValue(rootName, out var root))
            throw new ProbeException($"unknown root '{rootName}' (roots: {string.Join(", ", registry.Roots.Keys.Order(StringComparer.Ordinal))})");
        var i = rootEnd < 0 ? path.Length : rootEnd;
        while (i < path.Length)
        {
            if (path[i] == '.')
            {
                var end = path.IndexOfAny(['.', '['], i + 1);
                if (end < 0)
                    end = path.Length;
                var name = path[(i + 1)..end];
                if (name.Length == 0)
                    throw new ProbeException($"empty member name in '{path}'");
                segments.Add(new Member(name));
                i = end;
            }
            else if (path[i] == '[')
            {
                var end = path.IndexOf(']', i);
                if (end < 0)
                    throw new ProbeException($"missing ']' in '{path}'");
                segments.Add(new Index(path[(i + 1)..end].Trim().Trim('"', '\'')));
                i = end + 1;
            }
            else
            {
                throw new ProbeException($"unexpected '{path[i]}' at {i} in '{path}'");
            }
        }

        return (root, segments);
    }

    private static object? Read(object? target, Segment segment, bool all)
    {
        if (target is null)
            throw new ProbeException($"cannot read {Describe(segment)} of null");
        switch (segment)
        {
            case Member member:
                var info = FindMember(target.GetType(), member.Name, all);
                return GetValue(info, target);
            case Index index:
                return ReadIndex(target, index.Key);
            default:
                throw new InvalidOperationException();
        }
    }

    private static object? ReadIndex(object target, string key)
    {
        switch (target)
        {
            case Array array:
                return array.GetValue(ArrayIndex(array.Length, key));
            case IDictionary dictionary:
                return dictionary[DictionaryKey(dictionary, key)];
            case IList list:
                return list[ArrayIndex(list.Count, key)];
            case IEnumerable sequence:
                var n = ArrayIndex(int.MaxValue, key);
                foreach (var item in sequence)
                {
                    if (n-- == 0)
                        return item;
                }

                throw new ProbeException($"index {key} is past the end");
            default:
                throw new ProbeException($"{TypeName(target.GetType())} is not indexable");
        }
    }

    /// <summary>Sets the member at <paramref name="segments"/>[<paramref name="i"/>..] inside <paramref name="target"/>; returns the (possibly boxed, modified) target.</summary>
    private static object Assign(object target, List<Segment> segments, int i, JsonElement value, bool all)
    {
        var segment = segments[i];
        if (i == segments.Count - 1)
        {
            Write(target, segment, value, all);
            return target;
        }

        var child = Read(target, segment, all) ?? throw new ProbeException($"cannot set inside {Describe(segment)}: it is null");
        var updated = Assign(child, segments, i + 1, value, all);
        if (child.GetType().IsValueType)
            WriteObject(target, segment, updated, all);
        return target;
    }

    private static void Write(object target, Segment segment, JsonElement value, bool all)
    {
        var type = segment switch
        {
            Member member => MemberType(FindMember(target.GetType(), member.Name, all)),
            Index => ElementType(target),
            _ => throw new InvalidOperationException(),
        };
        WriteObject(target, segment, ProbeJson.Convert(value, type), all);
    }

    private static void WriteObject(object target, Segment segment, object? value, bool all)
    {
        switch (segment)
        {
            case Member member:
                var info = FindMember(target.GetType(), member.Name, all);
                if (info is PropertyInfo property)
                {
                    var setter = property.GetSetMethod(all) ?? throw new ProbeException($"{TypeName(target.GetType())}.{property.Name} has no {(all ? "" : "public ")}setter");
                    setter.Invoke(target, [value]);
                }
                else if (info is FieldInfo field)
                {
                    if (field.IsInitOnly && !all)
                        throw new ProbeException($"{TypeName(target.GetType())}.{field.Name} is readonly (all: true forces it)");
                    field.SetValue(target, value);
                }

                break;
            case Index index:
                switch (target)
                {
                    case Array array:
                        array.SetValue(value, ArrayIndex(array.Length, index.Key));
                        break;
                    case IDictionary dictionary:
                        dictionary[DictionaryKey(dictionary, index.Key)] = value;
                        break;
                    case IList list:
                        list[ArrayIndex(list.Count, index.Key)] = value;
                        break;
                    default:
                        throw new ProbeException($"{TypeName(target.GetType())} does not take an indexed set");
                }

                break;
        }
    }

    private static Type ElementType(object target)
    {
        var type = target.GetType();
        if (type.IsArray)
            return type.GetElementType()!;
        foreach (var face in type.GetInterfaces())
        {
            if (face.IsGenericType && face.GetGenericTypeDefinition() == typeof(IDictionary<,>))
                return face.GetGenericArguments()[1];
            if (face.IsGenericType && face.GetGenericTypeDefinition() == typeof(IList<>))
                return face.GetGenericArguments()[0];
        }

        return typeof(object);
    }

    private static int ArrayIndex(int length, string key)
    {
        if (!int.TryParse(key, NumberStyles.Integer, CultureInfo.InvariantCulture, out var index))
            throw new ProbeException($"'{key}' is not an index");
        if (index < 0)
            index += length;
        if ((uint)index >= (uint)length)
            throw new ProbeException($"index {key} is outside 0..{length - 1}");
        return index;
    }

    private static object DictionaryKey(IDictionary dictionary, string key)
    {
        var keyType = typeof(object);
        foreach (var face in dictionary.GetType().GetInterfaces())
        {
            if (face.IsGenericType && face.GetGenericTypeDefinition() == typeof(IDictionary<,>))
                keyType = face.GetGenericArguments()[0];
        }

        if (keyType == typeof(string) || keyType == typeof(object))
            return key;
        try
        {
            return keyType.IsEnum ? Enum.Parse(keyType, key) : System.Convert.ChangeType(key, keyType, CultureInfo.InvariantCulture);
        }
        catch (Exception e) when (e is FormatException or InvalidCastException or ArgumentException or OverflowException)
        {
            throw new ProbeException($"'{key}' is not a {keyType.Name} key");
        }
    }

    private static MemberInfo FindMember(Type type, string name, bool all)
    {
        var members = Members(type, all).ToArray();
        var found = members.FirstOrDefault(m => m.Name == name) ?? members.FirstOrDefault(m => string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase));
        if (found is not null)
            return found;
        if (!all && Members(type, true).Any(m => string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase)))
            throw new ProbeException($"{TypeName(type)}.{name} is private: pass all: true");
        throw new ProbeException($"{TypeName(type)} has no member '{name}' (members: {string.Join(", ", members.Select(m => m.Name).Take(40))})");
    }

    /// <summary>Readable properties (no indexers, no ref structs) and fields, including inherited ones, without compiler backing fields.</summary>
    private static IEnumerable<MemberInfo> Members(Type type, bool all)
    {
        var flags = BindingFlags.Instance | BindingFlags.Public | (all ? BindingFlags.NonPublic : 0);
        for (var t = type; t is not null && t != typeof(object) && t != typeof(ValueType); t = t.BaseType)
        {
            foreach (var property in t.GetProperties(flags | BindingFlags.DeclaredOnly))
            {
                // Skips swizzles of vector structs (int2.YX returns an int2): they repeat the value and never end.
                if (property.GetIndexParameters().Length == 0 && property.GetGetMethod(all) is not null && !property.PropertyType.IsByRefLike && !property.PropertyType.IsPointer
                    && !(type.IsValueType && property.PropertyType == type))
                    yield return property;
            }

            foreach (var field in t.GetFields(flags | BindingFlags.DeclaredOnly))
            {
                if (!field.Name.Contains('<', StringComparison.Ordinal) && !field.FieldType.IsByRefLike && !field.FieldType.IsPointer)
                    yield return field;
            }

            if (!all)
                break;
        }
    }

    private static object? GetValue(MemberInfo member, object target) => member switch
    {
        PropertyInfo property => property.GetValue(target),
        FieldInfo field => field.GetValue(target),
        _ => throw new InvalidOperationException(),
    };

    private static Type MemberType(MemberInfo member) => member switch
    {
        PropertyInfo property => property.PropertyType,
        FieldInfo field => field.FieldType,
        _ => throw new InvalidOperationException(),
    };

    private static string Describe(Segment segment) => segment switch
    {
        Member member => $"'{member.Name}'",
        Index index => $"[{index.Key}]",
        _ => "?",
    };

    private static string Signature(MethodInfo method) =>
        $"{method.Name}({string.Join(", ", method.GetParameters().Select(p => $"{TypeName(p.ParameterType)} {p.Name}{(p.IsOptional ? "?" : "")}"))})";

    internal static string TypeName(Type type)
    {
        if (!type.IsGenericType)
            return type.Name;
        var name = type.Name;
        var tick = name.IndexOf('`', StringComparison.Ordinal);
        return $"{(tick < 0 ? name : name[..tick])}<{string.Join(", ", type.GetGenericArguments().Select(TypeName))}>";
    }
}
