using Brutal.ImGuiApi;
using Brutal.Numerics;
using Isopixel.Core.Iso;
using Isopixel.Modules.BuildingInteriors;

namespace Isopixel.Modules.CharacterVisibility;

/// <summary>
/// ImGui panel for the visibility features (M7.5): switches, live sliders bound to <see cref="VisibilityTuning"/>, and debug overlays
/// drawn into the background draw list over the scene. Draws without allocating.
/// </summary>
public sealed class VisibilityPanel(VisibilityTuning tuning)
{
    private const float ITEM_WIDTH = 170f;

    public void Draw(IsoCamera camera, int2 framebuffer, float2 contentScale, VisibilitySystem visibility)
    {
        // Top right, clear of the host's stats window and the sample's panels on the left.
        var viewport = ImGui.GetMainViewport();
        var corner = new float2(viewport.WorkPos.X + viewport.WorkSize.X - 12f, viewport.WorkPos.Y + 12f);
        float2? pivot = new float2(1f, 0f);
        ImGui.SetNextWindowPos(corner, ImGuiCond.FirstUseEver, pivot);
        ImGui.SetNextWindowBgAlpha(0.85f);
        if (ImGui.Begin("Visibility"u8, ImGuiWindowFlags.AlwaysAutoResize))
        {
            ImGui.PushItemWidth(ITEM_WIDTH);
            if (ImGui.SmallButton("Reset all"u8))
                tuning.ResetAll();
            ImGui.SetItemTooltip("Every setting back to its default"u8);
            ImGui.SameLine();
            ImGui.TextDisabled("Ctrl+click a slider to type a value"u8);

            DrawSight();
            DrawHole();
            DrawBuildings();
            DrawCamera();

            if (ImGui.CollapsingHeader("Overlays"u8, ImGuiTreeNodeFlags.None))
            {
                var b = tuning.ShowRoom;
                if (ImGui.Checkbox("Room cells"u8, ref b))
                    tuning.ShowRoom = b;
                ImGui.SetItemTooltip("Outline the cells of the player's room"u8);
            }

            ImGui.PopItemWidth();
        }

        ImGui.End();

        if (tuning.ShowRoom && visibility.Room != 0)
            DrawRoom(camera, framebuffer, contentScale, visibility.Structure, visibility.Room, visibility.Level);
    }

    // Copy, edit, assign back: properties cannot be passed by ref, and a setter lambda would allocate a closure per call.
    private void DrawSight()
    {
        if (!ImGui.CollapsingHeader("Sight"u8, ImGuiTreeNodeFlags.DefaultOpen))
            return;
        ImGui.PushID("sight"u8);
        var b = tuning.LineOfSight;
        if (ImGui.Checkbox("Line of sight"u8, ref b))
            tuning.LineOfSight = b;
        ImGui.SetItemTooltip("Line of sight, view cone and fog of war; off shows everything"u8);
        ImGui.SameLine();
        if (ImGui.SmallButton("Reset"u8))
            tuning.ResetSight();

        ImGui.BeginDisabled(!tuning.LineOfSight);
        var f = tuning.SightRange;
        if (Slide("Range"u8, ref f, 1f, VisionField.RADIUS, "%.1f cells"u8))
            tuning.SightRange = f;
        ImGui.SetItemTooltip("How far the player sees ahead"u8);
        f = tuning.ConeDegrees;
        if (Slide("View cone"u8, ref f, 30f, 360f, "%.0f deg"u8))
            tuning.ConeDegrees = f;
        ImGui.SetItemTooltip("Full angle seen ahead, up to the sight radius"u8);
        f = tuning.PerceptionCells;
        if (Slide("Perception"u8, ref f, 0f, 6f, "%.1f cells"u8))
            tuning.PerceptionCells = f;
        ImGui.SetItemTooltip("Radius seen whatever the facing: behind and at the sides"u8);
        f = tuning.SightFadeSeconds;
        if (Slide("Sight fade"u8, ref f, 0f, 1f, "%.2f s"u8))
            tuning.SightFadeSeconds = f;
        ImGui.SetItemTooltip("Time a cell's shade takes to change"u8);
        f = tuning.EntityFadeSeconds;
        if (Slide("Entity fade"u8, ref f, 0f, 1f, "%.2f s"u8))
            tuning.EntityFadeSeconds = f;
        ImGui.SetItemTooltip("Time an entity takes to fade out of or into sight"u8);
        ImGui.EndDisabled();
        ImGui.PopID();
    }

