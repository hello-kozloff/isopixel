using Brutal.ImGuiApi;
using Brutal.Numerics;
using Isopixel.Core.Iso;
using Isopixel.Runtime.Input;
using Isopixel.World;

namespace Isopixel.Runtime;

/// <summary>
/// Debug editing through the runtime's tool actions: <c>tools.paint</c> (right mouse by default; the builder binds the left one) places the
/// brush under the cursor, with <c>tools.erase</c> (Shift) held it clears it. <c>tools.brush1..9</c> (keys 1..9) pick a tile,
/// <c>tools.cycle</c> (Q and E) steps through all tiles, <c>tools.bracket</c> ([ and ]) changes the edit level (0..7). A wall brush goes on
/// the cell edge nearest the cursor (north or west); any other brush fills the cell. <c>tools.lamp</c> (L) toggles a warm lamp on the cell
/// under the cursor. Ignores the mouse while ImGui wants it. Every stroke (paint held down) and lamp toggle goes to an undo history:
/// <c>tools.undo</c> (Z) with <c>tools.command</c> (Cmd or Ctrl) undoes, with Shift as well redoes.
/// <see cref="DrawPalette"/> draws the builder's window and <see cref="DrawHover"/> outlines the cell or edge under the cursor.
/// </summary>
public sealed class WorldEditor
{
    private const int HISTORY = 256;

    private enum ChangeKind : byte
    {
        Tile,
        Wall,
        Lamp,
    }

    /// <summary>One edit: the value before and after (lamps toggle, so they ignore both).</summary>
    private readonly record struct Change(ChangeKind Kind, int X, int Y, int Level, WallEdge Edge, ushort Before, ushort After);

    private readonly GameContext _context;
    private readonly WorldMap world;
    private readonly TileRegistry tiles;
    private readonly WorldStats stats;
    private readonly InputButton[] _brushes = new InputButton[9];
    private readonly InputAxis1 _cycle;
    private readonly InputAxis1 _bracket;
    private readonly InputButton _paint;
    private readonly InputButton _erase;
    private readonly InputButton _lamp;
    private readonly InputButton _undo;
    private readonly InputButton _command;
    private readonly List<Change> _stroke = [];
    private readonly List<Change[]> _undoStack = [];
    private readonly List<Change[]> _redoStack = [];
    private ushort _selected = 1;
    private int _level;
    private WallEdge _edge;
    private int _hoverX;
    private int _hoverY;
    private TilePalette? _palette;

    /// <summary>Registers the tool actions: create it at load.</summary>
    public WorldEditor(GameContext context, WorldMap world, TileRegistry tiles, WorldStats stats)
    {
        _context = context;
        this.world = world;
        this.tiles = tiles;
        this.stats = stats;
        var input = context.Input;
        for (var i = 0; i < _brushes.Length; i++)
            _brushes[i] = input.Button($"tools.brush{i + 1}");
        _cycle = input.Axis1("tools.cycle");
        _bracket = input.Axis1("tools.bracket");
        _paint = input.Button("tools.paint");
        _erase = input.Button("tools.erase");
        _lamp = input.Button("tools.lamp");
        _undo = input.Button("tools.undo");
        _command = input.Button("tools.command");
    }

    /// <summary>The brush: a tile id of the registry.</summary>
    public ushort Selected
    {
        get => _selected;
        set => _selected = tiles.IsDefined(value) ? value : throw new ArgumentOutOfRangeException(nameof(value), value, "No such tile id");
    }

    /// <summary>The level edits go to (0..7).</summary>
    public int Level
    {
        get => _level;
        set => _level = Math.Clamp(value, 0, Chunk.LEVELS - 1);
    }

    /// <summary>Whether levels above <see cref="Level"/> are drawn (the builder hides them when off); a view setting the game reads.</summary>
    public bool ShowAbove { get; set; } = true;

    /// <summary>Groups of the palette window; by shape (floors, walls, stairs) until set.</summary>
    public TilePalette Palette
    {
        get => _palette ??= TilePalette.ByShape(tiles);
        set => _palette = value;
    }

    /// <summary>Pictures shown next to the tile names in the palette window; names only when null.</summary>
    public TileIcons? Icons { get; set; }

    public int UndoCount => _undoStack.Count;

    /// <summary>Forgets undo and redo (after the world was replaced under the editor, e.g. a cleared map).</summary>
    public void ClearHistory()
    {
        _stroke.Clear();
        _undoStack.Clear();
        _redoStack.Clear();
    }

    public int RedoCount => _redoStack.Count;

