
namespace Isopixel.Modules.CharacterVisibility;

/// <summary>
/// Live knobs of the visibility and camera features (M7.5), edited from the ImGui Visibility panel. Defaults are the shipped values; no file format yet.
/// </summary>
public sealed class VisibilityTuning
{
    /// <summary>Default seconds a building stays collapsed after it stops covering the player.</summary>
    public const float COLLAPSE_HOLD = Isopixel.Modules.BuildingInteriors.ViewCut.DEFAULT_HOLD_SECONDS;

    /// <summary>Default seconds an entity takes to fade out of or into sight.</summary>
    public const float ENTITY_FADE = 0.3f;

    /// <summary>Default seconds a cell's shade takes from never seen to in sight (half that from seen to in sight).</summary>
    public const float SIGHT_FADE = 0.25f;

    /// <summary>Default seconds a storey takes to fade in or out after a level change (a collapse is instant).</summary>
    public const float LEVEL_FADE = 0.2f;

    /// <summary>Default hole radius in art pixels.</summary>
    public const float HOLE_RADIUS = 112f;

    /// <summary>Default follow camera spring rate, 1/s.</summary>
    public const float CAMERA_FREQUENCY = 14f;

    /// <summary>Default seconds of walking the camera leads by.</summary>
    public const float LOOK_AHEAD = 0.35f;

    /// <summary>See-through hole around the player for occluders the cutaway does not handle.</summary>
    public bool Hole { get; set; } = true;

    /// <summary>Hole radius in art pixels.</summary>
    public float HoleRadius { get; set; } = HOLE_RADIUS;

    /// <summary>Opacity of occluders in the clear core of the hole.</summary>
    public float HoleMinAlpha { get; set; }

    /// <summary>Cut the walls in front of the player's room.</summary>
    public bool Cutaway { get; set; } = true;

    /// <summary>Art pixels a cut wall keeps above its base.</summary>
    public float CutawayStub { get; set; } = Isopixel.Modules.BuildingInteriors.Cutaway.STUB;

    /// <summary>Radius of the rounded corners where the cut ends at a room's left and right corners, art pixels (0: square).</summary>
    public float CutawayCornerRadius { get; set; } = Isopixel.Modules.BuildingInteriors.Cutaway.CORNER_RADIUS;

    /// <summary>How thick walls show, art pixels of their top face on screen (the art's slab by default, <see cref="WALL_THICKNESS"/>); the cut's cap follows it.</summary>
    public float WallThickness { get; set; } = WALL_THICKNESS;

    /// <summary>The art's wall slab on screen, art pixels (the renderer's SpriteInstance.CUT_BASE_OFFSET).</summary>
    public const float WALL_THICKNESS = 3.84f;

    /// <summary>Seconds a storey takes to fade in or out after a level change (a collapse is instant).</summary>
    public float LevelFadeSeconds { get; set; } = LEVEL_FADE;

    /// <summary>Seconds a building stays collapsed after it stops covering.</summary>
    public float CollapseHoldSeconds { get; set; } = COLLAPSE_HOLD;

    /// <summary>Seconds an entity takes to fade out of or into sight.</summary>
    public float EntityFadeSeconds { get; set; } = ENTITY_FADE;

    /// <summary>Seconds a cell's line of sight shade takes from never seen to in sight.</summary>
    public float SightFadeSeconds { get; set; } = SIGHT_FADE;

    /// <summary>How far the player sees, in cells.</summary>
    public float SightRange { get; set; } = VisionField.RANGE;

    /// <summary>Full angle of the view cone in degrees.</summary>
    public float ConeDegrees { get; set; } = VisionField.CONE_DEGREES;

    /// <summary>Radius in cells seen whatever the facing (behind and at the sides).</summary>
    public float PerceptionCells { get; set; } = VisionField.PERCEPTION;

    /// <summary>Line of sight, view cone and fog of war.</summary>
    public bool LineOfSight { get; set; } = true;

    /// <summary>Hide levels above the player where they would cover them.</summary>
    public bool LevelCut { get; set; } = true;

    /// <summary>Camera locked on the player (centre of the screen, no spring, no look-ahead); off for the spring follow below.</summary>
    public bool CameraLocked { get; set; } = true;

    /// <summary>Aim cursor stencil: tall sprites under the cursor turn see-through while aiming (Project Zomboid B42). Off by default.</summary>
    public bool CursorHole { get; set; }

    /// <summary>Follow camera spring rate, 1/s (Isopixel.Modules.CharacterCamera.CameraRig).</summary>
    public float CameraFrequency { get; set; } = CAMERA_FREQUENCY;

    /// <summary>Seconds of walking the camera leads by (capped at 64 art px).</summary>
    public float LookAheadSeconds { get; set; } = LOOK_AHEAD;

    // Debug overlays drawn over the scene by the client.
    public bool ShowRoom { get; set; }

    /// <summary>Line of sight, cone, perception circle and sight fade back to their defaults.</summary>
    public void ResetSight()
    {
        LineOfSight = true;
        SightRange = VisionField.RANGE;
        ConeDegrees = VisionField.CONE_DEGREES;
        PerceptionCells = VisionField.PERCEPTION;
        SightFadeSeconds = SIGHT_FADE;
        EntityFadeSeconds = ENTITY_FADE;
    }

    /// <summary>The see-through holes back to their defaults.</summary>
    public void ResetHole()
    {
        Hole = true;
        HoleRadius = HOLE_RADIUS;
        HoleMinAlpha = 0f;
        CursorHole = false;
    }

    /// <summary>Cutaway, level cut and their timings back to their defaults.</summary>
    public void ResetBuildings()
    {
        Cutaway = true;
        CutawayStub = Isopixel.Modules.BuildingInteriors.Cutaway.STUB;
        CutawayCornerRadius = Isopixel.Modules.BuildingInteriors.Cutaway.CORNER_RADIUS;
        WallThickness = WALL_THICKNESS;
        LevelCut = true;
        LevelFadeSeconds = LEVEL_FADE;
        CollapseHoldSeconds = COLLAPSE_HOLD;
    }

    /// <summary>The camera settings back to their defaults.</summary>
    public void ResetCamera()
    {
        CameraLocked = true;
        CameraFrequency = CAMERA_FREQUENCY;
        LookAheadSeconds = LOOK_AHEAD;
    }

    /// <summary>Every setting back to its default; the debug overlays are switched off.</summary>
    public void ResetAll()
    {
        ResetSight();
        ResetHole();
        ResetBuildings();
        ResetCamera();
        ShowRoom = false;
    }
}
