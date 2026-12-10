using Brutal.ImGuiApi;
using Brutal.Numerics;
using Game.Core.Iso;
using Game.World;

namespace Game.Client;

/// <summary>
/// ImGui panel for the visibility features (M7.5): switches, live sliders bound to <see cref="VisibilityTuning"/>, and debug overlays
/// drawn into the background draw list over the scene. Draws without allocating.
/// </summary>
internal sealed class VisibilityPanel(VisibilityTuning tuning)
{
    public void Draw(IsoCamera camera, int2 framebuffer, float2 contentScale, Visibility room)
    {
        ImGui.SetNextWindowPos(new float2(12, 520), ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowBgAlpha(0.85f);
        if (ImGui.Begin("Visibility"u8, ImGuiWindowFlags.AlwaysAutoResize))
        {
            ImGui.SeparatorText("Features"u8);
            Check("Hole around the player (O)"u8, tuning.Hole, v => tuning.Hole = v);
            Check("Wall cutaway"u8, tuning.Cutaway, v => tuning.Cutaway = v);
            Check("Hide levels above"u8, tuning.LevelCut, v => tuning.LevelCut = v);
            Check("Line of sight"u8, tuning.LineOfSight, v => tuning.LineOfSight = v);

            ImGui.SeparatorText("Tuning"u8);
            Slide("Hole radius px"u8, tuning.HoleRadius, 32f, 320f, "%.0f"u8, v => tuning.HoleRadius = v);
            Slide("Hole core alpha"u8, tuning.HoleMinAlpha, 0f, 1f, "%.2f"u8, v => tuning.HoleMinAlpha = v);
            Slide("Stub px"u8, tuning.CutawayStub, 0f, 48f, "%.0f"u8, v => tuning.CutawayStub = v);
            Check("Camera locked on player"u8, tuning.CameraLocked, v => tuning.CameraLocked = v);
            Check("Cursor see-through (aim)"u8, tuning.CursorHole, v => tuning.CursorHole = v);
            Slide("Camera spring 1/s"u8, tuning.CameraFrequency, 2f, 40f, "%.1f"u8, v => tuning.CameraFrequency = v);
            Slide("Look-ahead s"u8, tuning.LookAheadSeconds, 0f, 1f, "%.2f"u8, v => tuning.LookAheadSeconds = v);
            Slide("Cutaway seconds"u8, tuning.CutawaySeconds, 0f, 1f, "%.2f"u8, v => tuning.CutawaySeconds = v);
            Slide("Level fade s"u8, tuning.LevelFadeSeconds, 0f, 1f, "%.2f"u8, v => tuning.LevelFadeSeconds = v);

            ImGui.SeparatorText("Overlays"u8);
            Check("Room cells"u8, tuning.ShowRoom, v => tuning.ShowRoom = v);
        }

        ImGui.End();

        if (tuning.ShowRoom && room.HasRoom)
            DrawRoom(camera, framebuffer, contentScale, room);
    }

    private static void Check(ReadOnlySpan<byte> label, bool value, Action<bool> set)
    {
        if (ImGui.Checkbox(label, ref value))
            set(value);
    }

    private static void Slide(ReadOnlySpan<byte> label, float value, float min, float max, ReadOnlySpan<byte> format, Action<float> set)
    {
        if (ImGui.SliderFloat(label, ref value, min, max, format, ImGuiSliderFlags.None))
            set(value);
    }

    private static void DrawRoom(IsoCamera camera, int2 framebuffer, float2 contentScale, Visibility room)
    {
        var list = ImGui.GetBackgroundDrawList(ImGui.GetMainViewport());
        var color = new ImColor8(80, 220, 255, 160);
        for (var y = room.MinY; y <= room.MaxY; y++)
        {
            for (var x = room.MinX; x <= room.MaxX; x++)
            {
                if (room.Contains(x, y))
                    Diamond(list, camera, framebuffer, contentScale, x, y, room.Level, color);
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
