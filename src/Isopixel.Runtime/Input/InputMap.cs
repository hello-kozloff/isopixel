using Isopixel.Core.Content;

namespace Isopixel.Runtime.Input;

/// <summary>Where <see cref="InputMap"/> reads raw input: GLFW and ImGui in the app, a fake in tests.</summary>
internal interface IKeySource
{
    /// <summary>Whether the key or mouse button of this code (see <see cref="InputBindings"/>) is held.</summary>
    bool IsDown(int code);

    /// <summary>ImGui wants the keyboard (a text field is active): key bindings read neutral.</summary>
    bool KeyboardCaptured { get; }

    /// <summary>ImGui wants the mouse (the cursor is over a window): mouse bindings read neutral.</summary>
    bool MouseCaptured { get; }
}

/// <summary>
/// A button action. <see cref="Down"/>: one of its inputs is held and ImGui does not capture its device. <see cref="Pressed"/>: down this
/// frame and none of its inputs was held last frame (held inputs count even while ImGui captured them, as the hand-written edge checks did).
/// </summary>
public sealed class InputButton
{
    internal InputButton(string name, int[] codes)
    {
        Name = name;
        Codes = codes;
    }

    public string Name { get; }

    internal int[] Codes { get; }

    public bool Down { get; private set; }

    public bool Pressed { get; private set; }

    internal bool RawDown { get; private set; }

    internal void Update(IKeySource source, bool neutral)
    {
        var wasRaw = RawDown;
        var raw = false;
        var down = false;
        if (!neutral)
        {
            foreach (var code in Codes)
            {
                if (!source.IsDown(code))
                    continue;
                raw = true;
                if (!(code >= InputBindings.MOUSE_BASE ? source.MouseCaptured : source.KeyboardCaptured))
                    down = true;
            }
        }

        RawDown = raw;
        Down = down;
        Pressed = down && !wasRaw;
    }
}

/// <summary>
/// A 1D axis action (prev, next): <see cref="Value"/> is -1, 0 or 1 from the held directions; <see cref="Step"/> is the value on the frame it
/// leaves 0 (the old edge rule of comma and period, Q and E, the brackets), else 0.
/// </summary>
public sealed class InputAxis1
{
    private readonly InputButton _prev;
    private readonly InputButton _next;
    private bool _wasRaw;

    internal InputAxis1(string name, int[][] codes)
    {
        Name = name;
        _prev = new InputButton(name, codes[0]);
        _next = new InputButton(name, codes[1]);
    }

    public string Name { get; }

    public int Value { get; private set; }

    public int Step { get; private set; }

    internal void Update(IKeySource source, bool neutral)
    {
        _prev.Update(source, neutral);
        _next.Update(source, neutral);
        Value = (_next.Down ? 1 : 0) - (_prev.Down ? 1 : 0);
        Step = Value != 0 && !_wasRaw ? Value : 0;
        _wasRaw = (_next.RawDown ? 1 : 0) - (_prev.RawDown ? 1 : 0) != 0;
    }
}

/// <summary>A 2D axis action in screen directions: <see cref="X"/> is right minus left, <see cref="Y"/> down minus up (each -1, 0 or 1).</summary>
public sealed class InputAxis2
{
    private readonly InputButton _up;
    private readonly InputButton _down;
    private readonly InputButton _left;
    private readonly InputButton _right;

    internal InputAxis2(string name, int[][] codes)
    {
        Name = name;
        _up = new InputButton(name, codes[0]);
        _down = new InputButton(name, codes[1]);
        _left = new InputButton(name, codes[2]);
        _right = new InputButton(name, codes[3]);
    }

    public string Name { get; }

    public float X { get; private set; }

    public float Y { get; private set; }

    internal void Update(IKeySource source, bool neutral)
    {
        _up.Update(source, neutral);
        _down.Update(source, neutral);
        _left.Update(source, neutral);
        _right.Update(source, neutral);
        X = (_right.Down ? 1f : 0f) - (_left.Down ? 1f : 0f);
        Y = (_down.Down ? 1f : 0f) - (_up.Down ? 1f : 0f);
    }
}

/// <summary>
/// Named input actions (ADR 0011): a game registers the actions it reads at load (<see cref="Button"/>, <see cref="Axis1"/>, <see cref="Axis"/>) and
/// gets handles the runtime updates once per frame from the bindings (the game's <c>input.json</c> over <see cref="InputBindings.RuntimeDefaults"/>).
/// In automation runs every action reads neutral, so runs stay hermetic. No allocation per frame.
/// </summary>
public sealed class InputMap
{
    /// <summary>The runtime's quit action (Escape by default).</summary>
    public const string QUIT = "host.quit";

    private readonly IKeySource _source;
    private readonly bool _automation;
    private readonly Dictionary<string, object> _registered = new(StringComparer.Ordinal);
    private InputButton[] _buttons = [];
    private InputAxis1[] _axes1 = [];
    private InputAxis2[] _axes2 = [];
    private InputBindings? _game;
    private bool _started;
    private float _scrollPending;

