using Brutal;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Abstractions;
using Isopixel.Core.Iso;

namespace Isopixel.Render;

/// <summary>Where the scene is looking, in iso art pixels. Built by the client from <see cref="IsoCamera"/>.</summary>
/// <remarks><paramref name="DimBelow"/>: floor tiles whose cell is on a lower level are drawn at x0.85 light (the player is upstairs); 0 dims nothing.
/// <paramref name="Cursor"/>: the aim cursor in art pixels while aiming (a second, depth-free hole), null otherwise.
/// <paramref name="WallThickness"/>: how thick walls show, art pixels of their top face on screen (the art's slab is
/// <see cref="SpriteInstance.CUT_BASE_OFFSET"/>; sprite.frag redraws the top faces and the cut's cap that deep).</remarks>
public readonly record struct SceneView(float OriginX, float OriginY, int Zoom, float DepthBias = 0f, SceneLight? Light = null, SeeThroughHole? Hole = null, int DimBelow = 0, (float X, float Y)? Cursor = null,
    float WallThickness = SpriteInstance.CUT_BASE_OFFSET);

/// <summary>Sun colour and ambient floor as linear multipliers, applied to lit sprites by the vertex shader.</summary>
public readonly record struct SceneLight(float SunR, float SunG, float SunB, float AmbientR, float AmbientG, float AmbientB)
{
    /// <summary>No shading at all: lit sprites look as authored.</summary>
    public static SceneLight Full => new(1f, 1f, 1f, 0f, 0f, 0f);

    /// <summary>Light for an hour of the day, see <see cref="Isopixel.World.DayCycle"/>.</summary>
    public static SceneLight AtHour(float hour)
    {
        var (r, g, b) = Isopixel.World.DayCycle.Sun(hour);
        var (ar, ag, ab) = Isopixel.World.DayCycle.Ambient;
        return new SceneLight(r, g, b, ar, ag, ab);
    }
}

/// <summary>
/// Instanced sprite drawing: all sprites of a frame are written into a mapped storage buffer and drawn with one
/// call (6 vertices per instance, no vertex buffers). Pipeline state follows Vulkan 1.3 dynamic rendering.
/// Shader interface: Shaders/sprite.vert (set 0: binding 0 sprites, binding 1 atlas; push constants below).
/// </summary>
public sealed unsafe class SpriteRenderer : IDisposable
{
    private const int PUSH_SIZE = 124;

    private readonly record struct PushData(float OriginX, float OriginY, float Width, float Height, float Zoom, float DepthScale, float DepthBias, float SunR, float SunG, float SunB, float AmbientR, float AmbientG, float AmbientB,
        float HoleX, float HoleY, float HoleDepth, float HoleOn, float HoleRadius, float HoleMinAlpha, float DimBelow,
        float HoleCellX, float HoleCellY, float HoleLevel, float CursorX, float CursorY, float CursorOn,
        float SightX, float SightY, float SightLevel, float SightOn, float WallThickness);

    private readonly VulkanContext _context;
    private readonly DeviceEx _device;
    private readonly GpuBuffer[] _instanceBuffers;
    private readonly GpuBuffer[] _sightBuffers;
    private readonly int[] _sightVersions;
    private float _sightX;
    private float _sightY;
    private float _sightLevel;
    private float _sightOn;
    private readonly VkDescriptorSetLayout _setLayout;
    private readonly VkDescriptorPool _pool;
    private readonly VkDescriptorSet[] _sets;
    private readonly VkPipelineLayout _pipelineLayout;
    private readonly VkPipeline _pipeline;
    private int _count;

