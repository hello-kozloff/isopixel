using Isopixel.Core.Content;
using Isopixel.Runtime.Input;

namespace Isopixel.Tests.Input;

/// <summary>Input actions with bindings from content (E1 phase 6, ADR 0011), driven by a fake key source: no window.</summary>
public sealed class InputMapTests
{
    private const string BINDINGS = """
        { "schema": 1, "actions": {
          "move": { "axis": { "up": ["W", "Up"], "down": ["S", "Down"], "left": ["A", "Left"], "right": ["D", "Right"] } },
          "follow": ["F"],
          "fire": ["MouseLeft", "Space"],
          "slot": { "axis1": { "prev": ["Comma"], "next": ["Period"] } }
        } }
        """;

    private sealed class FakeKeys : IKeySource
    {
        public readonly HashSet<int> Held = [];

        public bool KeyboardCaptured { get; set; }

        public bool MouseCaptured { get; set; }

        public bool IsDown(int code) => Held.Contains(code);

        public void Hold(string name, bool down = true)
        {
            var code = InputBindings.CodeOf(name);
            Assert.True(code >= 0, name);
            if (down)
                Held.Add(code);
            else
                Held.Remove(code);
        }
    }

    private static (InputMap Map, FakeKeys Keys) Map(bool automation = false)
    {
        var keys = new FakeKeys();
        var map = new InputMap(keys, automation);
        map.Use(InputBindings.Parse(BINDINGS, "input.json"));
        return (map, keys);
    }

    [Fact]
    public void ParsesButtonsAndAxesAndRejectsUnknownInputs()
    {
        var bindings = InputBindings.Parse(BINDINGS, "input.json");
        Assert.True(bindings.TryGet("move", out var move));
        Assert.Equal(InputActionKind.Axis2, move.Kind);
        Assert.Equal(4, move.Codes.Length);
        Assert.True(bindings.TryGet("slot", out var slot));
        Assert.Equal(InputActionKind.Axis1, slot.Kind);
        var e = Assert.Throws<ContentException>(() => InputBindings.Parse("""{ "schema": 1, "actions": { "jump": ["Spacebar"] } }""", "input.json"));
        Assert.StartsWith("input.json: actions 'jump': unknown input 'Spacebar'", e.Message, StringComparison.Ordinal);
        Assert.Throws<ContentException>(() => InputBindings.Parse("""{ "schema": 1, "actions": { "jump": ["space"] } }""", "input.json")); // case sensitive
        Assert.Throws<ContentException>(() => InputBindings.Parse("""{ "schema": 1, "actions": { "jump": ["32"] } }""", "input.json")); // names, not numbers
        e = Assert.Throws<ContentException>(() => InputBindings.Parse("""{ "schema": 1, "actions": { "jump": [] } }""", "input.json"));
        Assert.Contains("has no binding", e.Message);
        Assert.Throws<ContentException>(() => InputBindings.Parse("""{ "schema": 1, "actions": { "move": { "axis": { "up": ["W"] } } } }""", "input.json"));
        Assert.Throws<ContentException>(() => InputBindings.Parse("""{ "schema": 1, "actions": { "move": { "stick": 0 } } }""", "input.json"));
        Assert.Throws<ContentException>(() => InputBindings.Parse("""{ "actions": {} }""", "input.json"));
    }

    [Fact]
    public void ShippedBindingsParseAndCoverTheSamplesActions()
    {
        var bindings = InputBindings.Parse(File.ReadAllText(Path.Combine(RepoRoot.SampleAssets, "input.json")), "input.json");
        foreach (var action in new[] { "move", "run", "aim", "follow", "occlusion", "time", "grab", "drop", "slot" })
            Assert.True(bindings.TryGet(action, out _), action);
    }

    [Fact]
    public void ReadingAnUnboundActionOrTheWrongKindIsAnError()
    {
        var (map, _) = Map();
        var e = Assert.Throws<ContentException>(() => map.Button("jump"));
        Assert.Equal("input.json: actions 'jump': has no binding (the game reads this action)", e.Message);
        Assert.Throws<ContentException>(() => map.Button("move"));
        Assert.Same(map.Button("follow"), map.Button("follow"));
        Assert.NotNull(map.Axis("tools.pan")); // a runtime default the game did not bind
        map.Update();
        Assert.Throws<InvalidOperationException>(() => map.Button("fire")); // registered after the first frame
    }

