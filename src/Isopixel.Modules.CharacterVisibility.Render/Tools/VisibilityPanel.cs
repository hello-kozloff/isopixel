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
    public void Draw(IsoCamera camera, int2 framebuffer, float2 contentScale, VisibilitySystem visibility)
    {
        ImGui.SetNextWindowPos(new float2(12, 520), ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowBgAlpha(0.85f);
        if (ImGui.Begin("Visibility"u8, ImGuiWindowFlags.AlwaysAutoResize))
        {
            ImGui.SeparatorText("Features"u8);
            // Copy, edit, assign back: properties cannot be passed by ref, and a setter lambda would allocate a closure per call.
            var b = tuning.Hole;
            if (ImGui.Checkbox("Hole around the player (O)"u8, ref b))
                tuning.Hole = b;
            b = tuning.Cutaway;
            if (ImGui.Checkbox("Wall cutaway"u8, ref b))
                tuning.Cutaway = b;
            b = tuning.LevelCut;
            if (ImGui.Checkbox("Hide levels above"u8, ref b))
                tuning.LevelCut = b;
            b = tuning.LineOfSight;
            if (ImGui.Checkbox("Line of sight"u8, ref b))
                tuning.LineOfSight = b;

            ImGui.SeparatorText("Tuning"u8);
            var f = tuning.HoleRadius;
            if (Slide("Hole radius px"u8, ref f, 32f, 320f, "%.0f"u8))
                tuning.HoleRadius = f;
            f = tuning.HoleMinAlpha;
            if (Slide("Hole core alpha"u8, ref f, 0f, 1f, "%.2f"u8))
                tuning.HoleMinAlpha = f;
            f = tuning.CutawayStub;
            if (Slide("Stub px"u8, ref f, 0f, 48f, "%.0f"u8))
                tuning.CutawayStub = f;
            b = tuning.CameraLocked;
            if (ImGui.Checkbox("Camera locked on player"u8, ref b))
                tuning.CameraLocked = b;
            b = tuning.CursorHole;
            if (ImGui.Checkbox("Cursor see-through (aim)"u8, ref b))
                tuning.CursorHole = b;
            f = tuning.CameraFrequency;
            if (Slide("Camera spring 1/s"u8, ref f, 2f, 40f, "%.1f"u8))
                tuning.CameraFrequency = f;
            f = tuning.LookAheadSeconds;
            if (Slide("Look-ahead s"u8, ref f, 0f, 1f, "%.2f"u8))
                tuning.LookAheadSeconds = f;
            f = tuning.CutawaySeconds;
            if (Slide("Cutaway seconds"u8, ref f, 0f, 1f, "%.2f"u8))
                tuning.CutawaySeconds = f;
            f = tuning.LevelFadeSeconds;
            if (Slide("Level fade s"u8, ref f, 0f, 1f, "%.2f"u8))
                tuning.LevelFadeSeconds = f;
            f = tuning.CutawayHoldSeconds;
            if (Slide("Cutaway hold s"u8, ref f, 0f, 1f, "%.2f"u8))
                tuning.CutawayHoldSeconds = f;
            f = tuning.CollapseHoldSeconds;
            if (Slide("Collapse hold s"u8, ref f, 0f, 1f, "%.2f"u8))
                tuning.CollapseHoldSeconds = f;
            f = tuning.EntityFadeSeconds;
            if (Slide("Entity fade s"u8, ref f, 0f, 1f, "%.2f"u8))
                tuning.EntityFadeSeconds = f;
            f = tuning.SightFadeSeconds;
            if (Slide("Sight fade s"u8, ref f, 0f, 1f, "%.2f"u8))
                tuning.SightFadeSeconds = f;

            ImGui.SeparatorText("Overlays"u8);
            b = tuning.ShowRoom;
            if (ImGui.Checkbox("Room cells"u8, ref b))
                tuning.ShowRoom = b;
        }

        ImGui.End();

        if (tuning.ShowRoom && visibility.Room != 0)
            DrawRoom(camera, framebuffer, contentScale, visibility.Structure, visibility.Room, visibility.Level);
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