    public SpriteRenderer(VulkanContext context, TextureArray atlas, VkFormat colorFormat, int framesInFlight, int capacity)
    {
        _context = context;
        _device = context.Device;
        Capacity = capacity;

        _instanceBuffers = new GpuBuffer[framesInFlight];
        for (var i = 0; i < framesInFlight; i++)
            _instanceBuffers[i] = new GpuBuffer(context, (long)capacity * SpriteInstance.SIZE, VkBufferUsageFlags.StorageBufferBit);
        _sightBuffers = new GpuBuffer[framesInFlight];
        _sightVersions = new int[framesInFlight];
        for (var i = 0; i < framesInFlight; i++)
        {
            _sightBuffers[i] = new GpuBuffer(context, SightMask.SIDE * SightMask.SIDE * 2, VkBufferUsageFlags.StorageBufferBit);
            new Span<byte>(_sightBuffers[i].Mapped, SightMask.SIDE * SightMask.SIDE * 2).Clear();
            _sightVersions[i] = -1;
        }

        var bindings = stackalloc VkDescriptorSetLayoutBinding[3];
        bindings[0] = new VkDescriptorSetLayoutBinding
        {
            Binding = 0,
            DescriptorType = VkDescriptorType.StorageBuffer,
            DescriptorCount = 1,
            StageFlags = VkShaderStageFlags.VertexBit,
        };
        bindings[1] = new VkDescriptorSetLayoutBinding
        {
            Binding = 1,
            DescriptorType = VkDescriptorType.CombinedImageSampler,
            DescriptorCount = 1,
            StageFlags = VkShaderStageFlags.FragmentBit,
        };
        bindings[2] = new VkDescriptorSetLayoutBinding
        {
            Binding = 2,
            DescriptorType = VkDescriptorType.StorageBuffer,
            DescriptorCount = 1,
            StageFlags = VkShaderStageFlags.VertexBit,
        };
        _setLayout = _device.CreateDescriptorSetLayout(
            new VkDescriptorSetLayoutCreateInfo { BindingCount = 3, Bindings = bindings },
            null
        );

        var poolSizes = stackalloc VkDescriptorPoolSize[2];
        poolSizes[0] = new VkDescriptorPoolSize { Type = VkDescriptorType.StorageBuffer, DescriptorCount = framesInFlight * 2 };
        poolSizes[1] = new VkDescriptorPoolSize { Type = VkDescriptorType.CombinedImageSampler, DescriptorCount = framesInFlight };
        _pool = _device.CreateDescriptorPool(
            new VkDescriptorPoolCreateInfo { MaxSets = framesInFlight, PoolSizeCount = 2, PoolSizes = poolSizes },
            null
        );

        _sets = new VkDescriptorSet[framesInFlight];
        for (var i = 0; i < framesInFlight; i++)
        {
            var layout = _setLayout;
            _device.AllocateDescriptorSets(new VkDescriptorSetAllocateInfo { DescriptorPool = _pool, DescriptorSetCount = 1, SetLayouts = &layout }, _sets.AsSpan(i, 1));

            var bufferInfo = new VkDescriptorBufferInfo { Buffer = _instanceBuffers[i].Buffer, Offset = (ByteSize64)0, Range = (ByteSize64)_instanceBuffers[i].Size };
            var sightInfo = new VkDescriptorBufferInfo { Buffer = _sightBuffers[i].Buffer, Offset = (ByteSize64)0, Range = (ByteSize64)_sightBuffers[i].Size };
            var imageInfo = new VkDescriptorImageInfo
            {
                Sampler = atlas.Sampler,
                ImageView = atlas.View,
                ImageLayout = VkImageLayout.ShaderReadOnlyOptimal,
            };
            _device.UpdateDescriptorSets(
                [
                    new VkWriteDescriptorSet
                    {
                        DstSet = _sets[i],
                        DstBinding = 0,
                        DescriptorCount = 1,
                        DescriptorType = VkDescriptorType.StorageBuffer,
                        BufferInfo = &bufferInfo,
                    },
                    new VkWriteDescriptorSet
                    {
                        DstSet = _sets[i],
                        DstBinding = 1,
                        DescriptorCount = 1,
                        DescriptorType = VkDescriptorType.CombinedImageSampler,
                        ImageInfo = &imageInfo,
                    },
                    new VkWriteDescriptorSet
                    {
                        DstSet = _sets[i],
                        DstBinding = 2,
                        DescriptorCount = 1,
                        DescriptorType = VkDescriptorType.StorageBuffer,
                        BufferInfo = &sightInfo,
                    },
                ],
                []
            );
        }

        var pushRange = new VkPushConstantRange
        {
            StageFlags = VkShaderStageFlags.VertexBit | VkShaderStageFlags.FragmentBit,
            Offset = (ByteSize32)0,
            Size = (ByteSize32)PUSH_SIZE,
        };
        _pipelineLayout = _device.CreatePipelineLayout([_setLayout], [pushRange], null);
        _pipeline = CreatePipeline(colorFormat);
    }

