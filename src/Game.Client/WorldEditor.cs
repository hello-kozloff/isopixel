using Brutal.GlfwApi;
using Brutal.ImGuiApi;
using Game.Core.Iso;
using Game.World;

namespace Game.Client;

/// <summary>
/// Debug editing: right mouse places the selected tile under the cursor, Shift + right mouse clears it. Keys 1..9 pick
/// a tile, [ and ] change the edit level (0..7). Ignores the mouse while ImGui wants it.
/// </summary>
internal sealed class WorldEditor(GlfwWindow window, WorldMap world, TileRegistry tiles, WorldStats stats)
{
    private ushort _selected = 1;
    private int _level;
    private bool _bracketsDown;

    public void Update(IsoCamera camera)
    {
        var framebuffer = window.FramebufferSize;
        var scale = framebuffer.X / (float)Math.Max(1, window.Size.X);
        var (sx, sy) = camera.DeviceToWorld((float)window.CursorX * scale, (float)window.CursorY * scale, framebuffer.X, framebuffer.Y);
        var (wx, wy) = IsoProjection.ToWorld(sx, sy, _level);
        var tileX = (int)MathF.Floor(wx);
        var tileY = (int)MathF.Floor(wy);

        for (var i = 0; i < Math.Min(9, tiles.Count); i++)
        {
            if (IsDown((GlfwKey)((int)GlfwKey.Number1 + i)))
                _selected = (ushort)(i + 1);
        }

        var left = IsDown(GlfwKey.LeftBracket);
        var right = IsDown(GlfwKey.RightBracket);
        if ((left || right) && !_bracketsDown)
            _level = Math.Clamp(_level + (right ? 1 : -1), 0, Chunk.LEVELS - 1);
        _bracketsDown = left || right;

        if (!ImGui.GetIO().WantCaptureMouse && (int)window.GetMouseButton(GlfwMouseButton.Right) == Glfw.Constants.GLFW_PRESS)
        {
            var erase = IsDown(GlfwKey.LeftShift) || IsDown(GlfwKey.RightShift);
            if (world.SetTile(tileX, tileY, _level, erase ? TileRegistry.EMPTY : _selected))
                stats.Edits++;
        }

        stats.SelectedTile = tiles[_selected].Name;
        stats.EditLevel = _level;
        stats.HoverX = tileX;
        stats.HoverY = tileY;
    }

    private bool IsDown(GlfwKey key) => (int)window.GetKey(key) == Glfw.Constants.GLFW_PRESS;
}
