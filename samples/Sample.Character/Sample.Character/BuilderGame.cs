using System.Globalization;
using Brutal.ImGuiApi;
using Isopixel.Core.Iso;
using Isopixel.Persistence;
using Isopixel.Render;
using Isopixel.Runtime;
using Isopixel.Runtime.Input;
using Isopixel.World;

namespace Sample.Character;

/// <summary>
/// The builder (<c>--builder</c>): god mode over flat grass, no player, no NPCs, no visibility. A free camera (WASD, drag, wheel), the
/// runtime's <see cref="WorldEditor"/> for placing tiles, walls, stairs and lamps on any level, and a map file
/// (<c>--map PATH</c>, default <see cref="MapFile.DEFAULT_PATH"/>): loaded at start, saved with <c>map.save</c> (F5), the Save button,
/// and on quit when there are unsaved edits. The character sample plays the same file with <c>--map PATH</c>.
/// P (or the Play button) drops a player into the map at the camera centre on the edited level and walks it (<see cref="BuilderPlay"/>):
/// WASD, Shift, Space, F, O as in the character sample; P again returns to the builder where the player stood.
/// V (or the Walls switch) toggles the wall view: whole walls, or every wall of the edited level cut down to its threshold, so the
/// floor plan shows.
/// </summary>
internal sealed class BuilderGame(SampleOptions options) : IGame
{
    private const int SPRITE_CAPACITY = 262144;
    private const int START_TILE = 16;

    private readonly string _path = options.Map ?? MapFile.DEFAULT_PATH;
    private GameContext _host = null!;
    private TileRegistry _tiles = null!;
    private WorldMap _world = null!;
    private SavedChunks _saved = null!;
    private ChunkMeshCache _meshes = null!;
    private WorldStats _stats = null!;
    private CameraController _controller = null!;
    private WorldEditor _editor = null!;
    private TileIcons? _icons;
    private InputButton _save = null!;
    private InputButton _playKey = null!;
    private InputButton _wallsKey = null!;
    private bool _wallsDown;
    private BuilderPlay _play = null!;
    private long _savedEdits;
    private string _status = "";

    public HostSetup Configure(HostOptions host) => new(SPRITE_CAPACITY);

    public void Load(GameContext context)
    {
        _host = context;
        // The builder's own bindings: left mouse places, right or middle drags, F5 saves.
        ContentLoader.LoadInput(context, "builder-input.json");
        var sprites = ContentLoader.LoadSprites(context);
        _tiles = TileSprites.Load();
        _saved = MapFile.Load(_path, _tiles, mustExist: false);
        _status = _saved.Count == 0 ? $"new map {_path}" : $"loaded {_path} ({_saved.Count} chunks)";
        _world = new WorldMap(new SavedTerrain(new FlatGround(_tiles), _saved));
        _meshes = TileSprites.Meshes(context.Atlas, _tiles);
        _stats = context.WorldStats;
        context.UseWorld(_world, _meshes, evict: true);
        _world.Reserve(24);
        _meshes.Reserve(24, 2048);

        var camera = context.Camera;
        var (centerX, centerY) = IsoProjection.ToScreen(START_TILE + 0.5f, START_TILE + 0.5f, 0);
        camera.CenterX = centerX;
        camera.CenterY = centerY;
        camera.SetZoom(options.Zoom > 0 ? options.Zoom : CharacterGame.DefaultZoom(context.ContentScale.X));
        _controller = new CameraController(context) { KeyPan = true, ZoomAtCentre = false };
        var palette = TilePalette.Parse(File.ReadAllText(GameContext.ContentPath(Path.Combine("defs", "palette.json"))), "defs/palette.json", _tiles);
        _editor = new WorldEditor(context, _world, _tiles, _stats) { Selected = _tiles.IdOf("wall_brick"), Palette = palette };
        _icons = TileIcons.Load(context, sprites, _tiles);
        _editor.Icons = _icons;
        _save = context.Input.Button("map.save");
        _playKey = context.Input.Button("builder.play");
        _wallsKey = context.Input.Button("builder.walls");
        _play = new BuilderPlay(context, _world, _tiles, _meshes, sprites);

        var probe = context.Probe;
        probe.UseTiles(_tiles);
        probe.Expose("game", this);
        probe.Expose("editor", _editor);
        probe.Expose("saved", _saved);
        probe.Command("map.info", "The builder's map file: path, saved chunks, unsaved edits, the last status line.", "", _ => MapInfo());
        probe.Command("map.save", "Saves the map file now (as F5 does).", "", _ =>
        {
            Save();
            return MapInfo();
        });
        probe.Command("builder.play", "Drops a player at the camera centre on the edited level (as P does), or with stop: true returns to the builder.", "stop?: true leaves play", a =>
        {
            if (a.GetBool("stop", false))
                StopPlay();
            else if (!_play.Active)
                StartPlay();
            return new { playing = _play.Active, player = _play.State(), status = _status };
        });
        probe.Command("builder.walls", "The wall view: whole walls, or the edited level's walls cut to their thresholds (as V does).", "down?: true cuts, false restores; none toggles", a =>
        {
            _wallsDown = a.Has("down") ? a.GetBool("down", false) : !_wallsDown;
            return new { wallsDown = _wallsDown, level = _editor.Level };
        });
        probe.Command("map.clear", "Clears the whole map to flat ground (as the Clear map button does); not saved until map.save.", "", _ =>
        {
            Clear();
            return MapInfo();
        });
    }