    public int Capacity { get; }

    public int Count => _count;

    /// <summary>Sprites that did not fit the buffer this frame (dropped, not an error).</summary>
    public int Dropped { get; private set; }

    /// <summary>Starts a frame's sprite list in the buffer of the given frame slot.</summary>
    public Span<SpriteInstance> Begin(int frameSlot)
    {
        _count = 0;
        Dropped = 0;
        return new Span<SpriteInstance>(_instanceBuffers[frameSlot].Mapped, Capacity);
    }

    /// <summary>
    /// Line of sight for this frame slot's draw (binding 2): copies the window into the slot's buffer when it changed since the slot
    /// last saw it. <see cref="ClearSight"/> switches the shading off.
    /// </summary>
    public void SetSight(int frameSlot, in SightMask sight)
    {
        if (_sightVersions[frameSlot] != sight.Version)
        {
            sight.Packed.CopyTo(new Span<uint>(_sightBuffers[frameSlot].Mapped, sight.Packed.Length));
            _sightVersions[frameSlot] = sight.Version;
        }

        (_sightX, _sightY, _sightLevel, _sightOn) = (sight.OriginX & 4095, sight.OriginY & 4095, sight.Level, 1f);
    }

    /// <summary>No line of sight shading for the next draws (no viewer, or a stress scene).</summary>
    public void ClearSight() => _sightOn = 0f;

    /// <summary>Sets how many instances of the span returned by <see cref="Begin"/> are valid.</summary>
    public void SetCount(int count)
    {
        _count = Math.Min(count, Capacity);
        Dropped = Math.Max(0, count - Capacity);
    }

    public void Record(CommandBuffer commandBuffer, int frameSlot, VkExtent2D extent, in SceneView view)
    {
        if (_count == 0)
            return;

        commandBuffer.BindPipeline(VkPipelineBindPoint.Graphics, _pipeline);
        commandBuffer.SetViewport(0, [new VkViewport { Width = extent.Width, Height = extent.Height, MinDepth = 0f, MaxDepth = 1f }]);
        commandBuffer.SetScissor(0, [new VkRect2D(extent)]);
        var set = _sets[frameSlot];
        commandBuffer.BindDescriptorSets(VkPipelineBindPoint.Graphics, _pipelineLayout, 0, [set], []);

        var light = view.Light ?? SceneLight.Full;
        var push = new PushData(view.OriginX, view.OriginY, extent.Width, extent.Height, view.Zoom, 1f / IsoProjection.DEPTH_RANGE, view.DepthBias,
            light.SunR, light.SunG, light.SunB, light.AmbientR, light.AmbientG, light.AmbientB,
            view.Hole?.X ?? 0f, view.Hole?.Y ?? 0f, view.Hole?.Depth ?? 0f, view.Hole is null ? 0f : 1f,
            view.Hole?.HoleRadius ?? SeeThroughHole.RADIUS, view.Hole?.CoreAlpha ?? SeeThroughHole.MIN_ALPHA, view.DimBelow,
            (view.Hole?.CellX ?? 0) & 4095, (view.Hole?.CellY ?? 0) & 4095, view.Hole?.Level ?? 0,
            view.Cursor?.X ?? 0f, view.Cursor?.Y ?? 0f, view.Cursor is null ? 0f : 1f,
            _sightX, _sightY, _sightLevel, _sightOn, view.WallThickness);
        commandBuffer.PushConstants(_pipelineLayout, VkShaderStageFlags.VertexBit | VkShaderStageFlags.FragmentBit, (ByteSize)0, push);
        commandBuffer.Draw(6, _count, 0, 0);
    }

