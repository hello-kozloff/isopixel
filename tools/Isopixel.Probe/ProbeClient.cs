using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Isopixel.Probe;

/// <summary>The probe could not be reached (no game with --probe on that port).</summary>
internal sealed class ProbeUnavailableException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// One request to the game's probe: connects to 127.0.0.1, writes <c>{"id", "cmd", "args", "timeoutMs"}</c> as one line and reads the reply
/// line (<c>{"id", "ok", "frame", "result" | "error"}</c>).
/// </summary>
internal sealed class ProbeClient(int port)
{
    public const int DEFAULT_PORT = 47811;

    private static int _nextId;

    public int Port { get; } = port;

    /// <summary>The port from ISOPIXEL_PROBE_PORT, or the default.</summary>
    public static int DefaultPort() =>
        int.TryParse(Environment.GetEnvironmentVariable("ISOPIXEL_PROBE_PORT"), out var port) && port > 0 ? port : DEFAULT_PORT;

    public async Task<JsonObject> CallAsync(string command, JsonNode? args = null, int timeoutMs = 15_000, CancellationToken cancel = default)
    {
        using var client = new TcpClient { NoDelay = true };
        try
        {
            using var connect = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            connect.CancelAfter(2000);
            await client.ConnectAsync("127.0.0.1", Port, connect.Token).ConfigureAwait(false);
        }
        catch (Exception e) when (e is SocketException or OperationCanceledException)
        {
            throw new ProbeUnavailableException($"no game probe on 127.0.0.1:{Port} (start the game with --probe, or isopixel_launch)", e);
        }

        var request = new JsonObject
        {
            ["id"] = Interlocked.Increment(ref _nextId),
            ["cmd"] = command,
            ["args"] = args?.DeepClone() ?? new JsonObject(),
            ["timeoutMs"] = timeoutMs,
        };
        var stream = client.GetStream();
        var bytes = Encoding.UTF8.GetBytes(request.ToJsonString() + "\n");
        await stream.WriteAsync(bytes, cancel).ConfigureAwait(false);
        using var reader = new StreamReader(stream, new UTF8Encoding(false));
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(timeoutMs + 5000);
        string? line;
        try
        {
            line = await reader.ReadLineAsync(timeout.Token).ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or OperationCanceledException)
        {
            throw new ProbeUnavailableException($"the game closed the connection or stopped answering ({e.Message})", e);
        }

        if (line is null)
            throw new ProbeUnavailableException("the game closed the connection (it may have quit or crashed)");
        return JsonNode.Parse(line) as JsonObject ?? throw new JsonException("the reply is not a JSON object");
    }

    /// <summary>Whether a probe answers ping within a short time.</summary>
    public async Task<bool> IsUpAsync(CancellationToken cancel = default)
    {
        try
        {
            var reply = await CallAsync("ping", null, 3000, cancel).ConfigureAwait(false);
            return reply["ok"]?.GetValue<bool>() == true;
        }
        catch (ProbeUnavailableException)
        {
            return false;
        }
    }
}
