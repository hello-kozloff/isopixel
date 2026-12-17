using Brutal.ImGuiApi;
using Isopixel.Core.Iso;
using Isopixel.Runtime.Input;

namespace Isopixel.Runtime;

/// <summary>
/// Pan with the <c>tools.pan</c> axis (WASD or arrows) or drag with <c>tools.drag</c> (left or middle mouse button), zoom with the scroll
/// wheel in whole steps. Ignores the mouse while ImGui wants it. Works in device pixels so the camera snaps correctly.
/// </summary>
public sealed class CameraController
{
    private const float KEY_PAN_DEVICE_PIXELS_PER_SECOND = 900f;

    private readonly GameContext _context;
    private readonly InputAxis2 _pan;
    private readonly InputButton _drag;
    private float _scrollSteps;

    /// <summary>Whether WASD and arrows pan the camera (off while they drive the player).</summary>
    public bool KeyPan { get; set; } = true;

    /// <summary>Zoom about the screen centre instead of the cursor (while following: the follow camera would pull back what moved).</summary>
    public bool ZoomAtCentre { get; set; }

    private bool _dragging;
    private float _lastX;
    private float _lastY;

    /// <summary>Registers the <c>tools.pan</c> and <c>tools.drag</c> actions: create it at load.</summary>
    public CameraController(GameContext context)
    {
        _context = context;
        _pan = context.Input.Axis("tools.pan");
        _drag = context.Input.Button("tools.drag");
    }

    public void Update(IsoCamera camera, float deltaSeconds)
    {
        var window = _context.Window;
        var framebuffer = window.FramebufferSize;
        var scale = framebuffer.X / (float)Math.Max(1, window.Size.X);
        var cursorX = (float)window.CursorX * scale;
        var cursorY = (float)window.CursorY * scale;
        var uiWantsMouse = ImGui.GetIO().WantCaptureMouse;

        _scrollSteps += _context.Input.Scroll;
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

        var held = _drag.Down;
        if (held && _dragging)
            camera.PanByDevicePixels(cursorX - _lastX, cursorY - _lastY);
        _dragging = held;
        _lastX = cursorX;
        _lastY = cursorY;

        if (!KeyPan)
            return;

        var move = KEY_PAN_DEVICE_PIXELS_PER_SECOND * deltaSeconds;
        var dx = -_pan.X * move;
        var dy = -_pan.Y * move;
        if (dx != 0 || dy != 0)
            camera.PanByDevicePixels(dx, dy);
    }
}