    public void Dispose()
    {
        _device.WaitIdle();
        _device.DestroyPipeline(_pipeline, null);
        _device.DestroyPipelineLayout(_pipelineLayout, null);
        _device.DestroyDescriptorPool(_pool, null);
        _device.DestroyDescriptorSetLayout(_setLayout, null);
        foreach (var buffer in _sightBuffers)
            buffer.Dispose();
        foreach (var buffer in _instanceBuffers)
            buffer.Dispose();
    }

    private VkPipeline CreatePipeline(VkFormat colorFormat)
    {
        var vert = LoadShader("sprite.vert");
        var frag = LoadShader("sprite.frag");
        try
        {
            fixed (byte* entry = "main\0"u8)
            {
                var stages = stackalloc VkPipelineShaderStageCreateInfo[2];
                stages[0] = new VkPipelineShaderStageCreateInfo { Stage = VkShaderStageFlags.VertexBit, Module = vert, Name = entry };
                stages[1] = new VkPipelineShaderStageCreateInfo { Stage = VkShaderStageFlags.FragmentBit, Module = frag, Name = entry };

                var vertexInput = new VkPipelineVertexInputStateCreateInfo();
                var inputAssembly = new VkPipelineInputAssemblyStateCreateInfo { Topology = VkPrimitiveTopology.TriangleList };
                var viewportState = new VkPipelineViewportStateCreateInfo { ViewportCount = 1, ScissorCount = 1 };
                var raster = new VkPipelineRasterizationStateCreateInfo
                {
                    PolygonMode = VkPolygonMode.Fill,
                    CullMode = VkCullModeFlags.None,
                    FrontFace = VkFrontFace.CounterClockwise,
                    LineWidth = 1f,
                };
                var multisample = new VkPipelineMultisampleStateCreateInfo { RasterizationSamples = VkSampleCountFlags._1Bit };
                var depth = new VkPipelineDepthStencilStateCreateInfo
                {
                    DepthTestEnable = true,
                    DepthWriteEnable = true,
                    DepthCompareOp = VkCompareOp.GreaterOrEqual,
                };
                var blendAttachment = new VkPipelineColorBlendAttachmentState
                {
                    BlendEnable = false,
                    ColorWriteMask = VkColorComponentFlags.RBit | VkColorComponentFlags.GBit | VkColorComponentFlags.BBit | VkColorComponentFlags.ABit,
                };
                var blend = new VkPipelineColorBlendStateCreateInfo { AttachmentCount = 1, Attachments = &blendAttachment };
                var dynamicStates = stackalloc VkDynamicState[2];
                dynamicStates[0] = VkDynamicState.Viewport;
                dynamicStates[1] = VkDynamicState.Scissor;
                var dynamic = new VkPipelineDynamicStateCreateInfo { DynamicStateCount = 2, DynamicStates = dynamicStates };

                var format = colorFormat;
                var rendering = new VkPipelineRenderingCreateInfo
                {
                    ColorAttachmentCount = 1,
                    ColorAttachmentFormats = &format,
                    DepthAttachmentFormat = DepthTarget.FORMAT,
                };

                var info = new VkGraphicsPipelineCreateInfo
                {
                    Next = &rendering,
                    StageCount = 2,
                    Stages = stages,
                    VertexInputState = &vertexInput,
                    InputAssemblyState = &inputAssembly,
                    ViewportState = &viewportState,
                    RasterizationState = &raster,
                    MultisampleState = &multisample,
                    DepthStencilState = &depth,
                    ColorBlendState = &blend,
                    DynamicState = &dynamic,
                    Layout = _pipelineLayout,
                };
                return _device.CreateGraphicsPipeline(VkPipelineCache.NullHandle, info, null);
            }
        }
        finally
        {
            _device.DestroyShaderModule(vert, null);
            _device.DestroyShaderModule(frag, null);
        }
    }

    private VkShaderModule LoadShader(string name) => ShaderLoader.Load(_device, name);
}
