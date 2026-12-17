using System.Text.Json;
using Brutal.GlfwApi;
using Isopixel.Core.Content;

namespace Isopixel.Runtime.Input;

/// <summary>What an action reads: one set of inputs (a button), two (a 1D axis: prev, next) or four (a 2D axis: up, down, left, right).</summary>
public enum InputActionKind : byte
{
    Button,
    Axis1,
    Axis2,
}

/// <summary>The inputs bound to one action: <see cref="Codes"/> has one list per direction of the kind (see <see cref="InputActionKind"/>).</summary>
public sealed record InputBinding(string Name, InputActionKind Kind, int[][] Codes);

/// <summary>
/// Named input actions and their bindings, from <c>assets/input.json</c>:
/// <c>{ "schema": 1, "actions": { "run": ["LeftShift", "RightShift"], "slot": { "axis1": { "prev": [..], "next": [..] } },
/// "move": { "axis": { "up": [..], "down": [..], "left": [..], "right": [..] } } } }</c>. Input names are the member names of
/// GLFW's key enum (case sensitive) and <c>MouseLeft</c>, <c>MouseRight</c>, <c>MouseMiddle</c>; an unknown name or an action without any
/// input is a <see cref="ContentException"/>. <see cref="RuntimeDefaults"/> are the runtime's own actions (<c>tools.*</c>, <c>host.*</c>), so a game
/// that ships no binding for them still has the tools; a game file may rebind them.
/// </summary>
public sealed class InputBindings
{
    /// <summary>Codes of mouse buttons start here (keys use their GLFW key code, all below).</summary>
    internal const int MOUSE_BASE = 1 << 16;

    private static readonly string[] _axis2Directions = ["up", "down", "left", "right"];
    private static readonly string[] _axis1Directions = ["prev", "next"];

    private readonly Dictionary<string, InputBinding> _actions;

    private InputBindings(Dictionary<string, InputBinding> actions, string source)
    {
        _actions = actions;
        Source = source;
    }

    public string Source { get; }

    /// <summary>The runtime's tool and host actions with today's keys (see docs/adr/0011-input-actions.md).</summary>
    public static InputBindings RuntimeDefaults { get; } = Parse("""
        { "schema": 1, "actions": {
          "tools.pan": { "axis": { "up": ["W", "Up"], "down": ["S", "Down"], "left": ["A", "Left"], "right": ["D", "Right"] } },
          "tools.drag": ["MouseLeft", "MouseMiddle"],
          "tools.paint": ["MouseRight"],
          "tools.erase": ["LeftShift", "RightShift"],
          "tools.cycle": { "axis1": { "prev": ["Q"], "next": ["E"] } },
          "tools.brush1": ["Number1"], "tools.brush2": ["Number2"], "tools.brush3": ["Number3"], "tools.brush4": ["Number4"], "tools.brush5": ["Number5"],
          "tools.brush6": ["Number6"], "tools.brush7": ["Number7"], "tools.brush8": ["Number8"], "tools.brush9": ["Number9"],
          "tools.lamp": ["L"],
          "tools.undo": ["Z"],
          "tools.command": ["LeftSuper", "RightSuper", "LeftControl", "RightControl"],
          "tools.bracket": { "axis1": { "prev": ["LeftBracket"], "next": ["RightBracket"] } },
          "host.quit": ["Escape"]
        } }
        """, "runtime input defaults");

    /// <summary>The binding of an action, or false.</summary>
    public bool TryGet(string name, out InputBinding binding) => _actions.TryGetValue(name, out binding!);

    /// <summary>Names of every bound action.</summary>
    public IEnumerable<string> Actions => _actions.Keys;

    /// <summary>The code of an input name (a GLFW key member name or MouseLeft, MouseRight, MouseMiddle), or -1.</summary>
    internal static int CodeOf(string name)
    {
        switch (name)
        {
            case "MouseLeft":
                return MOUSE_BASE + (int)GlfwMouseButton.Left;
            case "MouseRight":
                return MOUSE_BASE + (int)GlfwMouseButton.Right;
            case "MouseMiddle":
                return MOUSE_BASE + (int)GlfwMouseButton.Middle;
        }

        // Member names only: Enum.TryParse would also take numbers and ignore nothing else.
        if (name.Length == 0 || char.IsDigit(name[0]) || name[0] == '-' || !Enum.TryParse<GlfwKey>(name, ignoreCase: false, out var key) || !Enum.IsDefined(key))
            return -1;
        return (int)key;
    }