    [Fact]
    public void PressedFiresOnTheFirstFrameDownAndNotWhileHeld()
    {
        var (map, keys) = Map();
        var follow = map.Button("follow");
        map.Update();
        Assert.False(follow.Down || follow.Pressed);
        keys.Hold("F");
        map.Update();
        Assert.True(follow.Down && follow.Pressed);
        map.Update();
        Assert.True(follow.Down);
        Assert.False(follow.Pressed);
        keys.Hold("F", false);
        map.Update();
        Assert.False(follow.Down || follow.Pressed);
    }

    [Fact]
    public void CapturedKeysReadNeutralButStillCountAsHeldForTheEdge()
    {
        // As the hand-written checks: "down now, not down last frame, ImGui not capturing", the last frame's state taken even while capturing.
        var (map, keys) = Map();
        var follow = map.Button("follow");
        keys.KeyboardCaptured = true;
        keys.Hold("F");
        map.Update();
        Assert.False(follow.Down || follow.Pressed);
        keys.KeyboardCaptured = false;
        map.Update();
        Assert.True(follow.Down);
        Assert.False(follow.Pressed); // F was already held last frame
    }

    [Fact]
    public void MouseBindingsFollowTheMouseCaptureAndKeysTheKeyboardCapture()
    {
        var (map, keys) = Map();
        var fire = map.Button("fire");
        keys.Hold("MouseLeft");
        keys.MouseCaptured = true;
        map.Update();
        Assert.False(fire.Down);
        keys.Hold("Space");
        map.Update();
        Assert.True(fire.Down); // the key is not captured
    }

    [Fact]
    public void AxesCombineDirectionsAndStepOnlyWhenLeavingZero()
    {
        var (map, keys) = Map();
        var move = map.Axis("move");
        var slot = map.Axis1("slot");
        keys.Hold("D");
        keys.Hold("Up");
        keys.Hold("Period");
        map.Update();
        Assert.Equal((1f, -1f), (move.X, move.Y));
        Assert.Equal(1, slot.Value);
        Assert.Equal(1, slot.Step);
        map.Update();
        Assert.Equal(0, slot.Step);
        keys.Hold("A");
        keys.Hold("Comma");
        map.Update();
        Assert.Equal(0f, move.X); // left and right cancel
        Assert.Equal(0, slot.Value);
        keys.Hold("Period", false);
        map.Update();
        Assert.Equal(-1, slot.Value);
        Assert.Equal(-1, slot.Step);
    }

    [Fact]
    public void AutomationRunsReadEveryActionNeutral()
    {
        var (map, keys) = Map(automation: true);
        var follow = map.Button("follow");
        var move = map.Axis("move");
        var slot = map.Axis1("slot");
        keys.Hold("F");
        keys.Hold("W");
        keys.Hold("Comma");
        map.AddScroll(2f);
        map.Update();
        Assert.False(follow.Down || follow.Pressed);
        Assert.Equal((0f, 0f), (move.X, move.Y));
        Assert.Equal(0, slot.Step);
        Assert.Equal(0f, map.Scroll);
    }

    [Fact]
    public void ScrollIsTheSumSinceTheLastFrame()
    {
        var (map, _) = Map();
        map.AddScroll(1f);
        map.AddScroll(0.5f);
        map.Update();
        Assert.Equal(1.5f, map.Scroll);
        map.Update();
        Assert.Equal(0f, map.Scroll);
    }

    [Fact]
    public void QuitIsBoundToEscapeByDefaultAndGameBindingsWin()
    {
        var (map, _) = Map();
        Assert.True(map.IsBound(InputMap.QUIT, InputBindings.CodeOf("Escape")));
        var keys = new FakeKeys();
        var custom = new InputMap(keys, false);
        custom.Use(InputBindings.Parse("""{ "schema": 1, "actions": { "host.quit": ["Q"] } }""", "input.json"));
        Assert.False(custom.IsBound(InputMap.QUIT, InputBindings.CodeOf("Escape")));
        Assert.True(custom.IsBound(InputMap.QUIT, InputBindings.CodeOf("Q")));
    }

    [Fact]
    public void ReopenedRegistrationLetsAGameLoadAfterTheLoopStarted()
    {
        var (map, keys) = Map();
        map.Update();
        Assert.Throws<InvalidOperationException>(() => map.Button("follow"));
        map.ReopenRegistration();
        var follow = map.Button("follow");
        map.Update();
        Assert.False(follow.Down);
        Assert.Throws<InvalidOperationException>(() => map.Button("fire"));
    }

    [Fact]
    public void AFrameDoesNotAllocate()
    {
        var (map, keys) = Map();
        map.Button("follow");
        map.Button("fire");
        map.Axis("move");
        map.Axis1("slot");
        keys.Hold("W");
        Assert.Equal(0, Allocations.Fewest(() =>
        {
            for (var i = 0; i < 100; i++)
                map.Update();
        }));
    }
}
