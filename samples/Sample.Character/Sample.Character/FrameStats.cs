using Isopixel.Core.Diagnostics;
using Isopixel.Render;

namespace Sample.Character;

/// <summary>Per-frame main-thread measurements for the debug overlay and the smoke report.</summary>
internal sealed class FrameStats
{
    public const int HISTORY = 240;

    public RollingSamples PeriodMs { get; } = new(HISTORY);

    /// <summary>Main-thread work we own: platform + UI build + command recording. Excludes fence, acquire, submit, present.</summary>
    public RollingSamples CpuWorkMs { get; } = new(HISTORY);

    public RollingSamples FenceWaitMs { get; } = new(HISTORY);

    public RollingSamples AcquireMs { get; } = new(HISTORY);

    public RollingSamples PresentMs { get; } = new(HISTORY);

    public RollingSamples RecordMs { get; } = new(HISTORY);

    /// <summary>vkQueueSubmit. On MoltenVK with synchronous submits this includes Metal encoding and the drawable wait.</summary>
    public RollingSamples SubmitMs { get; } = new(HISTORY);

    /// <summary>GLFW platform backend NewFrame (input, cursor, monitors).</summary>
    public RollingSamples PlatformMs { get; } = new(HISTORY);

    /// <summary>Scene build: culling and writing sprite instances into the mapped buffer, plus camera input.</summary>
    public RollingSamples SceneMs { get; } = new(HISTORY);

    public int SpritesDrawn { get; set; }

    public int SpritesTotal { get; set; }

    /// <summary>ImGui frame building (input, widgets, ImGui.Render) on the main thread.</summary>
    public RollingSamples UiMs { get; } = new(HISTORY);

    /// <summary>First steady-state frames that allocated, to find the source quickly.</summary>
    public List<int> AllocatingFrames { get; } = new(8);

    public long LastFrameAllocatedBytes { get; private set; }

    public long SteadyAllocatedBytes { get; private set; }

    public int SteadyFramesWithAllocations { get; private set; }

    public int SteadyFrames { get; private set; }

    public void Record(int frame, double periodMs, double platformMs, double uiMs, double sceneMs, in FrameTimings timings, long allocatedBytes, bool steadyState)
    {
        PlatformMs.Add((float)platformMs);
        UiMs.Add((float)uiMs);
        SceneMs.Add((float)sceneMs);
        RecordMs.Add((float)timings.RecordMs);
        SubmitMs.Add((float)timings.SubmitMs);
        PeriodMs.Add((float)periodMs);
        CpuWorkMs.Add((float)(platformMs + uiMs + sceneMs + timings.RecordMs));
        FenceWaitMs.Add((float)timings.FenceWaitMs);
        AcquireMs.Add((float)timings.AcquireMs);
        PresentMs.Add((float)timings.PresentMs);
        LastFrameAllocatedBytes = allocatedBytes;

        if (!steadyState)
            return;
        SteadyFrames++;
        SteadyAllocatedBytes += allocatedBytes;
        if (allocatedBytes <= 0)
            return;
        SteadyFramesWithAllocations++;
        if (AllocatingFrames.Count < AllocatingFrames.Capacity)
            AllocatingFrames.Add(frame);
    }
}
