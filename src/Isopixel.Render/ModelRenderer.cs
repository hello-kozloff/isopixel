using Brutal;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Abstractions;
using Isopixel.Core.Iso;
using Isopixel.Core.Models;

namespace Isopixel.Render;

/// <summary>
/// Instanced skinned-mesh drawing for one model: vertices, indices and the pre-sampled animation palette live in
/// storage buffers (vertex pulling, like the sprite pass), instances are written per frame into a mapped buffer, one
/// draw per frame. Runs inside the sprite pass so meshes and sprites share one depth buffer; see
/// <c>Shaders/model.vert</c> for the projection and depth rules. Needs <see cref="SceneView"/> from the sprite pass.
/// </summary>
public sealed unsafe class ModelRenderer : IDisposable
{
    private const int PUSH_SIZE = 32;

    private readonly record struct PushData(float OriginX, float OriginY, float Width, float Height, float Zoom, float DepthScale, float DepthBias, uint JointCount);

    private readonly VulkanContext _context;
    private readonly DeviceEx _device;
    private readonly GpuBuffer _vertices;
    private readonly GpuBuffer _indices;
    private readonly GpuBuffer _palette;
    private readonly GpuBuffer[] _instanceBuffers;
    private readonly VkDescriptorSetLayout _setLayout;
    private readonly VkDescriptorPool _pool;
    private readonly VkDescriptorSet[] _sets;
    private readonly VkPipelineLayout _pipelineLayout;
    private readonly VkPipeline _pipeline;
    private readonly uint _jointCount;
    private readonly int _indexCount;
    private int _count;

    public ModelRenderer(VulkanContext context, ModelData model, AnimationPalette palette, VkFormat colorFormat, int framesInFlight, int capacity)
    {
        _context = context;
        _device = context.Device;
        Capacity = capacity;
        _jointCount = (uint)palette.JointCount;
        _indexCount = model.Indices.Length;

        _vertices = Upload(model.Vertices, ModelVertex.SIZE);
        _indices = Upload(model.Indices, sizeof(uint));
        _palette = Upload(palette.Matrices, sizeof(float) * 16);
        _instanceBuffers = new GpuBuffer[framesInFlight];
        for (var i = 0; i < framesInFlight; i++)
            _instanceBuffers[i] = new GpuBuffer(context, (long)capacity * ModelInstance.SIZE, VkBufferUsageFlags.StorageBufferBit);

        var bindings = stackalloc VkDescriptorSetLayoutBinding[4];
        for (var b = 0; b < 4; b++)
        {
            bindings[b] = new VkDescriptorSetLayoutBinding
            {
                Binding = b,
                DescriptorType = VkDescriptorType.StorageBuffer,
                DescriptorCount = 1,
                StageFlags = VkShaderStageFlags.VertexBit,
            };
        }

        _setLayout = _device.CreateDescriptorSetLayout(new VkDescriptorSetLayoutCreateInfo { BindingCount = 4, Bindings = bindings }, null);

        var poolSize = new VkDescriptorPoolSize { Type = VkDescriptorType.StorageBuffer, DescriptorCount = framesInFlight * 4 };
        _pool = _device.CreateDescriptorPool(new VkDescriptorPoolCreateInfo { MaxSets = framesInFlight, PoolSizeCount = 1, PoolSizes = &poolSize }, null);

        _sets = new VkDescriptorSet[framesInFlight];
        var infos = stackalloc VkDescriptorBufferInfo[4];
        for (var i = 0; i < framesInFlight; i++)
        {
            var layout = _setLayout;
            _device.AllocateDescriptorSets(new VkDescriptorSetAllocateInfo { DescriptorPool = _pool, DescriptorSetCount = 1, SetLayouts = &layout }, _sets.AsSpan(i, 1));

            infos[0] = Whole(_vertices);
            infos[1] = Whole(_indices);
            infos[2] = Whole(_palette);
            infos[3] = Whole(_instanceBuffers[i]);
            var writes = new VkWriteDescriptorSet[4];
            for (var b = 0; b < 4; b++)
            {
                writes[b] = new VkWriteDescriptorSet
                {
                    DstSet = _sets[i],
                    DstBinding = b,
                    DescriptorCount = 1,
                    DescriptorType = VkDescriptorType.StorageBuffer,
                    BufferInfo = &infos[b],
                };
            }

            _device.UpdateDescriptorSets(writes, []);
        }

        var pushRange = new VkPushConstantRange { StageFlags = VkShaderStageFlags.VertexBit, Offset = (ByteSize32)0, Size = (ByteSize32)PUSH_SIZE };
        _pipelineLayout = _device.CreatePipelineLayout([_setLayout], [pushRange], null);
        _pipeline = CreatePipeline(colorFormat);
    }

    public int Capacity { get; }

    public int Count => _count;

    /// <summary>Instances that did not fit the buffer this frame (dropped, not an error).</summary>
    public int Dropped { get; private set; }

    /// <summary>Starts a frame's instance list in the buffer of the given frame slot.</summary>
    public Span<ModelInstance> Begin(int frameSlot)
    {
        _count = 0;
        Dropped = 0;
        return new Span<ModelInstance>(_instanceBuffers[frameSlot].Mapped, Capacity);
    }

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

        var push = new PushData(view.OriginX, view.OriginY, extent.Width, extent.Height, view.Zoom, 1f / IsoProjection.DEPTH_RANGE, view.DepthBias, _jointCount);
        commandBuffer.PushConstants(_pipelineLayout, VkShaderStageFlags.VertexBit, (ByteSize)0, push);
        commandBuffer.Draw(_indexCount, _count, 0, 0);
    }

    public void Dispose()
    {
        _device.WaitIdle();
        _device.DestroyPipeline(_pipeline, null);
        _device.DestroyPipelineLayout(_pipelineLayout, null);
        _device.DestroyDescriptorPool(_pool, null);
        _device.DestroyDescriptorSetLayout(_setLayout, null);
        foreach (var buffer in _instanceBuffers)
            buffer.Dispose();
        _palette.Dispose();
        _indices.Dispose();
        _vertices.Dispose();
    }

    private static VkDescriptorBufferInfo Whole(GpuBuffer buffer) =>
        new() { Buffer = buffer.Buffer, Offset = (ByteSize64)0, Range = (ByteSize64)buffer.Size };

    private GpuBuffer Upload<T>(T[] data, int elementSize)
        where T : unmanaged
    {
        var buffer = new GpuBuffer(_context, Math.Max(16L, (long)data.Length * elementSize), VkBufferUsageFlags.StorageBufferBit);
        data.AsSpan().CopyTo(buffer.AsSpan<T>(data.Length));
        return buffer;
    }

    private VkPipeline CreatePipeline(VkFormat colorFormat)
    {
        var vert = ShaderLoader.Load(_device, "model.vert");
        var frag = ShaderLoader.Load(_device, "model.frag");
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
                // No culling: the projection flips handedness and meshes are small; the depth test hides back faces.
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
}