    private object MapInfo() => new { wallsDown = _wallsDown, path = Path.GetFullPath(_path), savedChunks = _saved.Count, edits = _stats.Edits, unsaved = _stats.Edits - _savedEdits, status = _status, level = _editor.Level, selected = _tiles.IsDefined(_editor.Selected) ? _tiles[_editor.Selected].Name : "-" };

    public void Update(in GameFrame frame)
    {
        if (_playKey.Pressed)
        {
            if (_play.Active)
                StopPlay();
            else
                StartPlay();
        }

        if (_save.Pressed)
            Save();
        if (_wallsKey.Pressed && !_play.Active)
            _wallsDown = !_wallsDown;
        var camera = _host.Camera;
        if (_play.Active)
        {
            _play.Update(frame, _controller);
            return;
        }

        _controller.Update(camera, frame.DeltaSeconds);
        _editor.Update(camera);
    }

    /// <summary>Drops the player at the camera centre on the edited level (the nearest free cell within 8).</summary>
    private void StartPlay()
    {
        var level = _editor.Level;
        var camera = _host.Camera;
        var (x, y) = IsoProjection.ToWorld(camera.CenterX, camera.CenterY, level);
        if (_play.Enter(x, y, level))
            _status = "playing: P returns to the builder";
        else
            _status = $"no free floor near the camera centre on level {level}";
    }

    private void StopPlay()
    {
        if (!_play.Active)
            return;
        var level = _play.Level;
        _play.Exit();
        _controller.KeyPan = true;
        _controller.ZoomAtCentre = false;
        _editor.Level = level;
        _status = "back in the builder";
    }

    public void BuildScene(in GameFrame frame, ref SceneOutput output)
    {
        if (_play.Active)
        {
            _play.BuildScene(frame, ref output);
            if (frame.AuditFrame)
                output.AuditLine = string.Create(CultureInfo.InvariantCulture, $"audit builder play chunks={_world.ChunkCount}");
            UpdateStats();
            return;
        }

        var camera = _host.Camera;
        var framebuffer = frame.Framebuffer;
        var (originX, originY) = camera.SnappedOrigin(framebuffer.X, framebuffer.Y);
        var visibleWidth = framebuffer.X / (float)camera.Zoom;
        var visibleHeight = framebuffer.Y / (float)camera.Zoom;
        var maxLevel = _editor.ShowAbove ? Chunk.LEVELS - 1 : _editor.Level;
        _meshes.ResetFrameStats();
        var written = _wallsDown
            ? _meshes.Collect(_world, output.Sprites, originX, originY, visibleWidth, visibleHeight, maxLevel, new Thresholds(_editor.Level), out var total)
            : _meshes.Collect(_world, output.Sprites, originX, originY, visibleWidth, visibleHeight, maxLevel, out total);
        var (centerWorldX, centerWorldY) = IsoProjection.ToWorld(camera.CenterX, camera.CenterY, 0);
        output.SetSpriteCount(written, total);
        // --capture writes the frame only when the game gives an audit line.
        if (frame.AuditFrame)
            output.AuditLine = string.Create(CultureInfo.InvariantCulture, $"audit builder sprites={written} chunks={_world.ChunkCount} saved={_saved.Count}");
        output.View = new SceneView(originX, originY, camera.Zoom, IsoProjection.DepthBiasAround(centerWorldX, centerWorldY), SceneLight.AtHour(12f), DimBelow: _editor.Level);
        UpdateStats();
    }

    private void UpdateStats()
    {
        _stats.LoadedChunks = _world.ChunkCount;
        _stats.MeshCount = _meshes.MeshCount;
        _stats.RebuildsThisFrame = _meshes.Rebuilds;
        _stats.TotalRebuilds = _meshes.TotalRebuilds;
    }

