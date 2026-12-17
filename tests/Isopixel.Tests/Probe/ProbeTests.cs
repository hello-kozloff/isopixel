using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Isopixel.Runtime.Input;
using Isopixel.Runtime.Probe;

namespace Isopixel.Tests.Probe;

/// <summary>The debug probe without a window (ADR 0012): arguments, reflection, the socket and dispatcher, injected input, the clock, the log.</summary>
public sealed class ProbeTests
{
    private sealed class Target
    {
        public float Speed { get; set; } = 1.5f;

        public int[] Values = [1, 2, 3];

        public Inner Nested = new();

        public (int A, float B) Pair = (4, 5f);

        public Dictionary<string, int> Map { get; } = new() { ["one"] = 1 };

        public List<string> Names { get; } = ["a", "b"];

        public DayOfWeek Day { get; set; } = DayOfWeek.Monday;

        public Point Spot = new() { X = 0, Y = 0 };

        private int _secret = 7;

        public static int Add(int a, int b) => a + b;

        public static string Greet(string name, string suffix = "!") => $"hi {name}{suffix}";

        public int Secret => _secret;
    }

    private struct Point
    {
        public int X;
        public int Y;
    }

    private sealed class Inner
    {
        public Point[] Points { get; } = [new Point { X = 1, Y = 2 }];

        public string? Label { get; set; } = "inner";
    }

    private sealed class FakeKeys : IKeySource
    {
        public bool KeyboardCaptured { get; set; }

        public bool MouseCaptured { get; set; }

        public bool IsDown(int code) => false;
    }

    private static JsonElement Json(string text) => JsonDocument.Parse(text).RootElement.Clone();

    private static ProbeInspector Inspector(out Target target)
    {
        var registry = new ProbeRegistry();
        target = new Target();
        registry.Expose("t", target);
        return new ProbeInspector(registry);
    }

    [Fact]
    public void ArgumentsReadTypedValuesWithFallbacksAndAcceptNumbersAsText()
    {
        var args = ProbeArgs.Parse("""{ "x": 3, "f": 2.5, "s": "w", "b": true, "n": "12", "r": "1.5", "nil": null, "tile": "grass_a", "id": 7 }""");
        Assert.Equal(3, args.GetInt("x"));
        Assert.Equal(12, args.GetInt("n"));
        Assert.Equal(1.5f, args.GetFloat("r"));
        Assert.Equal(2.5f, args.GetFloat("f"));
        Assert.Equal("w", args.GetString("s"));
        Assert.True(args.GetBool("b", false));
        Assert.Equal(9, args.GetInt("nil", 9)); // null counts as missing
        Assert.Equal(5, args.GetInt("missing", 5));
        Assert.Equal((-1, "grass_a"), args.IdOrName("tile"));
        Assert.Equal((7, null), args.IdOrName("id"));
        Assert.Equal("missing argument 'y' (an integer)", Assert.Throws<ProbeException>(() => args.GetInt("y")).Message);
        Assert.Contains("must be an integer", Assert.Throws<ProbeException>(() => args.GetInt("s")).Message);
        Assert.Equal(0, ProbeArgs.Empty.GetInt("x", 0));
    }

