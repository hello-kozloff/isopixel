namespace Isopixel.Render;

/// <summary>
/// Main-thread time spent in each step of the last frame, in milliseconds.
/// On MoltenVK, Submit can include waiting for a drawable (vsync), because Metal encoding happens at submit.
/// </summary>
public readonly record struct FrameTimings(double FenceWaitMs, double AcquireMs, double RecordMs, double SubmitMs, double PresentMs);
