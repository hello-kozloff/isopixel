using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Isopixel.Probe;

/// <summary>
/// A Model Context Protocol server over stdio (newline-delimited JSON-RPC 2.0): <c>initialize</c>, <c>ping</c>, <c>tools/list</c>,
/// <c>tools/call</c>. The tools launch and stop the game and forward any probe command, so the tool list never goes stale when the
/// engine or a game adds commands: <c>isopixel_commands</c> lists what the running game offers. Only JSON-RPC goes to stdout; notes go to stderr.
/// </summary>
internal sealed class McpServer(int port)
{
    private static readonly string[] _protocols = ["2025-06-18", "2025-03-26", "2024-11-05"];

    private readonly GameLauncher _launcher = new();
    private readonly Lock _write = new();
    private readonly ProbeClient _client = new(port);

    private const string INSTRUCTIONS = """
        isopixel engine probe: read and drive a running isopixel game (an isometric engine on BRUTAL, Vulkan).
        Workflow: isopixel_launch (default args --town; builds first, so it can take a minute) -> isopixel_commands (the live command list)
        -> isopixel_call {cmd, args} for anything (stats, player, entities, world.tile, world.region, camera.set, press, step, inspect, set, invoke, log)
        -> isopixel_screenshot to see the frame. pause/step make time deterministic for checks; inspect/set/invoke reach any exposed object by path
        (inspect with no path lists the roots; all: true includes private members). After a crash, isopixel_status shows the exit code and log tail.
        """;

    public async Task<int> RunAsync()
    {
        using var stdin = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
        var stdout = Console.OpenStandardOutput();
        var running = new List<Task>();
        while (await stdin.ReadLineAsync().ConfigureAwait(false) is { } line)
        {
            if (line.Length == 0)
                continue;
            JsonNode? message;
            try
            {
                message = JsonNode.Parse(line);
            }
            catch (JsonException e)
            {
                Send(stdout, Error(null, -32700, $"parse error: {e.Message}"));
                continue;
            }

            if (message is JsonArray batch)
            {
                foreach (var item in batch)
                    running.Add(Dispatch(stdout, item as JsonObject));
            }
            else
            {
                running.Add(Dispatch(stdout, message as JsonObject));
            }

            running.RemoveAll(t => t.IsCompleted);
        }

        await Task.WhenAll(running).ConfigureAwait(false);
        // The session ended: a game this server launched goes with it.
        if (_launcher.Running)
        {
            try
            {
                await _client.CallAsync("quit", null, 2000).ConfigureAwait(false);
            }
            catch (ProbeUnavailableException)
            {
            }

            await _launcher.StopAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        }

        return 0;
    }