    [Fact]
    public void InspectorReadsMembersIndexesAndCollections()
    {
        var inspector = Inspector(out _);
        Assert.Equal(1.5f, inspector.Get("t.Speed", 1, false, 0, 32)!.GetValue<float>());
        Assert.Equal(2, (int)inspector.Get("t.Values[1]", 1, false, 0, 32)!.GetValue<decimal>());
        Assert.Equal(3, (int)inspector.Get("t.Values[-1]", 1, false, 0, 32)!.GetValue<decimal>());
        Assert.Equal("[1,2,3]", inspector.Get("t.Values", 1, false, 0, 32)!.ToJsonString());
        Assert.Equal("{\"$count\":3,\"$offset\":1,\"items\":[2]}", inspector.Get("t.Values", 1, false, 1, 1)!.ToJsonString());
        Assert.Equal("inner", inspector.Get("t.Nested.Label", 1, false, 0, 32)!.GetValue<string>());
        Assert.Equal(2, (int)inspector.Get("t.Nested.Points[0].Y", 1, false, 0, 32)!.GetValue<decimal>());
        Assert.Equal(1, (int)inspector.Get("t.Map[one]", 1, false, 0, 32)!.GetValue<decimal>());
        Assert.Equal("b", inspector.Get("t.Names[1]", 1, false, 0, 32)!.GetValue<string>());
        Assert.Equal("Monday", inspector.Get("t.Day", 1, false, 0, 32)!.GetValue<string>());
        Assert.Equal(5f, inspector.Get("t.Pair.Item2", 1, false, 0, 32)!.GetValue<float>());
        var root = inspector.Get("t", 1, false, 0, 32)!.AsObject();
        Assert.Equal("Target", root["$type"]!.GetValue<string>());
        Assert.False(root.ContainsKey("_secret"));
        Assert.Contains("is private", Assert.Throws<ProbeException>(() => inspector.Get("t._secret", 1, false, 0, 32)).Message);
        Assert.Equal(7, (int)inspector.Get("t._secret", 1, true, 0, 32)!.GetValue<decimal>());
        Assert.Contains("unknown root 'x'", Assert.Throws<ProbeException>(() => inspector.Get("x.Y", 1, false, 0, 32)).Message);
        Assert.Contains("outside 0..2", Assert.Throws<ProbeException>(() => inspector.Get("t.Values[3]", 1, false, 0, 32)).Message);
        Assert.Equal("Target", inspector.Get("", 1, false, 0, 32)!["t"]!.GetValue<string>());
    }

    [Fact]
    public void InspectorSetsThroughStructsAndConvertsJson()
    {
        var inspector = Inspector(out var target);
        inspector.Set("t.Speed", Json("4.25"), false);
        Assert.Equal(4.25f, target.Speed);
        inspector.Set("t.Values[0]", Json("9"), false);
        Assert.Equal(9, target.Values[0]);
        inspector.Set("t.Day", Json("\"Friday\""), false);
        Assert.Equal(DayOfWeek.Friday, target.Day);
        // A field of a struct inside an array, and a field of a struct field: written back into the parent.
        inspector.Set("t.Nested.Points[0].X", Json("11"), false);
        Assert.Equal(11, target.Nested.Points[0].X);
        inspector.Set("t.Spot.Y", Json("6"), false);
        Assert.Equal(6, target.Spot.Y);
        inspector.Set("t.Pair.Item1", Json("8"), false);
        Assert.Equal(8, target.Pair.A);
        inspector.Set("t.Map[two]", Json("2"), false);
        Assert.Equal(2, target.Map["two"]);
        inspector.Set("t.Nested.Label", Json("null"), false);
        Assert.Null(target.Nested.Label);
        Assert.Contains("cannot convert", Assert.Throws<ProbeException>(() => inspector.Set("t.Speed", Json("\"fast\""), false)).Message);
        Assert.Contains("has no public setter", Assert.Throws<ProbeException>(() => inspector.Set("t.Secret", Json("1"), false)).Message);
    }

    [Fact]
    public void InspectorInvokesMethodsWithConvertedAndOptionalArguments()
    {
        var inspector = Inspector(out _);
        Assert.Equal(5, (int)inspector.Call("t.Add", Json("[2, 3]"), false)!.GetValue<decimal>());
        Assert.Equal("hi bob!", inspector.Call("t.Greet", Json("[\"bob\"]"), false)!.GetValue<string>());
        Assert.Equal("hi bob?", inspector.Call("t.Greet", Json("[\"bob\", \"?\"]"), false)!.GetValue<string>());
        Assert.Contains("no overload of Add", Assert.Throws<ProbeException>(() => inspector.Call("t.Add", Json("[1]"), false)).Message);
        Assert.Contains("has no method", Assert.Throws<ProbeException>(() => inspector.Call("t.Nope", Json("[]"), false)).Message);
    }

