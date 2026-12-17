using Brutal.GlfwApi;
using Brutal.ImGuiApi;

namespace Isopixel.Runtime.Input;

/// <summary>Raw input from the GLFW window (GetKey, GetMouseButton) and ImGui's capture flags, as the hand-written controls read them before E1.</summary>
internal sealed class GlfwKeySource(GlfwWindow window) : IKeySource
{
    public bool KeyboardCaptured => ImGui.GetIO().WantCaptureKeyboard;

    public bool MouseCaptured => ImGui.GetIO().WantCaptureMouse;

    public bool IsDown(int code) => code >= InputBindings.MOUSE_BASE
        ? (int)window.GetMouseButton((GlfwMouseButton)(code - InputBindings.MOUSE_BASE)) == Glfw.Constants.GLFW_PRESS
        : (int)window.GetKey((GlfwKey)code) == Glfw.Constants.GLFW_PRESS;
}
