
namespace Isopixel.Modules.CharacterVisibility;

/// <summary>
/// Live knobs of the visibility and camera features (M7.5), edited from the ImGui Visibility panel. Defaults are the shipped values; no file format yet.
/// </summary>
public sealed class VisibilityTuning
{
    /// <summary>Default seconds a cut wall stays down after it stops being cut, so turning in a doorway does not pump the walls.</summary>
    public const float CUTAWAY_HOLD = Isopixel.Modules.BuildingInteriors.Cutaway.DEFAULT_HOLD_SECONDS;

    /// <summary>Default seconds a building stays collapsed after it stops covering the player.</summary>
    public const float COLLAPSE_HOLD = Isopixel.Modules.BuildingInteriors.ViewCut.DEFAULT_HOLD_SECONDS;

    /// <summary>Default seconds an entity takes to fade out of or into sight.</summary>
    public const float ENTITY_FADE = 0.3f;

    /// <summary>Default seconds a cell's shade takes from never seen to in sight (half that from seen to in sight).</summary>
    public const float SIGHT_FADE = 0.25f;

    /// <summary>Default seconds a storey or a collapsing building takes to fade in or out.</summary>
    public const float LEVEL_FADE = 0.2f;

    /// <summary>See-through hole around the player for occluders the cutaway does not handle.</summary>
    public bool Hole { get; set; } = true;

    /// <summary>Hole radius in art pixels.</summary>
    public float HoleRadius { get; set; } = 112f;

    /// <summary>Opacity of occluders in the clear core of the hole.</summary>
    public float HoleMinAlpha { get; set; }

    /// <summary>Cut the walls in front of the player's room.</summary>
    public bool Cutaway { get; set; } = true;

    /// <summary>Art pixels a cut wall keeps above its base.</summary>
    public float CutawayStub { get; set; } = Isopixel.Modules.BuildingInteriors.Cutaway.STUB;

    /// <summary>Seconds a wall takes to go down to its stub or back up; 0 cuts at once (the default: a sliding wall read as lag).</summary>
    public float CutawaySeconds { get; set; }

    /// <summary>Seconds a storey or a collapsing building takes to fade in or out.</summary>
    public float LevelFadeSeconds { get; set; } = LEVEL_FADE;

    /// <summary>Seconds a cut wall stays down after it stops being cut.</summary>
    public float CutawayHoldSeconds { get; set; } = CUTAWAY_HOLD;

    /// <summary>Seconds a building stays collapsed after it stops covering.</summary>
    public float CollapseHoldSeconds { get; set; } = COLLAPSE_HOLD;

    /// <summary>Seconds an entity takes to fade out of or into sight.</summary>
    public float EntityFadeSeconds { get; set; } = ENTITY_FADE;

    /// <summary>Seconds a cell's line of sight shade takes from never seen to in sight.</summary>
    public float SightFadeSeconds { get; set; } = SIGHT_FADE;

    /// <summary>Line of sight, view cone and fog of war.</summary>
    public bool LineOfSight { get; set; } = true;

    /// <summary>Hide levels above the player where they would cover them.</summary>
    public bool LevelCut { get; set; } = true;

    /// <summary>Camera locked on the player (centre of the screen, no spring, no look-ahead); off for the spring follow below.</summary>
    public bool CameraLocked { get; set; } = true;

    /// <summary>Aim cursor stencil: tall sprites under the cursor turn see-through while aiming (Project Zomboid B42). Off by default.</summary>
    public bool CursorHole { get; set; }

    /// <summary>Follow camera spring rate, 1/s (Isopixel.Modules.CharacterCamera.CameraRig).</summary>
    public float CameraFrequency { get; set; } = 14f;

    /// <summary>Seconds of walking the camera leads by (capped at 64 art px).</summary>
    public float LookAheadSeconds { get; set; } = 0.35f;

    // Debug overlays drawn over the scene by the client.
    public bool ShowRoom { get; set; }
}