    [Fact]
    public async Task ServerRunsCallsOnThePumpingThreadAndRepliesLater()
    {
        var registry = new ProbeRegistry();
        var pumpThread = -1;
        var frames = 0;
        registry.Command("echo", "", "", a =>
        {
            pumpThread = Environment.CurrentManagedThreadId;
            return new { text = a.GetString("text") };
        });
        registry.Command("later", "", "", a =>
        {
            var target = frames + a.GetInt("frames");
            return ProbePending.When(() => frames >= target, () => new { frame = frames });
        });
        registry.Command("boom", "", "", _ => throw new ProbeException("nope"));
        using var server = new ProbeServer(0);
        var dispatcher = new ProbeDispatcher(registry, server);
        Assert.Equal(IPAddress.Loopback, ((IPEndPoint)GetListener(server).LocalEndpoint).Address);

        using var stop = new CancellationTokenSource();
        var mainThread = 0;
        var pump = Task.Factory.StartNew(() =>
        {
            mainThread = Environment.CurrentManagedThreadId;
            while (!stop.IsCancellationRequested)
            {
                dispatcher.Frame = frames;
                dispatcher.Pump();
                frames++;
                Thread.Sleep(1);
            }
        }, TaskCreationOptions.LongRunning);

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, server.Port, TestContext.Current.CancellationToken);
        var stream = client.GetStream();
        using var reader = new StreamReader(stream, Encoding.UTF8);
        using var writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };

        async Task<JsonObject> Send(string line)
        {
            await writer.WriteLineAsync(line);
            return JsonNode.Parse((await reader.ReadLineAsync())!)!.AsObject();
        }

        var echo = await Send("""{"id": 1, "cmd": "echo", "args": {"text": "hi"}}""");
        Assert.True(echo["ok"]!.GetValue<bool>());
        Assert.Equal(1, echo["id"]!.GetValue<int>());
        Assert.Equal("hi", echo["result"]!["text"]!.GetValue<string>());
        Assert.Equal(mainThread, pumpThread);

        var later = await Send("""{"id": "a", "cmd": "later", "args": {"frames": 5}}""");
        Assert.True(later["result"]!["frame"]!.GetValue<int>() >= 5);

        var boom = await Send("""{"cmd": "boom"}""");
        Assert.False(boom["ok"]!.GetValue<bool>());
        Assert.Equal("nope", boom["error"]!.GetValue<string>());
        Assert.StartsWith("unknown command 'ech'", (await Send("""{"cmd": "ech"}"""))["error"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.StartsWith("bad JSON", (await Send("{nope"))["error"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.StartsWith("missing 'cmd'", (await Send("{}"))["error"]!.GetValue<string>(), StringComparison.Ordinal);

        // A reply that never comes times out, and the dispatcher drops the abandoned wait.
        var never = await Send("""{"cmd": "later", "args": {"frames": 100000000}, "timeoutMs": 50}""");
        Assert.StartsWith("timed out", never["error"]!.GetValue<string>(), StringComparison.Ordinal);
        for (var i = 0; i < 200 && dispatcher.PendingCount > 0; i++)
            await Task.Delay(5, TestContext.Current.CancellationToken);
        Assert.Equal(0, dispatcher.PendingCount);

        await stop.CancelAsync();
        await pump;
    }

    [Fact]
    public void InjectedKeysPressActionsForTheirFramesAndPassImGuiCapture()
    {
        var keys = new ProbeKeySource(new FakeKeys { KeyboardCaptured = true });
        var map = new InputMap(keys, automation: false);
        map.Use(InputBindings.Parse("""{ "schema": 1, "actions": { "follow": ["F"], "move": { "axis": { "up": ["W"], "down": ["S"], "left": ["A"], "right": ["D"] } } } }""", "input.json"));
        var follow = map.Button("follow");
        var move = map.Axis("move");

        keys.Hold(map.CodeFor("follow", null)!.Value, 1);
        map.Update();
        keys.AfterRead();
        Assert.True(follow.Pressed);
        map.Update();
        keys.AfterRead();
        Assert.False(follow.Down);

        keys.Hold(map.CodeFor("move", "right")!.Value, 3);
        var seen = 0;
        for (var i = 0; i < 5; i++)
        {
            map.Update();
            keys.AfterRead();
            if (move.X > 0)
                seen++;
        }

        Assert.Equal(3, seen);
        keys.Hold(InputBindings.CodeOf("W"), -1);
        for (var i = 0; i < 4; i++)
        {
            map.Update();
            keys.AfterRead();
        }

        Assert.Equal(-1f, move.Y);
        keys.ReleaseAll();
        map.Update();
        Assert.Equal(0f, move.Y);

        Assert.Null(map.CodeFor("move", null)); // axes need a direction
        Assert.Null(map.CodeFor("jump", null));
        Assert.Contains(map.Bindings(), b => b.Binding.Name == "follow" && b.Registered);
        Assert.Contains(map.Bindings(), b => b.Binding.Name == InputMap.QUIT && !b.Registered);
        Assert.Equal("W", InputBindings.NameOf(InputBindings.CodeOf("W")));
        Assert.Equal("MouseLeft", InputBindings.NameOf(InputBindings.CodeOf("MouseLeft")));
    }

    [Fact]
    public void ClockPausesStepsAndScales()
    {
        var clock = new ProbeClock();
        Assert.Equal(0.01f, clock.Apply(0.01f));
        clock.TimeScale = 2f;
        Assert.Equal(0.02f, clock.Apply(0.01f));
        clock.Paused = true;
        Assert.Equal(0f, clock.Apply(0.01f));
        clock.Step(2, 0.5f);
        Assert.Equal(0.5f, clock.Apply(0.01f));
        Assert.Equal(0.5f, clock.Apply(0.01f));
        Assert.Equal(0f, clock.Apply(0.01f));
        Assert.True(clock.Paused);
    }

    [Fact]
    public void LogKeepsNumberedLinesAndFilters()
    {
        var log = new ProbeLog(capacity: 3);
        using var sink = new StringWriter();
        using var tee = new ProbeLog.Tee(sink, log, "out");
        tee.WriteLine("alpha");
        tee.Write("be");
        tee.Write("ta\ngam");
        tee.WriteLine("ma");
        tee.WriteLine("delta");
        Assert.Equal("alpha\nbeta\ngamma\ndelta\n", sink.ToString().Replace("\r", "", StringComparison.Ordinal));
        Assert.Equal(4, log.Next);
        var lines = log.Read(0, 10, null);
        Assert.Equal(["beta", "gamma", "delta"], lines.Select(l => l.Text)); // capacity 3: alpha fell out
        Assert.Equal([3L], log.Read(3, 10, null).Select(l => l.Seq));
        Assert.Equal(["gamma"], log.Read(0, 10, "MM").Select(l => l.Text));
        Assert.Equal(["delta"], log.Read(0, 1, null).Select(l => l.Text));
    }

    [Fact]
    public void RegistryRejectsDuplicatesAndBadRoots()
    {
        var registry = new ProbeRegistry();
        registry.Command("a", "", "", _ => null);
        Assert.Throws<InvalidOperationException>(() => registry.Command("a", "", "", _ => null));
        Assert.Throws<ArgumentException>(() => registry.Expose("a.b", new object()));
        Assert.Equal("host", registry.Commands.Single().Owner);
        registry.BeginGame();
        registry.Command("b", "", "", _ => null);
        Assert.Equal("game", registry.Commands.Single(c => c.Name == "b").Owner);
    }

    private static TcpListener GetListener(ProbeServer server) =>
        (TcpListener)typeof(ProbeServer).GetField("_listener", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(server)!;
}
