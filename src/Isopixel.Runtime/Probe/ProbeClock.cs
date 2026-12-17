namespace Isopixel.Runtime.Probe;

/// <summary>
/// The probe's hold on game time: pause (frames keep rendering, the game gets a zero time step), single steps of a fixed time step while
/// paused, and a time scale. <see cref="Apply"/> turns the host's frame time into the one the game sees.
/// </summary>
internal sealed class ProbeClock
{
    public bool Paused { get; set; }

    public float TimeScale { get; set; } = 1f;

    /// <summary>Frames still to step while paused.</summary>
    public int StepFrames { get; private set; }

    public float StepSeconds { get; private set; } = 1f / 120f;

    public void Step(int frames, float seconds)
    {
        Paused = true;
        StepFrames += Math.Max(1, frames);
        StepSeconds = seconds;
    }

    public float Apply(float deltaSeconds)
    {
        if (StepFrames > 0)
        {
            StepFrames--;
            return StepSeconds;
        }

        return Paused ? 0f : deltaSeconds * TimeScale;
    }
}
