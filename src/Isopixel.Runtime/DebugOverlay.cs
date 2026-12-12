using Brutal.ImGuiApi;
using Brutal.Numerics;
using Brutal.VulkanApi;
using Isopixel.Core.Iso;
using Isopixel.Render;

namespace Isopixel.Runtime;

/// <summary>M0 debug window: GPU identity, frame timings, allocations, swapchain state. Draws without allocating.</summary>
internal sealed class DebugOverlay(GpuInfo gpu, bool validation)
{
    // Order matches the Combo items below.
    private static readonly VkPresentModeKHR[] _presentModes =
    [
        VkPresentModeKHR.FifoKHR,
        VkPresentModeKHR.ImmediateKHR,
        VkPresentModeKHR.MailboxKHR,
    ];

    public void Draw(FrameStats stats, WorldStats world, bool worldMode, FrameRenderer renderer, IsoCamera camera, int2 windowSize, int2 framebufferSize, float2 contentScale)
    {
        ImGui.SetNextWindowPos(new float2(12, 12), ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowBgAlpha(0.85f);
        if (ImGui.Begin("Isopixel M5"u8, ImGuiWindowFlags.AlwaysAutoResize))
        {
            ImGui.SeparatorText("GPU"u8);
            ImGui.Text($"{gpu.DeviceName} ({gpu.DeviceType})");
            ImGui.Text($"Vulkan {gpu.ApiVersion}, {gpu.DriverName} {gpu.DriverInfo}");
            ImGui.Text($"Validation: {(validation ? "on" : "off")}, errors {VulkanContext.ValidationErrorCount}, warnings {VulkanContext.ValidationWarningCount}");

            ImGui.SeparatorText("Frame (main thread)"u8);
            var period = stats.PeriodMs.Average();
            ImGui.Text($"Period {period:F2} ms ({(period > 0 ? 1000f / period : 0f):F0} FPS), p99 {stats.PeriodMs.Percentile(0.99f):F2}, max {stats.PeriodMs.Max():F2}");
            ImGui.Text($"CPU work {stats.CpuWorkMs.Average():F3} ms, p99 {stats.CpuWorkMs.Percentile(0.99f):F3}, max {stats.CpuWorkMs.Max():F3}");
            ImGui.Text($"Platform {stats.PlatformMs.Average():F3}, UI {stats.UiMs.Average():F3}, record {stats.RecordMs.Average():F3} ms");
            ImGui.Text($"Fence {stats.FenceWaitMs.Average():F2}, acquire {stats.AcquireMs.Average():F2}, submit {stats.SubmitMs.Average():F2}, present {stats.PresentMs.Average():F3} ms");
            ImGui.PlotLines("period ms"u8, stats.PeriodMs.Values, stats.PeriodMs.OldestIndex, default, 0f, 40f, new float2(320, 60));

            ImGui.SeparatorText("Scene"u8);
            ImGui.Text($"Sprites {stats.SpritesDrawn} drawn of {stats.SpritesTotal}, dropped {renderer.Sprites.Dropped}, build {stats.SceneMs.Average():F3} ms");
            ImGui.Text($"Zoom {camera.Zoom}x, center {camera.CenterX:F0}, {camera.CenterY:F0}");

            if (worldMode)
            {
                ImGui.SeparatorText("World"u8);
                ImGui.Text($"Chunks {world.LoadedChunks} loaded, {world.GeneratedChunks} generated, {world.EvictedChunks} evicted, gen {world.GenerateMs.Average():F2} ms/batch");
                ImGui.Text($"Meshes {world.MeshCount} ({world.MeshBytes / 1024} KiB), rebuilds {world.RebuildsThisFrame} this frame, {world.TotalRebuilds} total");
                ImGui.Text($"Hover tile {world.HoverX}, {world.HoverY}; level {world.EditLevel}; brush {world.SelectedTile}; edits {world.Edits}");
                ImGui.Text($"Entities {world.Entities}, tick {world.TickMs.Average():F3} ms avg, {world.TickMs.Max():F3} max, ticks this frame {world.TicksThisFrame}");
                ImGui.Text($"WASD moves the player, F toggles camera follow (now {(world.Follow ? "on" : "off")})");
                var viewLevel = world.ViewLevel >= Isopixel.World.Chunk.LEVELS - 1 ? "all" : world.ViewLevel.ToString(System.Globalization.CultureInfo.InvariantCulture);
                ImGui.Text($"View level {viewLevel} (upper floors hide while you are under a roof)");
                ImGui.Text($"Time {world.Hour:F1} h (hold T to run time), L places a lamp");
                ImGui.Text($"Room {world.RoomCells} cells, cut edges {world.CutEdges}, collapsed {world.Collapsed}");
                ImGui.Text("RMB place, Shift+RMB clear, 1-9 or Q/E brush, [ ] level"u8);
            }

            ImGui.SeparatorText("Allocations"u8);
            ImGui.Text($"Last frame {stats.LastFrameAllocatedBytes} B, steady total {stats.SteadyAllocatedBytes} B over {stats.SteadyFrames} frames");
            ImGui.Text($"GC collections gen0 {GC.CollectionCount(0)}, gen1 {GC.CollectionCount(1)}, gen2 {GC.CollectionCount(2)}");

            ImGui.SeparatorText("Swapchain"u8);
            var swapchain = renderer.Swapchain;
            ImGui.Text($"{swapchain.Extent.Width}x{swapchain.Extent.Height}, {swapchain.ImageCount} images, {SurfaceSelection.PresentModeName(swapchain.PresentMode)}, rebuilds {renderer.SwapchainRebuildCount}");
            ImGui.Text($"Window {windowSize.X}x{windowSize.Y}, framebuffer {framebufferSize.X}x{framebufferSize.Y}, scale {contentScale.X:F2}");

            if (ImGui.CollapsingHeader("Credits"u8))
            {
                // BRUTAL license 2.1: copyright notice on the credits screen.
                ImGui.Text("BRUTAL game development framework is"u8);
                ImGui.Text("Copyright (c) 2024 Ahwoo Limited."u8);
                ImGui.Text("Built with BRUTAL under the BRUTAL License v1.0."u8);
                ImGui.Text("www.ahwoo.com/brutal"u8);
            }

            var selected = Array.IndexOf(_presentModes, renderer.RequestedPresentMode);
            if (ImGui.Combo("Present mode"u8, ref selected, "FIFO (vsync)\0IMMEDIATE\0MAILBOX\0\0"u8))
                renderer.RequestPresentMode(_presentModes[selected]);
        }
        ImGui.End();
    }
}