    private async Task Dispatch(Stream stdout, JsonObject? message)
    {
        if (message is null)
            return;
        var id = message["id"]?.DeepClone();
        var method = message["method"]?.GetValue<string>();
        if (method is null)
            return; // a response to a request we never send
        try
        {
            JsonNode? result = method switch
            {
                "initialize" => Initialize(message["params"] as JsonObject),
                "ping" => new JsonObject(),
                "tools/list" => new JsonObject { ["tools"] = Tools() },
                "tools/call" => await CallTool(message["params"] as JsonObject).ConfigureAwait(false),
                _ when method.StartsWith("notifications/", StringComparison.Ordinal) => null,
                _ => throw new MissingMethodException(method),
            };
            if (id is not null)
                Send(stdout, new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["result"] = result ?? new JsonObject() });
        }
        catch (MissingMethodException)
        {
            if (id is not null)
                Send(stdout, Error(id, -32601, $"method not found: {method}"));
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"isopixel-probe mcp: {method} failed: {e}");
            if (id is not null)
                Send(stdout, Error(id, -32603, e.Message));
        }
    }

    private static JsonObject Initialize(JsonObject? parameters)
    {
        var requested = parameters?["protocolVersion"]?.GetValue<string>();
        return new JsonObject
        {
            ["protocolVersion"] = requested is not null && _protocols.Contains(requested) ? requested : _protocols[0],
            ["capabilities"] = new JsonObject { ["tools"] = new JsonObject { ["listChanged"] = false } },
            ["serverInfo"] = new JsonObject { ["name"] = "isopixel-probe", ["version"] = "1.0.0" },
            ["instructions"] = INSTRUCTIONS,
        };
    }

    private static JsonArray Tools() =>
    [
        Tool("isopixel_launch", "Builds and starts the isopixel sample game with the probe, waits until it answers (can take a minute: it builds first). Fails with the log tail if the game exits.",
            new JsonObject
            {
                ["args"] = new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "string" }, ["description"] = "Game arguments, default [\"--town\"]. Examples: [\"--builder\"], [\"--town\", \"--entities\", \"200\"], [\"--map\", \"maps/builder.ipxmap\"], [\"--no-splash\", \"--town\"]." },
                ["config"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("Debug", "Release"), ["description"] = "Build configuration, default Debug (validation on)." },
                ["timeoutSec"] = new JsonObject { ["type"] = "integer", ["description"] = "How long to wait for the probe, default 240." },
            }),
        Tool("isopixel_stop", "Quits the running game (asks it to close, kills a game this server launched if it does not exit).", new JsonObject()),
        Tool("isopixel_status", "Whether the game runs: frame, clock, fps, validation counts; when it is down, the exit code and the last log lines (crash stack traces land there).",
            new JsonObject { ["logLines"] = new JsonObject { ["type"] = "integer", ["description"] = "Log lines to show when the game is down, default 60." } }),
        Tool("isopixel_commands", "The probe commands the running game offers (host and game), one per line with arguments. Call this before isopixel_call.",
            new JsonObject { ["grep"] = new JsonObject { ["type"] = "string", ["description"] = "Only commands whose name or summary contains this." } }),
        Tool("isopixel_call", "Runs one probe command in the running game and returns its JSON result. Commands run on the main thread between frames; some reply after frames pass (step, wait, profile, player.walk).",
            new JsonObject
            {
                ["cmd"] = new JsonObject { ["type"] = "string", ["description"] = "Command name, e.g. stats, player, entities, world.region, press, step, inspect, set, invoke, log." },
                ["args"] = new JsonObject { ["type"] = "object", ["description"] = "Command arguments as a JSON object, e.g. {\"x\": 20, \"y\": 39} or {\"path\": \"tuning.HoleRadius\", \"value\": 2.5}." },
                ["timeoutMs"] = new JsonObject { ["type"] = "integer", ["description"] = "How long the game may take to answer, default 15000 (raise for long step, wait or profile)." },
            }, ["cmd"]),
        Tool("isopixel_screenshot", "Captures the next frame and returns it as an image (scene only, or with the ImGui overlay).",
            new JsonObject
            {
                ["ui"] = new JsonObject { ["type"] = "boolean", ["description"] = "Include the ImGui overlay (debug windows), default false." },
                ["maxWidth"] = new JsonObject { ["type"] = "integer", ["description"] = "Shrink to at most this width in pixels, default 1280 (0 keeps the full framebuffer)." },
                ["path"] = new JsonObject { ["type"] = "string", ["description"] = "Also keep the PNG at this path (default a temp file)." },
            }),
        Tool("isopixel_log", "The game's recent console lines (stdout, stderr, logger, Vulkan validation). From the probe while it runs, from the launch log after it died.",
            new JsonObject
            {
                ["lines"] = new JsonObject { ["type"] = "integer", ["description"] = "At most this many lines, default 80." },
                ["since"] = new JsonObject { ["type"] = "integer", ["description"] = "Only lines from this sequence number (the 'next' of an earlier call)." },
                ["grep"] = new JsonObject { ["type"] = "string", ["description"] = "Only lines containing this text." },
            }),
    ];

    private static JsonObject Tool(string name, string description, JsonObject properties, string[]? required = null)
    {
        var schema = new JsonObject { ["type"] = "object", ["properties"] = properties };
        if (required is not null)
            schema["required"] = new JsonArray([.. required.Select(r => (JsonNode)r)]);
        return new JsonObject { ["name"] = name, ["description"] = description, ["inputSchema"] = schema };
    }

    private async Task<JsonObject> CallTool(JsonObject? parameters)
    {
        var name = parameters?["name"]?.GetValue<string>() ?? throw new ArgumentException("tools/call needs a name");
        var args = parameters["arguments"] as JsonObject ?? [];
        try
        {
            return name switch
            {
                "isopixel_launch" => await Launch(args).ConfigureAwait(false),
                "isopixel_stop" => await Stop().ConfigureAwait(false),
                "isopixel_status" => await Status(args).ConfigureAwait(false),
                "isopixel_commands" => await Commands(args).ConfigureAwait(false),
                "isopixel_call" => await Call(args).ConfigureAwait(false),
                "isopixel_screenshot" => await Screenshot(args).ConfigureAwait(false),
                "isopixel_log" => await Log(args).ConfigureAwait(false),
                _ => Text($"unknown tool {name}", true),
            };
        }
        catch (ProbeUnavailableException e)
        {
            return Text($"{e.Message}{DownNote(40)}", true);
        }
        catch (Exception e) when (e is InvalidOperationException or TimeoutException or IOException or JsonException)
        {
            return Text(e.Message, true);
        }
    }

    private async Task<JsonObject> Launch(JsonObject args)
    {
        if (await _client.IsUpAsync().ConfigureAwait(false))
            return Text($"a game already answers on port {_client.Port}: {await Brief().ConfigureAwait(false)}. isopixel_stop first to restart it.", false);
        var gameArgs = args["args"] is JsonArray list ? list.Select(a => a!.GetValue<string>()).ToArray() : ["--town"];
        var config = args["config"]?.GetValue<string>() ?? "Debug";
        var timeout = TimeSpan.FromSeconds(args["timeoutSec"]?.GetValue<int>() ?? 240);
        await _launcher.StartAsync(gameArgs, config, _client.Port, timeout).ConfigureAwait(false);
        return Text($"launched pid {_launcher.Process!.Id} ({config}, args {string.Join(' ', gameArgs)}), log {_launcher.LogPath}. {await Brief().ConfigureAwait(false)}", false);
    }

    private async Task<JsonObject> Stop()
    {
        var asked = false;
        try
        {
            await _client.CallAsync("quit", null, 3000).ConfigureAwait(false);
            asked = true;
        }
        catch (ProbeUnavailableException)
        {
        }

        if (_launcher.Process is not null)
        {
            await _launcher.StopAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
            return Text($"stopped (exit code {(_launcher.Process.HasExited ? _launcher.Process.ExitCode : -1)}). Last lines:\n{GameLauncher.Tail(_launcher.LogPath, 15)}", false);
        }

        return Text(asked ? "asked the game to quit" : "no game was running", false);
    }

    private async Task<JsonObject> Status(JsonObject args)
    {
        if (await _client.IsUpAsync().ConfigureAwait(false))
            return Text(await Brief().ConfigureAwait(false), false);
        return Text($"not running on port {_client.Port}.{DownNote(args["logLines"]?.GetValue<int>() ?? 60)}", false);
    }

    private async Task<JsonObject> Commands(JsonObject args)
    {
        var grep = args["grep"]?.GetValue<string>();
        var reply = await _client.CallAsync("help", grep is null ? null : new JsonObject { ["grep"] = grep }).ConfigureAwait(false);
        if (reply["ok"]?.GetValue<bool>() != true)
            return Text(reply["error"]?.GetValue<string>() ?? "help failed", true);
        var text = new StringBuilder();
        string? owner = null;
        foreach (var command in reply["result"]!.AsArray())
        {
            var o = command!["owner"]!.GetValue<string>();
            if (o != owner)
            {
                owner = o;
                text.AppendLine($"# {o} commands");
            }

            var commandArgs = command["args"]!.GetValue<string>();
            text.AppendLine($"{command["name"]}{(commandArgs.Length > 0 ? $" {{{commandArgs}}}" : "")}: {command["summary"]}");
        }

        return Text(text.ToString(), false);
    }

    private async Task<JsonObject> Call(JsonObject args)
    {
        var cmd = args["cmd"]?.GetValue<string>() ?? throw new InvalidOperationException("isopixel_call needs cmd");
        var timeout = args["timeoutMs"]?.GetValue<int>() ?? 15_000;
        var reply = await _client.CallAsync(cmd, args["args"], timeout).ConfigureAwait(false);
        return reply["ok"]?.GetValue<bool>() == true
            ? Text($"frame {reply["frame"]}: {reply["result"]?.ToJsonString() ?? "null"}", false)
            : Text($"error: {reply["error"]}", true);
    }

    private async Task<JsonObject> Screenshot(JsonObject args)
    {
        var request = new JsonObject
        {
            ["ui"] = args["ui"]?.GetValue<bool>() ?? false,
            ["maxWidth"] = args["maxWidth"]?.GetValue<int>() ?? 1280,
        };
        if (args["path"]?.GetValue<string>() is { } path)
            request["path"] = path;
        var reply = await _client.CallAsync("screenshot", request, 20_000).ConfigureAwait(false);
        if (reply["ok"]?.GetValue<bool>() != true)
            return Text($"error: {reply["error"]}", true);
        var result = reply["result"]!;
        var file = result["path"]!.GetValue<string>();
        var image = Convert.ToBase64String(await File.ReadAllBytesAsync(file).ConfigureAwait(false));
        return new JsonObject
        {
            ["content"] = new JsonArray(
                new JsonObject { ["type"] = "image", ["data"] = image, ["mimeType"] = "image/png" },
                new JsonObject { ["type"] = "text", ["text"] = $"frame {result["frame"]}, {result["width"]}x{result["height"]} (framebuffer {result["framebuffer"]?.ToJsonString()}), ui {result["ui"]}, saved {file}" }),
        };
    }

    private async Task<JsonObject> Log(JsonObject args)
    {
        var lines = args["lines"]?.GetValue<int>() ?? 80;
        if (!await _client.IsUpAsync().ConfigureAwait(false))
            return Text($"(the game is down; launch log {GameLauncher.LogFile(_client.Port)})\n{GameLauncher.Tail(_launcher.LogPath ?? GameLauncher.LogFile(_client.Port), lines)}", false);
        var request = new JsonObject { ["lines"] = lines };
        if (args["since"] is { } since)
            request["since"] = since.DeepClone();
        if (args["grep"] is { } grep)
            request["grep"] = grep.DeepClone();
        var reply = await _client.CallAsync("log", request).ConfigureAwait(false);
        if (reply["ok"]?.GetValue<bool>() != true)
            return Text($"error: {reply["error"]}", true);
        var text = new StringBuilder();
        foreach (var line in reply["result"]!["lines"]!.AsArray())
            text.AppendLine($"{line!["seq"]} {(line["stream"]!.GetValue<string>() == "err" ? "! " : "")}{line["text"]}");
        text.Append($"(next {reply["result"]!["next"]})");
        return Text(text.ToString(), false);
    }

    /// <summary>One line about the running game.</summary>
    private async Task<string> Brief()
    {
        var info = await _client.CallAsync("info").ConfigureAwait(false);
        var stats = await _client.CallAsync("stats").ConfigureAwait(false);
        var i = info["result"]!;
        var s = stats["result"]!;
        return $"{i["title"]} pid {i["pid"]}, frame {i["frame"]}, paused {i["paused"]}, fps {s["fps"]}, cpu avg {s["cpuWorkMs"]!["avg"]} ms, validation errors {i["validation"]!["errors"]} warnings {i["validation"]!["warnings"]}, window {i["window"]!["size"]!.ToJsonString()} fb {i["window"]!["framebuffer"]!.ToJsonString()}, roots {string.Join(' ', i["roots"]!.AsObject().Select(p => p.Key))}";
    }

    private string DownNote(int lines)
    {
        if (_launcher.Process is { HasExited: true } process)
            return $"\nThe game this server launched exited with code {process.ExitCode}. Last {lines} log lines ({_launcher.LogPath}):\n{GameLauncher.Tail(_launcher.LogPath, lines)}";
        var log = GameLauncher.LogFile(_client.Port);
        return File.Exists(log) ? $"\nLast launch log ({log}):\n{GameLauncher.Tail(log, lines)}" : "";
    }

    private static JsonObject Text(string text, bool error) => new()
    {
        ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = text }),
        ["isError"] = error,
    };

    private static JsonObject Error(JsonNode? id, int code, string message) => new()
    {
        ["jsonrpc"] = "2.0",
        ["id"] = id,
        ["error"] = new JsonObject { ["code"] = code, ["message"] = message },
    };

    private void Send(Stream stdout, JsonObject message)
    {
        var bytes = Encoding.UTF8.GetBytes(message.ToJsonString() + "\n");
        lock (_write)
        {
            stdout.Write(bytes);
            stdout.Flush();
        }
    }
}
