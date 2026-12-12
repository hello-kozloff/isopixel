using Brutal.GlfwApi;
using Brutal.ImGuiApi;
using Isopixel.Core.Iso;
using Isopixel.World;

namespace Sample.Character;

/// <summary>
/// Debug editing: right mouse places the brush under the cursor, Shift + right mouse clears it. Keys 1..9 pick a tile,
/// Q and E step through all tiles, [ and ] change the edit level (0..7). A wall brush goes on the cell edge nearest the
/// cursor (north or west); any other brush fills the cell. L toggles a warm lamp on the cell under the cursor. Ignores the mouse while ImGui wants it.
/// </summary>
internal sealed class WorldEditor(GlfwWindow window, WorldMap world, TileRegistry tiles, WorldStats stats)
{
    private ushort _selected = 1;
    private int _level;
    private bool _bracketsDown;
    private bool _cycleDown;
    private bool _lampDown;

    public void Update(IsoCamera camera)
    {
        var framebuffer = window.FramebufferSize;
        var scale = framebuffer.X / (float)Math.Max(1, window.Size.X);
        var (sx, sy) = camera.DeviceToWorld((float)window.CursorX * scale, (float)window.CursorY * scale, framebuffer.X, framebuffer.Y);
        var (wx, wy) = IsoProjection.ToWorld(sx, sy, _level);
        var tileX = (int)MathF.Floor(wx);
        var tileY = (int)MathF.Floor(wy);
        // Inside the cell: the edge toward -y (north) when the cursor is nearer to it than to the -x edge.
        var edge = wy - tileY < wx - tileX ? WallEdge.North : WallEdge.West;

        for (var i = 0; i < Math.Min(9, tiles.Count); i++)
        {
            if (IsDown((GlfwKey)((int)GlfwKey.Number1 + i)))
                _selected = (ushort)(i + 1);
        }

        var cycle = (IsDown(GlfwKey.E) ? 1 : 0) - (IsDown(GlfwKey.Q) ? 1 : 0);
        if (cycle != 0 && !_cycleDown && !ImGui.GetIO().WantCaptureKeyboard)
        {
            do
            {
                _selected = (ushort)((_selected - 1 + cycle + tiles.Count) % tiles.Count + 1);
            }
            while (!tiles.IsDefined(_selected));
        }
        _cycleDown = cycle != 0;

        var left = IsDown(GlfwKey.LeftBracket);
        var right = IsDown(GlfwKey.RightBracket);
        if ((left || right) && !_bracketsDown)
            _level = Math.Clamp(_level + (right ? 1 : -1), 0, Chunk.LEVELS - 1);
        _bracketsDown = left || right;

        if (!ImGui.GetIO().WantCaptureMouse && (int)window.GetMouseButton(GlfwMouseButton.Right) == Glfw.Constants.GLFW_PRESS)
        {
            var erase = IsDown(GlfwKey.LeftShift) || IsDown(GlfwKey.RightShift);
            var changed = tiles[_selected].Kind == TileKind.Wall
                ? world.SetWall(tileX, tileY, _level, edge, erase ? TileRegistry.EMPTY : _selected)
                : world.SetTile(tileX, tileY, _level, erase ? TileRegistry.EMPTY : _selected);
            if (changed)
                stats.Edits++;
        }

        var lamp = IsDown(GlfwKey.L) && !ImGui.GetIO().WantCaptureKeyboard;
        if (lamp && !_lampDown && world.ToggleLight(tileX, tileY, _level, 255, 190, 110, 8))
            stats.Edits++;
        _lampDown = lamp;

        stats.SelectedTile = tiles[_selected].Name;
        stats.EditLevel = _level;
        stats.HoverX = tileX;
        stats.HoverY = tileY;
    }

    private bool IsDown(GlfwKey key) => (int)window.GetKey(key) == Glfw.Constants.GLFW_PRESS;
}