    public void Update(IsoCamera camera)
    {
        var window = _context.Window;
        var framebuffer = window.FramebufferSize;
        var scale = framebuffer.X / (float)Math.Max(1, window.Size.X);
        var (sx, sy) = camera.DeviceToWorld((float)window.CursorX * scale, (float)window.CursorY * scale, framebuffer.X, framebuffer.Y);
        var (wx, wy) = IsoProjection.ToWorld(sx, sy, _level);
        var tileX = (int)MathF.Floor(wx);
        var tileY = (int)MathF.Floor(wy);
        // Inside the cell: the edge toward -y (north) when the cursor is nearer to it than to the -x edge.
        var edge = wy - tileY < wx - tileX ? WallEdge.North : WallEdge.West;
        _edge = edge;
        _hoverX = tileX;
        _hoverY = tileY;

        for (var i = 0; i < Math.Min(_brushes.Length, tiles.Count); i++)
        {
            if (_brushes[i].Down)
                _selected = (ushort)(i + 1);
        }

        var cycle = _cycle.Step;
        if (cycle != 0)
        {
            do
            {
                _selected = (ushort)((_selected - 1 + cycle + tiles.Count) % tiles.Count + 1);
            }
            while (!tiles.IsDefined(_selected));
        }

        if (_bracket.Step != 0)
            _level = Math.Clamp(_level + _bracket.Step, 0, Chunk.LEVELS - 1);

        if (_paint.Down)
        {
            var value = _erase.Down ? TileRegistry.EMPTY : _selected;
            if (tiles[_selected].Shape == TileShape.Wall)
            {
                var before = world.GetWall(tileX, tileY, _level, edge);
                if (world.SetWall(tileX, tileY, _level, edge, value))
                    Record(new Change(ChangeKind.Wall, tileX, tileY, _level, edge, before, value));
            }
            else
            {
                var before = world.GetTile(tileX, tileY, _level);
                if (world.SetTile(tileX, tileY, _level, value))
                    Record(new Change(ChangeKind.Tile, tileX, tileY, _level, default, before, value));
            }
        }
        else
        {
            EndStroke();
        }

        if (_lamp.Pressed)
        {
            world.ToggleLight(tileX, tileY, _level, 255, 190, 110, 8);
            EndStroke();
            Record(new Change(ChangeKind.Lamp, tileX, tileY, _level, default, 0, 0));
            EndStroke();
        }

        if (_undo.Pressed && _command.Down)
        {
            if (_erase.Down)
                Redo();
            else
                Undo();
        }

        stats.SelectedTile = tiles[_selected].Name;
        stats.EditLevel = _level;
        stats.HoverX = tileX;
        stats.HoverY = tileY;
    }

    /// <summary>Reverts the last stroke or lamp toggle; false when there is none.</summary>
    public bool Undo()
    {
        EndStroke();
        if (_undoStack.Count == 0)
            return false;
        var changes = _undoStack[^1];
        _undoStack.RemoveAt(_undoStack.Count - 1);
        for (var i = changes.Length - 1; i >= 0; i--)
            Apply(changes[i], changes[i].Before);
        _redoStack.Add(changes);
        return true;
    }

    /// <summary>Applies the last undone stroke again; false when there is none.</summary>
    public bool Redo()
    {
        EndStroke();
        if (_redoStack.Count == 0)
            return false;
        var changes = _redoStack[^1];
        _redoStack.RemoveAt(_redoStack.Count - 1);
        foreach (var change in changes)
            Apply(change, change.After);
        _undoStack.Add(changes);
        return true;
    }

    private void Record(in Change change)
    {
        _stroke.Add(change);
        stats.Edits++;
    }

    private void EndStroke()
    {
        if (_stroke.Count == 0)
            return;
        _undoStack.Add([.. _stroke]);
        _stroke.Clear();
        _redoStack.Clear();
        if (_undoStack.Count > HISTORY)
            _undoStack.RemoveAt(0);
    }

    private void Apply(in Change change, ushort value)
    {
        switch (change.Kind)
        {
            case ChangeKind.Tile:
                world.SetTile(change.X, change.Y, change.Level, value);
                break;
            case ChangeKind.Wall:
                world.SetWall(change.X, change.Y, change.Level, change.Edge, value);
                break;
            case ChangeKind.Lamp:
                world.ToggleLight(change.X, change.Y, change.Level, 255, 190, 110, 8);
                break;
        }

        stats.Edits++;
    }

    /// <summary>
    /// Outlines what the brush would change, in the background draw list (over the scene, under the windows): the cell's floor diamond, and
    /// for a wall brush the wall's plane on the nearest edge. Red while erasing. Nothing while the cursor is over a window.
    /// </summary>
    public void DrawHover(IsoCamera camera)
    {
        if (ImGui.GetIO().WantCaptureMouse)
            return;
        var list = ImGui.GetBackgroundDrawList(ImGui.GetMainViewport());
        var framebuffer = _context.FramebufferSize;
        var contentScale = _context.ContentScale;
        var erase = _erase.Down;
        var (r, g, b0) = erase ? ((byte)255, (byte)80, (byte)70) : ((byte)255, (byte)255, (byte)255);
        var strong = new ImColor8(r, g, b0, 255);
        var faint = new ImColor8(r, g, b0, 110);
        var fill = new ImColor8(r, g, b0, 45);
        var x = _hoverX;
        var y = _hoverY;
        var level = _level;
        var a = ToWindow(camera, framebuffer, contentScale, x, y, level);
        var b = ToWindow(camera, framebuffer, contentScale, x + 1, y, level);
        var c = ToWindow(camera, framebuffer, contentScale, x + 1, y + 1, level);
        var d = ToWindow(camera, framebuffer, contentScale, x, y + 1, level);
        if (tiles[_selected].Shape != TileShape.Wall)
        {
            list.AddQuadFilled(a, b, c, d, fill);
            list.AddQuad(a, b, c, d, strong, 2f);
            return;
        }

        list.AddQuad(a, b, c, d, faint, 1f);
        var (ex, ey) = _edge == WallEdge.North ? (x + 1, y) : (x, y + 1);
        var top0 = ToWindow(camera, framebuffer, contentScale, x, y, level + 1);
        var top1 = ToWindow(camera, framebuffer, contentScale, ex, ey, level + 1);
        var end = _edge == WallEdge.North ? b : d;
        list.AddQuadFilled(a, end, top1, top0, fill);
        list.AddQuad(a, end, top1, top0, strong, 2f);
    }

