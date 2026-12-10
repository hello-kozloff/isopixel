namespace Game.World;

/// <summary>
/// Live knobs of the visibility and camera features (M7.5), edited from the ImGui Visibility panel. Defaults are the shipped values; no file format yet.
/// </summary>
public sealed class VisibilityTuning
{
    /// <summary>See-through hole around the player for occluders the cutaway does not handle.</summary>
    public bool Hole { get; set; } = true;

    /// <summary>Hole radius in art pixels.</summary>
    public float HoleRadius { get; set; } = 112f;

    /// <summary>Opacity of occluders in the clear core of the hole.</summary>
    public float HoleMinAlpha { get; set; }

    /// <summary>Cut the walls in front of the player's room.</summary>
    public bool Cutaway { get; set; } = true;

    /// <summary>Art pixels a cut wall keeps above its base.</summary>
    public float CutawayStub { get; set; } = Game.World.Cutaway.STUB;

    /// <summary>Seconds a wall takes to go down to its stub or back up.</summary>
    public float CutawaySeconds { get; set; } = 0.2f;

    /// <summary>Line of sight, view cone and fog of war.</summary>
    public bool LineOfSight { get; set; } = true;

    /// <summary>Hide levels above the player where they would cover them.</summary>
    public bool LevelCut { get; set; } = true;

    // Debug overlays drawn over the scene by the client.
    public bool ShowRoom { get; set; }
}
