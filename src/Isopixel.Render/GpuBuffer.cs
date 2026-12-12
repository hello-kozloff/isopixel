using Brutal;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Abstractions;

namespace Isopixel.Render;

/// <summary>
/// Host-visible, host-coherent buffer, mapped for its whole lifetime. On Apple silicon this is unified memory,
/// so writes need no staging copy. Other GPUs take the same path until a device-local upload path is needed.
/// </summary>
public sealed unsafe class GpuBuffer : IDisposable
{
    private readonly DeviceEx _device;

    public GpuBuffer(VulkanContext context, long size, VkBufferUsageFlags usage)
    {
        _device = context.Device;
        Size = size;
        Buffer = _device.CreateBuffer(new VkBufferCreateInfo { Size = (ByteSize64)size, Usage = usage, SharingMode = VkSharingMode.Exclusive }, null);
        Memory = _device.AllocateMemory(
            context.PhysicalDevice,
            Buffer,
            VkMemoryPropertyFlags.HostVisibleBit | VkMemoryPropertyFlags.HostCoherentBit,
            null
        );
        _device.BindBufferMemory(Buffer, Memory, (ByteSize64)0);
        var mapInfo = new MapInfo(Memory);
        Mapped = (byte*)_device.MapMemory<byte>(in mapInfo);
    }

    public long Size { get; }

    public VkBuffer Buffer { get; }

    public VkDeviceMemory Memory { get; }

    public byte* Mapped { get; }

    public Span<T> AsSpan<T>(int count)
        where T : unmanaged => new(Mapped, count);

    public void Dispose()
    {
        _device.UnmapMemory(Memory);
        _device.DestroyBuffer(Buffer, null);
        _device.FreeMemory(Memory, null);
    }
}
