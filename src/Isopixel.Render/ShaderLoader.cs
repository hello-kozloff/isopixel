using Brutal.VulkanApi;
using Brutal.VulkanApi.Abstractions;
using Brutal;

namespace Isopixel.Render;

/// <summary>Creates shader modules from the SPIR-V embedded by the build (Isopixel.Render.Shaders.&lt;file&gt;.spv).</summary>
internal static unsafe class ShaderLoader
{
    public static VkShaderModule Load(DeviceEx device, string name)
    {
        var resource = $"Isopixel.Render.Shaders.{name}.spv";
        using var stream =
            typeof(ShaderLoader).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException($"Shader resource {resource} is missing from {typeof(ShaderLoader).Assembly.GetName().Name}");
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        fixed (byte* code = bytes)
        {
            return device.CreateShaderModule(new VkShaderModuleCreateInfo { CodeSize = (ByteSize64)bytes.Length, Code = (int*)code }, null);
        }
    }
}
