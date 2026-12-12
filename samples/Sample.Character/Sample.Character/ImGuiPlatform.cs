using Brutal.GlfwApi;
using Brutal.ImGuiApi;
using Brutal.ImGuiApi.Backends;
using Brutal.Numerics;

namespace Sample.Character;

/// <summary>
/// ImGui platform glue. Input events, clipboard and key mapping come from Brutal's <see cref="GlfwBackend"/>
/// (constructed once, its callbacks stay registered). Its NewFrame is skipped: on macOS it costs about 1.1 ms per
/// frame (p99 4 to 10 ms) because it refreshes monitors, queries window attributes and sets MousePassthrough
/// every frame (BRUTAL 53e63be, PlatformBackends/GlfwBackend.cs). We do only what a single window needs.
/// <para>
/// Not done compared to the stock NewFrame: monitor refresh (only used by ImGui multi-viewports, which we do not
/// enable), io.WantSetMousePos, MousePassthrough, gamepads. Mouse position still arrives through the stock cursor
/// callbacks. Pass <c>useStockNewFrame</c> to compare.
/// </para>
/// </summary>
internal sealed class ImGuiPlatform : IDisposable
{
    private readonly GlfwWindow _window;
    private readonly GlfwBackend _stock;
    private readonly bool _useStockNewFrame;
    private readonly GlfwCursor[] _cursors = new GlfwCursor[(int)ImGuiMouseCursor.COUNT];
    private double _lastTime;
    private ImGuiMouseCursor _appliedCursor = ImGuiMouseCursor.COUNT;

    public ImGuiPlatform(GlfwWindow window, bool useStockNewFrame)
    {
        _window = window;
        _useStockNewFrame = useStockNewFrame;
        _stock = new GlfwBackend(window, GlfwBackend.ClientApi.Vulkan);

        _cursors[(int)ImGuiMouseCursor.Arrow] = Glfw.CreateCursor(GlfwStandardCursor.Arrow);
        _cursors[(int)ImGuiMouseCursor.TextInput] = Glfw.CreateCursor(GlfwStandardCursor.IBeam);
        _cursors[(int)ImGuiMouseCursor.ResizeNS] = Glfw.CreateCursor(GlfwStandardCursor.VResize);
        _cursors[(int)ImGuiMouseCursor.ResizeEW] = Glfw.CreateCursor(GlfwStandardCursor.HResize);
        _cursors[(int)ImGuiMouseCursor.Hand] = Glfw.CreateCursor(GlfwStandardCursor.Hand);
    }

    public void NewFrame()
    {
        if (_useStockNewFrame)
        {
            _stock.NewFrame();
            return;
        }

        var io = ImGui.GetIO();
        var size = _window.Size;
        io.DisplaySize = float2.Unpack(size);
        io.DisplayFramebufferScale = size.X == 0 || size.Y == 0 ? float2.One : float2.Unpack(_window.FramebufferSize) / float2.Unpack(size);

        // Glfw.Time can repeat or go backwards on some systems; ImGui needs a positive step.
        var time = Glfw.Time;
        if (time <= _lastTime)
            time = _lastTime + 0.00001;
        io.DeltaTime = _lastTime > 0.0 ? (float)(time - _lastTime) : 1f / 60f;
        _lastTime = time;

        UpdateCursor(io);
    }

    public void Dispose()
    {
        _stock.Dispose();
        foreach (var cursor in _cursors)
        {
            if (!cursor.IsNull())
                cursor.Dispose();
        }
    }

    /// <summary>Sets the OS cursor only when ImGui's wish changes, instead of every frame.</summary>
    private void UpdateCursor(ImGuiIOPtr io)
    {
        if (io.ConfigFlags.HasFlag(ImGuiConfigFlags.NoMouseCursorChange))
            return;

        var wanted = ImGui.GetMouseCursor();
        if (wanted == _appliedCursor)
            return;
        _appliedCursor = wanted;

        if (wanted == ImGuiMouseCursor.None)
        {
            _window.SetInputMode(GlfwInputMode.Cursor, (int)GlfwCursorMode.Hidden);
            return;
        }

        var cursor = _cursors[(int)wanted];
        if (cursor.IsNull())
            cursor = _cursors[(int)ImGuiMouseCursor.Arrow];
        _window.SetCursor(cursor);
        _window.SetInputMode(GlfwInputMode.Cursor, (int)GlfwCursorMode.Normal);
    }
}
