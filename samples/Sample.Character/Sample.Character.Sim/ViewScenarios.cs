namespace Sample.Character;

/// <summary>
/// A fixed viewpoint in the demo town for captures and visibility metrics: the player's cell, level and facing (an index of
/// Isopixel.Sim.Facing8: 0 is world +x, 1 is +x +y, 2 is +y, 6 is -y) and the hour of a frozen day.
/// </summary>
public sealed record ViewScenario(string Name, int X, int Y, int Level, int Facing, float Hour);

/// <summary>
/// The viewpoints M7.5 is measured with (see docs/history/prototype/plans/M7.5-visibility-camera.md), plus "peek" (M7.7: outside house 7 with the nose to
/// its ground-floor window at 16,33, facing north into the room). Coordinates refer to <see cref="DemoTown"/>: house 7 (cells 14..22 x
/// 26..32, 3 storeys, door at 19,33, stairs over 15..17,27 climbing +x) and house 5 (26..33 x 14..21, 4 storeys).
/// </summary>
public static class ViewScenarios
{
    public static readonly ViewScenario[] All =
    [
        new("inside", 19, 30, 0, 1, 12f),
        new("upper", 19, 30, 1, 1, 12f),
        new("behind4", 30, 12, 0, 1, 12f),
        new("street", 20, 24, 0, 1, 12f),
        new("doorway", 19, 33, 0, 6, 12f),
        new("stairs", 15, 27, 0, 0, 12f),
        new("peek", 16, 33, 0, 6, 12f),
    ];

    /// <summary>The scenario with this name; throws for an unknown one.</summary>
    public static ViewScenario Get(string name)
    {
        foreach (var scenario in All)
        {
            if (scenario.Name == name)
                return scenario;
        }

        throw new ArgumentException($"Unknown scenario '{name}'", nameof(name));
    }
}