    public void DrawTools(in GameFrame frame)
    {
        if (_play.Active)
        {
            DrawPlaying();
            return;
        }

        _editor.DrawHover(_host.Camera);
        _editor.DrawPalette();
        // Same window name: ImGui appends to the builder window.
        if (ImGui.Begin("Builder"u8))
        {
            ImGui.Separator();
            ImGui.Text("Walls (V):"u8);
            ImGui.SameLine();
            if (ImGui.RadioButton("whole"u8, !_wallsDown))
                _wallsDown = false;
            ImGui.SameLine();
            if (ImGui.RadioButton("thresholds"u8, _wallsDown))
                _wallsDown = true;
            if (ImGui.Button("Play here (P)"u8))
                StartPlay();
            ImGui.SameLine();
            ImGui.TextDisabled("spawns at the screen centre"u8);
            if (ImGui.Button("Save (F5)"u8))
                Save();
            ImGui.SameLine();
            var unsaved = _stats.Edits - _savedEdits;
            if (unsaved > 0)
                ImGui.Text($"{unsaved} unsaved edits");
            else
                ImGui.Text("saved"u8);
            ImGui.Text($"{_status}");
            if (ImGui.Button("Clear map..."u8))
                ImGui.OpenPopup("Clear map?"u8);
            if (ImGui.BeginPopupModal("Clear map?"u8, ImGuiWindowFlags.AlwaysAutoResize))
            {
                ImGui.Text("Remove everything built on this map?"u8);
                ImGui.TextDisabled("Undo history is lost. The file changes on save (F5 or quit)."u8);
                if (ImGui.Button("Clear"u8))
                {
                    Clear();
                    ImGui.CloseCurrentPopup();
                }

                ImGui.SameLine();
                if (ImGui.Button("Cancel"u8))
                    ImGui.CloseCurrentPopup();
                ImGui.EndPopup();
            }
        }

        ImGui.End();
    }

    /// <summary>The small window shown while playing: how to get back, and the save state.</summary>
    private void DrawPlaying()
    {
        ImGui.SetNextWindowPos(new Brutal.Numerics.float2(12f, 12f), ImGuiCond.FirstUseEver);
        if (ImGui.Begin("Play test"u8, ImGuiWindowFlags.AlwaysAutoResize))
        {
            ImGui.Text("WASD walk, Shift run, Space aim, F free camera, O see-through"u8);
            if (ImGui.Button("Back to builder (P)"u8))
                StopPlay();
            var unsaved = _stats.Edits - _savedEdits;
            if (unsaved > 0)
            {
                ImGui.SameLine();
                ImGui.TextDisabled($"{unsaved} unsaved edits");
            }
        }

        ImGui.End();
    }

    /// <summary>Every wall of one level cut down to the cutaway's threshold height, across the whole screen (the builder's plan view).</summary>
    private readonly struct Thresholds(int level) : IWallCut
    {
        private static readonly WallCutState _cut = new(Isopixel.Modules.BuildingInteriors.Cutaway.STUB, -1e9f, 1e9f);

        public bool Active => true;

        public int Level => level;

        public float CornerRadius => 0f;

        public bool Touches(int x0, int y0, int size) => true;

        public WallCutState CutAt(WallSlot slot, int x, int y) => slot == WallSlot.None ? WallCutState.Uncut : _cut;
    }

    public void WriteReport(TextWriter output) =>
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"builder: map {_path}, {_saved.Count} saved chunks, {_stats.Edits} edits"));

    /// <summary>Saves unsaved edits on quit, so Escape does not lose work.</summary>
    public void Dispose()
    {
        if (_world is not null && _stats.Edits != _savedEdits)
            Save();
        _icons?.Dispose();
        _icons = null;
        _play?.Dispose();
    }

    /// <summary>Wipes the map back to flat ground: saved chunks, loaded chunks and the undo history. Counts as an unsaved edit.</summary>
    private void Clear()
    {
        _saved.Clear();
        _world.Regenerate();
        _editor.ClearHistory();
        _stats.Edits++;
        _status = $"map cleared (save to write {_path})";
    }

    private void Save()
    {
        try
        {
            var chunks = _saved.StoreModified(_world);
            WorldSave.WriteFile(_path, _saved, _tiles);
            _savedEdits = _stats.Edits;
            _status = $"saved {_path}: {_saved.Count} chunks ({chunks} changed)";
        }
        catch (IOException e)
        {
            _status = $"save failed: {e.Message}";
        }
        catch (UnauthorizedAccessException e)
        {
            _status = $"save failed: {e.Message}";
        }

        Console.WriteLine(_status);
    }
}
