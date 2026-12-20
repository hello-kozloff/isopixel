using Brutal.ImGuiApi;
using Brutal.Numerics;
using Isopixel.Render;
using Isopixel.Runtime;
using Isopixel.Runtime.Probe;

namespace Sample.Character;

/// <summary>
/// The start menu (<c>--menu</c>, what the desktop shortcut runs): Player (demo town or the builder's map) or Builder. It stands in
/// for the game until one is chosen, then loads it and hands every call over, so splash, window and GPU are set up once. A choice
/// made in <see cref="DrawTools"/> (inside the ImGui frame) is loaded at the start of the next <see cref="Update"/>.
/// </summary>
internal sealed class MenuGame(SampleOptions options) : IGame
{
    private enum Choice
    {
        None,
        Town,
        Map,
        Builder,
    }

    private const float BUTTON_WIDTH = 260f;
    private const float BUTTON_HEIGHT = 44f;

    private readonly Dictionary<Choice, (IGame Game, HostSetup Setup)> _games = [];
    private GameContext _context = null!;
    private IGame? _game;
    private Choice _choice;
    private bool _player;
    private bool _hasMap;

    public bool ShowOverlay => _game?.ShowOverlay ?? false;

    public HostSetup Configure(HostOptions host)
    {
        // The GPU is sized before the choice, so take the largest of what the games ask for.
        Add(Choice.Town, new CharacterGame(options with { Town = true }), host);
        Add(Choice.Map, new CharacterGame(options with { Map = MapFile.DEFAULT_PATH }), host);
        Add(Choice.Builder, new BuilderGame(options with { Builder = true }), host);
        var setup = _games[Choice.Town].Setup;
        foreach (var (_, other) in _games.Values)
        {
            if (other.SpriteCapacity > setup.SpriteCapacity)
                setup = other;
        }

        return setup;
    }

    private void Add(Choice choice, IGame game, HostOptions host) => _games.Add(choice, (game, game.Configure(host)));

    public void Load(GameContext context)
    {
        _context = context;
        context.Focus();
        _hasMap = File.Exists(MapFile.DEFAULT_PATH);
        context.Probe.Command("menu.choose", "Picks a start menu entry, as its button does.", "mode: town|map|builder", a =>
        {
            var mode = a.GetString("mode");
            _choice = mode switch
            {
                "town" => Choice.Town,
                "map" when _hasMap => Choice.Map,
                "map" => throw new ProbeException($"there is no {MapFile.DEFAULT_PATH}"),
                "builder" => Choice.Builder,
                _ => throw new ProbeException($"unknown mode '{mode}'"),
            };
            return new { mode };
        });
    }

    public void Update(in GameFrame frame)
    {
        if (_game is null && _choice != Choice.None)
        {
            var game = _games[_choice].Game;
            // The menu has been running, so the input map is closed for registration: open it for this load.
            _context.Input.ReopenRegistration();
            game.Load(_context);
            _game = game;
        }

        _game?.Update(frame);
    }

    public void BuildScene(in GameFrame frame, ref SceneOutput output)
    {
        if (_game is null)
            output.View = new SceneView(0f, 0f, 1);
        else
            _game.BuildScene(frame, ref output);
    }

    public void DrawTools(in GameFrame frame)
    {
        if (_game is not null)
        {
            _game.DrawTools(frame);
            return;
        }

        var scale = _context.ContentScale;
        var center = new float2(frame.Framebuffer.X / scale.X * 0.5f, frame.Framebuffer.Y / scale.Y * 0.5f);
        ImGui.SetNextWindowPos(center, ImGuiCond.Always, new float2(0.5f, 0.5f));
        if (ImGui.Begin("Isopixel"u8, ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoMove))
        {
            var button = new float2(BUTTON_WIDTH, BUTTON_HEIGHT);
            if (_player)
            {
                if (ImGui.Button("Demo town"u8, button))
                    _choice = Choice.Town;
                ImGui.BeginDisabled(!_hasMap);
                if (ImGui.Button("My map"u8, button))
                    _choice = Choice.Map;
                ImGui.EndDisabled();
                if (!_hasMap)
                    ImGui.TextDisabled("Build and save a map first"u8);
                if (ImGui.Button("Back"u8, button))
                    _player = false;
            }
            else
            {
                if (ImGui.Button("Player"u8, button))
                    _player = true;
                if (ImGui.Button("Builder"u8, button))
                    _choice = Choice.Builder;
                if (ImGui.Button("Quit"u8, button))
                    _context.Close();
            }
        }

        ImGui.End();
    }

    public void WriteReport(TextWriter output) => _game?.WriteReport(output);

    /// <summary>Only the loaded game holds anything: the others never saw the context.</summary>
    public void Dispose() => _game?.Dispose();
}
