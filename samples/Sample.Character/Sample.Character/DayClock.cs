using Isopixel.Render;
using Isopixel.Runtime.Input;

namespace Sample.Character;

/// <summary>
/// Time of day for the light. Presentation clock for now (it moves with the frame clock, not the simulation tick), so it
/// is not saved or replayed; M9 moves it into the world state. Hold <c>time</c> (T) to run time at 2 hours per second
/// (not in automation runs, which read no keys).
/// </summary>
internal sealed class DayClock(InputMap input, float startHour, float daySeconds, bool automation = false)
{
    private readonly InputButton _fast = input.Button("time");

    private const float FAST_HOURS_PER_SECOND = 2f;

    public float Hour { get; private set; } = startHour;

    public SceneLight Light => SceneLight.AtHour(Hour);

    public void Update(float deltaSeconds)
    {
        if (!automation && _fast.Down)
            Hour += FAST_HOURS_PER_SECOND * deltaSeconds;
        else if (daySeconds > 0f)
            Hour += 24f * deltaSeconds / daySeconds;
        Hour -= MathF.Floor(Hour / 24f) * 24f;
    }
}
