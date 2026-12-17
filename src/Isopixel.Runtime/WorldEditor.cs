using Brutal.ImGuiApi;
using Brutal.Numerics;
using Isopixel.Core.Iso;
using Isopixel.Runtime.Input;
using Isopixel.World;

namespace Isopixel.Runtime;

/// <summary>
/// Debug editing through the runtime's tool actions: <c>tools.paint</c> (right mouse) places the brush under the cursor, with
/// <c>tools.erase</c> (Shift) held it clears it. <c>tools.brush1..9</c> (keys 1..9) pick a tile, <c>tools.cycle</c> (Q and E) steps through all
/// tiles, <c>tools.bracket</c> ([ and ]) changes the edit level (0..7). A wall brush goes on the cell edge nearest the cursor (north or
/// west); any other brush fills the cell. <c>tools.lamp</c> (L) toggles a warm lamp on the cell under the cursor. Ignores the mouse while ImGui wants it.
/// <see cref="DrawPalette"/> draws the builder's window: the brush by name, the edit level and whether levels above it are drawn.
/// </summary>
public sealed class WorldEditor
{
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
    private ushort _selected = 1;
    private int _level;
    private WallEdge _edge;
    private byte[][]? _labels;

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
    }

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
            var erase = _erase.Down;
            var changed = tiles[_selected].Shape == TileShape.Wall
                ? world.SetWall(tileX, tileY, _level, edge, erase ? TileRegistry.EMPTY : _selected)
                : world.SetTile(tileX, tileY, _level, erase ? TileRegistry.EMPTY : _selected);
            if (changed)
                stats.Edits++;
        }

        if (_lamp.Pressed && world.ToggleLight(tileX, tileY, _level, 255, 190, 110, 8))
            stats.Edits++;

        stats.SelectedTile = tiles[_selected].Name;
        stats.EditLevel = _level;
        stats.HoverX = tileX;
        stats.HoverY = tileY;
    }

    /// <summary>The builder window, top right: brush, level, levels above, and every tile by shape. Allocates (tile labels): tools only.</summary>
    public void DrawPalette()
    {
        var viewport = ImGui.GetMainViewport();
        float2? pivot = new float2(1f, 0f);
        ImGui.SetNextWindowPos(new float2(viewport.WorkPos.X + viewport.WorkSize.X - 12f, viewport.WorkPos.Y + 12f), ImGuiCond.FirstUseEver, pivot);
        ImGui.SetNextWindowSize(new float2(340f, 620f), ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowBgAlpha(0.9f);
        if (ImGui.Begin("Builder"u8))
        {
            var brush = tiles[_selected];
            ImGui.Text($"Brush: {brush.Name} ({ShapeName(brush.Shape)})");
            ImGui.Text($"Cell {stats.HoverX}, {stats.HoverY}, level {_level}{(brush.Shape == TileShape.Wall ? (_edge == WallEdge.North ? ", north edge" : ", west edge") : "")}");
            var level = _level;
            if (ImGui.SliderInt("Level"u8, ref level, 0, Chunk.LEVELS - 1))
                Level = level;
            var above = ShowAbove;
            if (ImGui.Checkbox("Show levels above"u8, ref above))
                ShowAbove = above;
            ImGui.TextDisabled("RMB place, Shift+RMB erase, [ ] level"u8);
            ImGui.TextDisabled("Q/E or 1-9 brush, L lamp, WASD/drag pan, wheel zoom"u8);
            Group("Floors"u8, TileShape.Floor);
            Group("Walls"u8, TileShape.Wall);
            Group("Stairs"u8, TileShape.Stairs);
        }

        ImGui.End();
    }

    private static string ShapeName(TileShape shape) => shape switch
    {
        TileShape.Wall => "wall",
        TileShape.Stairs => "stairs",
        _ => "floor",
    };

    /// <summary>The tile's name as a null-terminated UTF-8 label, made once.</summary>
    private ReadOnlySpan<byte> Label(ushort id)
    {
        _labels ??= new byte[tiles.Count + 1][];
        return _labels[id] ??= System.Text.Encoding.UTF8.GetBytes(tiles[id].Name + "\0");
    }

    private void Group(ReadOnlySpan<byte> title, TileShape shape)
    {
        if (!ImGui.CollapsingHeader(title, ImGuiTreeNodeFlags.DefaultOpen))
            return;
        for (ushort id = 1; id <= tiles.Count; id++)
        {
            if (!tiles.IsDefined(id) || tiles[id].Shape != shape)
                continue;
            if (ImGui.Selectable(Label(id), id == _selected))
                _selected = id;
        }
    }
}