    private void DrawHole()
    {
        if (!ImGui.CollapsingHeader("See-through"u8, ImGuiTreeNodeFlags.None))
            return;
        ImGui.PushID("hole"u8);
        var b = tuning.Hole;
        if (ImGui.Checkbox("Hole around the player (O)"u8, ref b))
            tuning.Hole = b;
        ImGui.SetItemTooltip("Occluders the cutaway does not handle turn see-through around the player"u8);
        ImGui.SameLine();
        if (ImGui.SmallButton("Reset"u8))
            tuning.ResetHole();

        ImGui.BeginDisabled(!tuning.Hole);
        var f = tuning.HoleRadius;
        if (Slide("Radius"u8, ref f, 32f, 320f, "%.0f px"u8))
            tuning.HoleRadius = f;
        f = tuning.HoleMinAlpha;
        if (Slide("Core alpha"u8, ref f, 0f, 1f, "%.2f"u8))
            tuning.HoleMinAlpha = f;
        ImGui.SetItemTooltip("Opacity of occluders in the clear core of the hole"u8);
        ImGui.EndDisabled();

        b = tuning.CursorHole;
        if (ImGui.Checkbox("Cursor see-through (aim)"u8, ref b))
            tuning.CursorHole = b;
        ImGui.SetItemTooltip("Tall sprites under the cursor turn see-through while aiming"u8);
        ImGui.PopID();
    }

    private void DrawBuildings()
    {
        if (!ImGui.CollapsingHeader("Buildings"u8, ImGuiTreeNodeFlags.None))
            return;
        ImGui.PushID("buildings"u8);
        var b = tuning.Cutaway;
        if (ImGui.Checkbox("Wall cutaway"u8, ref b))
            tuning.Cutaway = b;
        ImGui.SetItemTooltip("Cut the walls in front of the player's room down to stubs"u8);
        ImGui.SameLine();
        if (ImGui.SmallButton("Reset"u8))
            tuning.ResetBuildings();

        ImGui.BeginDisabled(!tuning.Cutaway);
        var f = tuning.CutawayStub;
        if (Slide("Stub"u8, ref f, 0f, 48f, "%.0f px"u8))
            tuning.CutawayStub = f;
        ImGui.SetItemTooltip("Height a cut wall keeps above its base"u8);
        f = tuning.CutawayCornerRadius;
        if (Slide("Corner radius"u8, ref f, 0f, 48f, "%.0f px"u8))
            tuning.CutawayCornerRadius = f;
        ImGui.SetItemTooltip("Rounding where the cut rises to full height at a room's left and right corners"u8);
        ImGui.EndDisabled();
        f = tuning.WallThickness;
        if (Slide("Wall thickness"u8, ref f, 1f, 16f, "%.1f px"u8))
            tuning.WallThickness = f;
        ImGui.SetItemTooltip("How thick walls show: the depth of their top face on screen (3.84 px is the art's), also the cut's cap"u8);

        ImGui.Spacing();
        b = tuning.LevelCut;
        if (ImGui.Checkbox("Hide levels above"u8, ref b))
            tuning.LevelCut = b;
        ImGui.SetItemTooltip("Hide storeys above the player where they would cover them"u8);
        ImGui.BeginDisabled(!tuning.LevelCut);
        f = tuning.LevelFadeSeconds;
        if (Slide("Stairs fade"u8, ref f, 0f, 1f, "%.2f s"u8))
            tuning.LevelFadeSeconds = f;
        ImGui.SetItemTooltip("Time a storey takes to fade in or out after going up or down stairs"u8);
        f = tuning.CollapseHoldSeconds;
        if (Slide("Collapse hold"u8, ref f, 0f, 1f, "%.2f s"u8))
            tuning.CollapseHoldSeconds = f;
        ImGui.SetItemTooltip("Time a building stays collapsed after it stops covering the player"u8);
        ImGui.EndDisabled();
        ImGui.PopID();
    }

