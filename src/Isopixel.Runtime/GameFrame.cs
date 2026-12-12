using System.Diagnostics;
using Brutal.Numerics;

namespace Isopixel.Runtime;

/// <summary>One frame of the host loop, as the game sees it.</summary>
public readonly struct GameFrame
{
    private readonly long _worldStart;

    internal GameFrame(int index, float deltaSeconds, double periodMs, int2 framebuffer, float2 contentScale, long worldStart, bool auditFrame)
    {
        Index = index;
        DeltaSeconds = deltaSeconds;
        PeriodMs = periodMs;
        Framebuffer = framebuffer;
        ContentScale = contentScale;
        _worldStart = worldStart;
        AuditFrame = auditFrame;
    }

    /// <summary>Frames finished before this one (splash frames not counted).</summary>
    public int Index { get; }

    /// <summary>Paced frame time, at most 0.1 s; a fixed 1/120 s with <see cref="HostOptions.FixedStep"/>.</summary>
    public float DeltaSeconds { get; }

    /// <summary>Wall time since the previous frame started.</summary>
    public double PeriodMs { get; }

    public int2 Framebuffer { get; }

    public float2 ContentScale { get; }

    /// <summary>Wall-clock seconds since the world started (after the splash), read at the moment of the call.</summary>
    public double SecondsSinceWorldStart => Stopwatch.GetElapsedTime(_worldStart).TotalSeconds;

    /// <summary>The frame <see cref="HostOptions.CapturePath"/> captures: the game may set <see cref="SceneOutput.AuditLine"/>.</summary>
    public bool AuditFrame { get; }
}
