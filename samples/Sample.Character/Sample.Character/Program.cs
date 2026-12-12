using Brutal.GlfwApi;
using Brutal.ImGuiApi;
using Brutal.Logging;
using Brutal.VulkanApi;
using Sample.Character;
using Microsoft.Extensions.Logging;

var options = ClientOptions.Parse(args);

LogSystem.Initialize(builder =>
{
    builder.SetMinimumLevel(LogLevel.Information);
    builder.AddConsole();
});

if (!Glfw.Init())
{
    var errorCode = Glfw.GetError(out var errorMessage);
    throw new InvalidOperationException($"Failed to initialize GLFW: {errorCode}, {errorMessage}");
}

// GLFW can't find BRUTAL's Vulkan loader by itself; touching Vulkan first loads it (samples/Demo/DemoVulkan.cs).
_ = Vulkan.GetInstanceProcAddr;

var imguiContext = ImGui.CreateContext();
try
{
    return ClientApp.Run(options);
}
finally
{
    ImGui.DestroyContext(imguiContext);
    Glfw.Terminate();
}
