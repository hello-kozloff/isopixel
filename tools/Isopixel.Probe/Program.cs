using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Isopixel.Probe;

// isopixel-probe: the client of the engine's debug probe (ADR 0012, docs/engine/runtime/probe.md).
//   call CMD [key=value ... | JSON object]   one command, prints the result as JSON (any unknown first word is a command too)
//   shot [--ui] [--max-width N] [--out PATH]  screenshot, prints the PNG path
//   launch [GAME ARGS]                        builds and starts the game with the probe (default --town), waits until it answers
//   stop | status | wait-ready [SECONDS]      quit the game | is it up | wait until the probe answers
//   mcp                                       MCP server over stdio (registered in .mcp.json)
// Options anywhere: --port N (or ISOPIXEL_PROBE_PORT), --timeout MS, --pretty, --config Debug|Release (launch).
var port = ProbeClient.DefaultPort();
var timeout = 15_000;
var pretty = false;
var config = "Debug";
var rest = new List<string>();
for (var i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--port" when i + 1 < args.Length:
            port = int.Parse(args[++i], CultureInfo.InvariantCulture);
            break;
        case "--timeout" when i + 1 < args.Length:
            timeout = int.Parse(args[++i], CultureInfo.InvariantCulture);
            break;
        case "--pretty":
            pretty = true;
            break;
        case "--config" when i + 1 < args.Length:
            config = args[++i];
            break;
        default:
            rest.Add(args[i]);
            break;
    }
}

if (rest.Count == 0 || rest[0] is "-h" or "--help")
{
    Console.Error.WriteLine("usage: isopixel-probe call CMD [key=value ...] | shot [--ui] | launch [args] | stop | status | wait-ready [s] | mcp   (eng/probe.sh call help lists the game's commands)");
    return 64;
}

var client = new ProbeClient(port);
var json = new JsonSerializerOptions { WriteIndented = pretty };
try
{
    switch (rest[0])
    {
        case "mcp":
            return await new McpServer(port).RunAsync();
        case "status":
            if (!await client.IsUpAsync())
            {
                Console.WriteLine($"down (port {port})");
                var log = GameLauncher.LogFile(port);
                if (File.Exists(log))
                    Console.WriteLine($"last launch log {log}:\n{GameLauncher.Tail(log, 20)}");
                return 2;
            }

            return Print(await client.CallAsync("info", null, timeout));
        case "wait-ready":
            var seconds = rest.Count > 1 ? double.Parse(rest[1], CultureInfo.InvariantCulture) : 120;
            var until = DateTime.UtcNow.AddSeconds(seconds);
            while (DateTime.UtcNow < until)
            {
                if (await client.IsUpAsync())
                    return Print(await client.CallAsync("ping"));
                await Task.Delay(500);
            }

            Console.Error.WriteLine($"no probe on port {port} after {seconds} s");
            return 2;
        case "launch":
            if (await client.IsUpAsync())
            {
                Console.Error.WriteLine($"a game already answers on port {port}");
                return 1;
            }

            var launcher = new GameLauncher();
            await launcher.StartAsync(rest.Count > 1 ? rest.Skip(1).ToArray() : ["--town"], config, port, TimeSpan.FromSeconds(240));
            Console.WriteLine($"launched pid {launcher.Process!.Id}, log {launcher.LogPath}");
            return 0;
        case "stop":
            return Print(await client.CallAsync("quit", null, timeout));
        case "shot":
            var shot = new JsonObject { ["ui"] = rest.Contains("--ui") };
            var maxWidth = rest.IndexOf("--max-width");
            if (maxWidth > 0 && maxWidth + 1 < rest.Count)
                shot["maxWidth"] = int.Parse(rest[maxWidth + 1], CultureInfo.InvariantCulture);
            var output = rest.IndexOf("--out");
            if (output > 0 && output + 1 < rest.Count)
                shot["path"] = Path.GetFullPath(rest[output + 1]);
            var reply = await client.CallAsync("screenshot", shot, Math.Max(timeout, 20_000));
            if (reply["ok"]?.GetValue<bool>() == true)
            {
                Console.WriteLine(reply["result"]!["path"]!.GetValue<string>());
                return 0;
            }

            return Print(reply);
        default:
            var command = rest[0] == "call" ? (rest.Count > 1 ? rest[1] : "help") : rest[0];
            var argsStart = rest[0] == "call" ? 2 : 1;
            return Print(await client.CallAsync(command, ParseArgs(rest.Skip(argsStart).ToArray()), timeout));
    }
}
catch (ProbeUnavailableException e)
{
    Console.Error.WriteLine(e.Message);
    return 2;
}
catch (Exception e) when (e is InvalidOperationException or TimeoutException)
{
    Console.Error.WriteLine(e.Message);
    return 1;
}

// A JSON object as the only argument, or key=value pairs whose values are read as JSON when they parse (numbers, true, [1,2]) and as text otherwise.
static JsonObject ParseArgs(string[] items)
{
    if (items.Length == 1 && items[0].TrimStart().StartsWith('{'))
        return JsonNode.Parse(items[0]) as JsonObject ?? throw new InvalidOperationException("the argument object must be a JSON object");
    var result = new JsonObject();
    foreach (var item in items)
    {
        var eq = item.IndexOf('=', StringComparison.Ordinal);
        if (eq <= 0)
            throw new InvalidOperationException($"argument '{item}' is not key=value (or pass one JSON object)");
        var key = item[..eq];
        var text = item[(eq + 1)..];
        JsonNode? value;
        try
        {
            value = JsonNode.Parse(text);
        }
        catch (JsonException)
        {
            value = text;
        }

        result[key] = value;
    }

    return result;
}

int Print(JsonObject reply)
{
    if (reply["ok"]?.GetValue<bool>() == true)
    {
        Console.WriteLine(reply["result"]?.ToJsonString(json) ?? "null");
        return 0;
    }

    Console.Error.WriteLine($"error: {reply["error"]}");
    return 1;
}