    /// <summary>The input name of a code (the reverse of <see cref="CodeOf"/>), or the number when no name matches.</summary>
    internal static string NameOf(int code)
    {
        switch (code - MOUSE_BASE)
        {
            case (int)GlfwMouseButton.Left:
                return "MouseLeft";
            case (int)GlfwMouseButton.Right:
                return "MouseRight";
            case (int)GlfwMouseButton.Middle:
                return "MouseMiddle";
        }

        return Enum.GetName((GlfwKey)code) ?? code.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    public static InputBindings Parse(string json, string source)
    {
        using var document = JsonContent.Parse(json, source);
        var root = document.RootElement;
        JsonContent.RequireRoot(root, source, "actions");
        if (!root.TryGetProperty("actions"u8, out var actions) || actions.ValueKind != JsonValueKind.Object)
            throw new ContentException(source, "", "needs an 'actions' object");

        var result = new Dictionary<string, InputBinding>(StringComparer.Ordinal);
        foreach (var action in actions.EnumerateObject())
        {
            var entry = $"actions '{action.Name}'";
            if (action.Name.Length == 0)
                throw new ContentException(source, entry, "an action needs a name");
            var value = action.Value;
            InputBinding binding;
            if (value.ValueKind == JsonValueKind.Array)
            {
                binding = new InputBinding(action.Name, InputActionKind.Button, [Codes(value, source, entry)]);
            }
            else if (value.ValueKind == JsonValueKind.Object && value.TryGetProperty("axis"u8, out var axis))
            {
                JsonContent.RejectUnknown(value, source, entry, "axis");
                binding = new InputBinding(action.Name, InputActionKind.Axis2, Directions(axis, _axis2Directions, source, entry));
            }
            else if (value.ValueKind == JsonValueKind.Object && value.TryGetProperty("axis1"u8, out var axis1))
            {
                JsonContent.RejectUnknown(value, source, entry, "axis1");
                binding = new InputBinding(action.Name, InputActionKind.Axis1, Directions(axis1, _axis1Directions, source, entry));
            }
            else
            {
                throw new ContentException(source, entry, "must be a list of inputs, { \"axis\": { up, down, left, right } } or { \"axis1\": { prev, next } }");
            }

            if (!result.TryAdd(action.Name, binding))
                throw new ContentException(source, entry, "is bound twice");
        }

        return new InputBindings(result, source);
    }

    private static int[][] Directions(JsonElement element, string[] names, string source, string entry)
    {
        JsonContent.RejectUnknown(element, source, entry, names);
        var codes = new int[names.Length][];
        for (var i = 0; i < names.Length; i++)
        {
            if (!element.TryGetProperty(names[i], out var list))
                throw new ContentException(source, entry, $"needs a '{names[i]}' list");
            codes[i] = Codes(list, source, $"{entry} {names[i]}");
        }

        return codes;
    }

    private static int[] Codes(JsonElement list, string source, string entry)
    {
        if (list.ValueKind != JsonValueKind.Array || list.GetArrayLength() == 0)
            throw new ContentException(source, entry, "has no binding (a non-empty list of key or mouse button names)");
        var codes = new int[list.GetArrayLength()];
        var i = 0;
        foreach (var item in list.EnumerateArray())
        {
            var name = item.ValueKind == JsonValueKind.String ? item.GetString()! : item.GetRawText();
            var code = item.ValueKind == JsonValueKind.String ? CodeOf(name) : -1;
            codes[i++] = code >= 0 ? code : throw new ContentException(source, entry, $"unknown input '{name}' (GLFW key names such as \"W\", \"LeftShift\", \"Number1\", or MouseLeft, MouseRight, MouseMiddle)");
        }

        return codes;
    }
}
