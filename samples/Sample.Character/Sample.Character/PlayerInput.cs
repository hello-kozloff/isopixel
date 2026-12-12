using Brutal.GlfwApi;
using Brutal.ImGuiApi;

namespace Sample.Character;

/// <summary>
/// WASD or arrows move the player in screen directions (W is up on screen, which is -x, -y in the world). F toggles
/// camera follow; with follow off the same keys pan the camera instead and the player stands still. With
/// <paramref name="automation"/> no key is read: Follow and Occlusion keep their values, Aim and Run stay off and the intent
/// comes only from <see cref="Scripted"/>.
/// </summary>
internal sealed class PlayerInput(GlfwWindow window, bool automation = false)
{
    private bool _followKeyDown;

    private bool _occlusionKeyDown;

    public bool Follow { get; set; } = true;

    /// <summary>O toggles the see-through hole around the player (for comparing).</summary>
    public bool Occlusion { get; private set; } = true;

    public (float X, float Y) Intent { get; private set; }

    /// <summary>When set, replaces the keys as the movement intent (screen right, screen down), for scripted smoke runs.</summary>
    public (float Right, float Down)? Scripted { get; set; }

    /// <summary>Space held: aiming (the player faces the cursor, the camera pans toward it).</summary>
    public bool Aim { get; private set; }

    /// <summary>Shift held: running instead of walking.</summary>
    public bool Run { get; private set; }

    public void Update()
    {
        if (automation)
        {
            Aim = false;
            Run = false;
            var (r, d) = Follow ? Scripted ?? default : default;
            Intent = (r + d, d - r);
            return;
        }

        var f = IsDown(GlfwKey.F);
        if (f && !_followKeyDown && !ImGui.GetIO().WantCaptureKeyboard)
            Follow = !Follow;
        _followKeyDown = f;

        var o = IsDown(GlfwKey.O);
        if (o && !_occlusionKeyDown && !ImGui.GetIO().WantCaptureKeyboard)
            Occlusion = !Occlusion;
        _occlusionKeyDown = o;

        Aim = Follow && IsDown(GlfwKey.Space) && !ImGui.GetIO().WantCaptureKeyboard;
        Run = Follow && (IsDown(GlfwKey.LeftShift) || IsDown(GlfwKey.RightShift)) && !ImGui.GetIO().WantCaptureKeyboard;
        if (!Follow)
        {
            Intent = default;
            return;
        }

        var right = (IsDown(GlfwKey.D) || IsDown(GlfwKey.Right) ? 1f : 0f) - (IsDown(GlfwKey.A) || IsDown(GlfwKey.Left) ? 1f : 0f);
        var down = (IsDown(GlfwKey.S) || IsDown(GlfwKey.Down) ? 1f : 0f) - (IsDown(GlfwKey.W) || IsDown(GlfwKey.Up) ? 1f : 0f);
        if (Scripted is { } scripted)
            (right, down) = scripted;
        // Screen right is world (+1, -1), screen down is world (+1, +1).
        Intent = (right + down, down - right);
    }

    private bool IsDown(GlfwKey key) => (int)window.GetKey(key) == Glfw.Constants.GLFW_PRESS;
}