    private void DrawCamera()
    {
        if (!ImGui.CollapsingHeader("Camera"u8, ImGuiTreeNodeFlags.None))
            return;
        ImGui.PushID("camera"u8);
        var b = tuning.CameraLocked;
        if (ImGui.Checkbox("Locked on player"u8, ref b))
            tuning.CameraLocked = b;
        ImGui.SetItemTooltip("Player always in the centre; off for the spring follow"u8);
        ImGui.SameLine();
        if (ImGui.SmallButton("Reset"u8))
            tuning.ResetCamera();

        ImGui.BeginDisabled(tuning.CameraLocked);
        var f = tuning.CameraFrequency;
        if (Slide("Spring"u8, ref f, 2f, 40f, "%.1f /s"u8))
            tuning.CameraFrequency = f;
        ImGui.SetItemTooltip("How fast the follow camera catches up"u8);
        f = tuning.LookAheadSeconds;
        if (Slide("Look-ahead"u8, ref f, 0f, 1f, "%.2f s"u8))
            tuning.LookAheadSeconds = f;
        ImGui.SetItemTooltip("Seconds of walking the camera leads by"u8);
        ImGui.EndDisabled();
        ImGui.PopID();
    }

    private static bool Slide(ReadOnlySpan<byte> label, ref float value, float min, float max, ReadOnlySpan<byte> format) =>
        ImGui.SliderFloat(label, ref value, min, max, format, ImGuiSliderFlags.None);

    private static void DrawRoom(IsoCamera camera, int2 framebuffer, float2 contentScale, StructureMap structure, int room, int level)
    {
        var list = ImGui.GetBackgroundDrawList(ImGui.GetMainViewport());
        var color = new ImColor8(80, 220, 255, 160);
        var (minX, minY, maxX, maxY) = structure.RoomBounds(room);
        for (var y = minY; y <= maxY; y++)
        {
            for (var x = minX; x <= maxX; x++)
            {
                if (structure.RoomAt(x, y) == room)
                    Diamond(list, camera, framebuffer, contentScale, x, y, level, color);
            }
        }
    }

    /// <summary>Outline of a cell's floor diamond, in ImGui (window point) coordinates.</summary>
    public static void Diamond(ImDrawListPtr list, IsoCamera camera, int2 framebuffer, float2 contentScale, int x, int y, int level, ImColor8 color)
    {
        var a = ToWindow(camera, framebuffer, contentScale, x, y, level);
        var b = ToWindow(camera, framebuffer, contentScale, x + 1, y, level);
        var c = ToWindow(camera, framebuffer, contentScale, x + 1, y + 1, level);
        var d = ToWindow(camera, framebuffer, contentScale, x, y + 1, level);
        list.AddQuad(a, b, c, d, color, 1f);
    }

    public static float2 ToWindow(IsoCamera camera, int2 framebuffer, float2 contentScale, float x, float y, float level)
    {
        var (sx, sy) = IsoProjection.ToScreen(x, y, level);
        var (ox, oy) = camera.SnappedOrigin(framebuffer.X, framebuffer.Y);
        return new float2((sx - ox) * camera.Zoom / contentScale.X, (sy - oy) * camera.Zoom / contentScale.Y);
    }
}
