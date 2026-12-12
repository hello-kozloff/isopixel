using Brutal.GlfwApi;
using Brutal.ImGuiApi;
using Isopixel.Core.Iso;

namespace Sample.Character;

/// <summary>
/// Pan with WASD or arrows (or drag with the left or middle mouse button), zoom with the scroll wheel in whole
/// steps. Ignores the mouse while ImGui wants it. Works in device pixels so the camera snaps correctly.
/// </summary>
internal sealed class CameraController
{
    private const float KEY_PAN_DEVICE_PIXELS_PER_SECOND = 900f;

    private readonly GlfwWindow _window;
    private float _scrollSteps;

    /// <summary>Whether WASD and arrows pan the camera (off while they drive the player).</summary>
    public bool KeyPan { get; set; } = true;

    /// <summary>Zoom about the screen centre instead of the cursor (while following: the follow camera would pull back what moved).</summary>
    public bool ZoomAtCentre { get; set; }

    private bool _dragging;
    private float _lastX;
    private float _lastY;

    public CameraController(GlfwWindow window)
    {
        _window = window;
        window.OnScroll += (_, offset) => _scrollSteps += (float)offset.Y;
    }

    public void Update(IsoCamera camera, float deltaSeconds)
    {
        var framebuffer = _window.FramebufferSize;
        var scale = framebuffer.X / (float)Math.Max(1, _window.Size.X);
        var cursorX = (float)_window.CursorX * scale;
        var cursorY = (float)_window.CursorY * scale;
        var uiWantsMouse = ImGui.GetIO().WantCaptureMouse;

        var steps = (int)MathF.Truncate(_scrollSteps);
        if (steps != 0 && !uiWantsMouse)
        {
            if (ZoomAtCentre)
                camera.ZoomBy(steps, framebuffer.X * 0.5f, framebuffer.Y * 0.5f, framebuffer.X, framebuffer.Y);
            else
                camera.ZoomBy(steps, cursorX, cursorY, framebuffer.X, framebuffer.Y);
            _scrollSteps -= steps;
        }
        else if (uiWantsMouse)
        {
            _scrollSteps = 0;
        }

        var held = !uiWantsMouse && (IsPressed((int)_window.GetMouseButton(GlfwMouseButton.Left)) || IsPressed((int)_window.GetMouseButton(GlfwMouseButton.Middle)));
        if (held && _dragging)
            camera.PanByDevicePixels(cursorX - _lastX, cursorY - _lastY);
        _dragging = held;
        _lastX = cursorX;
        _lastY = cursorY;

        if (!KeyPan)
            return;

        var move = KEY_PAN_DEVICE_PIXELS_PER_SECOND * deltaSeconds;
        var dx = 0f;
        var dy = 0f;
        if (IsDown(GlfwKey.A) || IsDown(GlfwKey.Left))
            dx += move;
        if (IsDown(GlfwKey.D) || IsDown(GlfwKey.Right))
            dx -= move;
        if (IsDown(GlfwKey.W) || IsDown(GlfwKey.Up))
            dy += move;
        if (IsDown(GlfwKey.S) || IsDown(GlfwKey.Down))
            dy -= move;
        if (dx != 0 || dy != 0)
            camera.PanByDevicePixels(dx, dy);
    }

    private static bool IsPressed(int action) => action == Glfw.Constants.GLFW_PRESS;

    private bool IsDown(GlfwKey key) => IsPressed((int)_window.GetKey(key));
}