    internal InputMap(IKeySource source, bool automation)
    {
        _source = source;
        _automation = automation;
    }

    /// <summary>Scroll wheel steps since the previous frame (0 in automation runs).</summary>
    public float Scroll { get; private set; }

    /// <summary>Uses the game's bindings (they take precedence over the runtime defaults). Before the first frame.</summary>
    public void Use(InputBindings bindings)
    {
        ThrowIfStarted();
        _game = bindings;
    }

    /// <summary>
    /// Lets a game be loaded after the loop has started: a start menu calls it right before that game's load, which may then use its
    /// bindings and register its actions. The next frame closes registration again.
    /// </summary>
    public void ReopenRegistration() => _started = false;

    /// <summary>The button action <paramref name="name"/>; the same handle for every call.</summary>
    public InputButton Button(string name) => Register(name, InputActionKind.Button, b => new InputButton(name, b.Codes[0]), ref _buttons);

    /// <summary>The 1D axis action <paramref name="name"/> (prev, next).</summary>
    public InputAxis1 Axis1(string name) => Register(name, InputActionKind.Axis1, b => new InputAxis1(name, b.Codes), ref _axes1);

    /// <summary>The 2D axis action <paramref name="name"/> (up, down, left, right).</summary>
    public InputAxis2 Axis(string name) => Register(name, InputActionKind.Axis2, b => new InputAxis2(name, b.Codes), ref _axes2);

    /// <summary>Whether the key of this code is bound to <paramref name="action"/> (a button), for event callbacks such as quit.</summary>
    internal bool IsBound(string action, int code)
    {
        if (!Find(action, out var binding, out _) || binding.Kind != InputActionKind.Button)
            return false;
        return Array.IndexOf(binding.Codes[0], code) >= 0;
    }

    internal void AddScroll(float steps) => _scrollPending += steps;

    /// <summary>Every bound action (the game's file over the runtime defaults) and whether the game registered it, for the probe.</summary>
    internal IEnumerable<(InputBinding Binding, bool Registered)> Bindings()
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var source in new[] { _game, InputBindings.RuntimeDefaults })
        {
            if (source is null)
                continue;
            foreach (var name in source.Actions.Order(StringComparer.Ordinal))
            {
                if (seen.Add(name) && source.TryGet(name, out var binding))
                    yield return (binding, _registered.ContainsKey(name));
            }
        }
    }

    /// <summary>
    /// The first input code bound to an action, for the probe to hold: buttons need no direction, axes take up, down, left, right
    /// (2D) or prev, next (1D). Null when the action or the direction is unknown.
    /// </summary>
    internal int? CodeFor(string action, string? direction)
    {
        if (!Find(action, out var binding, out _))
            return null;
        var index = (binding.Kind, direction) switch
        {
            (InputActionKind.Button, null) => 0,
            (InputActionKind.Axis1, "prev") => 0,
            (InputActionKind.Axis1, "next") => 1,
            (InputActionKind.Axis2, "up") => 0,
            (InputActionKind.Axis2, "down") => 1,
            (InputActionKind.Axis2, "left") => 2,
            (InputActionKind.Axis2, "right") => 3,
            _ => -1,
        };
        return index >= 0 ? binding.Codes[index][0] : null;
    }

    /// <summary>Reads the inputs once for this frame (the runtime calls it before the game's update).</summary>
    internal void Update()
    {
        _started = true;
        Scroll = _automation ? 0f : _scrollPending;
        _scrollPending = 0f;
        foreach (var button in _buttons)
            button.Update(_source, _automation);
        foreach (var axis in _axes1)
            axis.Update(_source, _automation);
        foreach (var axis in _axes2)
            axis.Update(_source, _automation);
    }

    private T Register<T>(string name, InputActionKind kind, Func<InputBinding, T> create, ref T[] list)
        where T : class
    {
        if (_registered.TryGetValue(name, out var existing))
            return existing as T ?? throw new InvalidOperationException($"Input action '{name}' is already registered as another kind");
        ThrowIfStarted();
        if (!Find(name, out var binding, out var source))
            throw new ContentException(_game?.Source ?? InputBindings.RuntimeDefaults.Source, $"actions '{name}'", "has no binding (the game reads this action)");
        if (binding.Kind != kind)
            throw new ContentException(source, $"actions '{name}'", $"is bound as {binding.Kind}, the game reads it as {kind}");
        var handle = create(binding);
        Array.Resize(ref list, list.Length + 1);
        list[^1] = handle;
        _registered.Add(name, handle);
        return handle;
    }

    private bool Find(string name, out InputBinding binding, out string source)
    {
        if (_game is not null && _game.TryGet(name, out binding))
        {
            source = _game.Source;
            return true;
        }

        source = InputBindings.RuntimeDefaults.Source;
        return InputBindings.RuntimeDefaults.TryGet(name, out binding);
    }

    private void ThrowIfStarted()
    {
        if (_started)
            throw new InvalidOperationException("Input actions are registered at load, before the first frame");
    }
}