    private static float2 ToWindow(IsoCamera camera, int2 framebuffer, float2 contentScale, float x, float y, float level)
    {
        var (sx, sy) = IsoProjection.ToScreen(x, y, level);
        var (ox, oy) = camera.SnappedOrigin(framebuffer.X, framebuffer.Y);
        return new float2((sx - ox) * camera.Zoom / contentScale.X, (sy - oy) * camera.Zoom / contentScale.Y);
    }

    /// <summary>The builder window, top right: brush, level, undo, levels above, and the palette groups.</summary>
    public void DrawPalette()
    {
        var viewport = ImGui.GetMainViewport();
        float2? pivot = new float2(1f, 0f);
        ImGui.SetNextWindowPos(new float2(viewport.WorkPos.X + viewport.WorkSize.X - 12f, viewport.WorkPos.Y + 12f), ImGuiCond.FirstUseEver, pivot);
        ImGui.SetNextWindowSize(new float2(360f, 700f), ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowBgAlpha(0.9f);
        if (ImGui.Begin("Builder"u8))
        {
            var brush = tiles[_selected];
            ImGui.Text($"Brush: {brush.Name}");
            if (brush.Shape == TileShape.Wall)
                ImGui.Text($"Cell {_hoverX}, {_hoverY}, level {_level}, {(_edge == WallEdge.North ? "north" : "west")} edge");
            else
                ImGui.Text($"Cell {_hoverX}, {_hoverY}, level {_level}");
            var level = _level;
            if (ImGui.SliderInt("Level"u8, ref level, 0, Chunk.LEVELS - 1))
                Level = level;
            var above = ShowAbove;
            if (ImGui.Checkbox("Show levels above"u8, ref above))
                ShowAbove = above;

            ImGui.BeginDisabled(_undoStack.Count == 0 && _stroke.Count == 0);
            if (ImGui.Button("Undo"u8))
                Undo();
            ImGui.EndDisabled();
            ImGui.SameLine();
            ImGui.BeginDisabled(_redoStack.Count == 0);
            if (ImGui.Button("Redo"u8))
                Redo();
            ImGui.EndDisabled();
            ImGui.SameLine();
            ImGui.TextDisabled($"{_undoStack.Count} steps");

            ImGui.TextDisabled("LMB place, Shift+LMB erase, Cmd/Ctrl+Z undo"u8);
            ImGui.TextDisabled("Cmd/Ctrl+Shift+Z redo, [ ] level, L lamp"u8);
            ImGui.TextDisabled("WASD or right/middle drag pan, wheel zoom"u8);
            ImGui.Separator();

            var palette = Palette;
            for (var g = 0; g < palette.Count; g++)
            {
                var group = palette[g];
                var holdsBrush = Array.IndexOf(group.Tiles, _selected) >= 0;
                if (holdsBrush)
                    ImGui.SetNextItemOpen(true, ImGuiCond.Once);
                if (!ImGui.CollapsingHeader(group.Label, ImGuiTreeNodeFlags.None))
                    continue;
                ImGui.Indent();
                var icons = Icons;
                if (icons is null)
                {
                    foreach (var id in group.Tiles)
                    {
                        if (ImGui.Selectable(palette.Label(id), id == _selected))
                            _selected = id;
                    }
                }
                else
                {
                    var row = MathF.Round(ImGui.GetTextLineHeight() * 2f);
                    var drawList = ImGui.GetWindowDrawList();
                    foreach (var id in group.Tiles)
                    {
                        ImGui.PushID(id);
                        var min = ImGui.GetCursorScreenPos();
                        var x = ImGui.GetCursorPosX();
                        var y = ImGui.GetCursorPosY();
                        if (ImGui.Selectable("##tile"u8, id == _selected, ImGuiSelectableFlags.None, new float2(0f, row)))
                            _selected = id;
                        icons.Draw(drawList, id, min, row);
                        ImGui.SameLine(x + row + ImGui.GetStyle().ItemSpacing.X);
                        ImGui.SetCursorPosY(y + (row - ImGui.GetTextLineHeight()) * 0.5f);
                        ImGui.Text(palette.Label(id));
                        ImGui.PopID();
                    }
                }

                ImGui.Unindent();
            }
        }

        ImGui.End();
    }
}
