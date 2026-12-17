using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Isopixel.Runtime.Probe;

/// <summary>One request waiting for the main thread: the command, its arguments and the completion the connection thread awaits.</summary>
internal sealed class ProbeCall(string command, JsonElement args)
{
    private readonly TaskCompletionSource<(bool Ok, JsonNode? Result, string? Error, int Frame)> _done = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public string Command { get; } = command;

    public JsonElement Args { get; } = args;

    public Task<(bool Ok, JsonNode? Result, string? Error, int Frame)> Done => _done.Task;

    /// <summary>The caller stopped waiting (timeout or closed connection): a pending reply is dropped.</summary>
    public volatile bool Abandoned;

    public void Complete(JsonNode? result, int frame) => _done.TrySetResult((true, result, null, frame));

    public void Fail(string error, int frame) => _done.TrySetResult((false, null, error, frame));
}

/// <summary>
/// The probe's socket (ADR 0012): a TCP listener on the loopback interface only, one line of JSON per request and per reply
/// (<c>{"id": 1, "cmd": "stats", "args": {..}, "timeoutMs": 10000}</c> to <c>{"id": 1, "ok": true, "frame": 812, "result": ..}</c>). Connection
/// threads parse and queue calls; <see cref="ProbeDispatcher"/> runs them on the main thread. Nothing here touches game state.
/// </summary>
internal sealed class ProbeServer : IDisposable
{
    public const int DEFAULT_PORT = 47811;
    private const int DEFAULT_TIMEOUT_MS = 15_000;
    private const int MAX_TIMEOUT_MS = 600_000;

    private readonly TcpListener _listener;
    private readonly ConcurrentQueue<ProbeCall> _queue = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly Action? _wake;

    /// <param name="port">0 picks a free port (tests).</param>
    /// <param name="wake">Called after a call is queued, from a connection thread: wakes a main loop that waits for events.</param>
    public ProbeServer(int port, Action? wake = null)
    {
        _wake = wake;
        _listener = new TcpListener(IPAddress.Loopback, port);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _ = Task.Run(AcceptLoop);
    }

    public int Port { get; }

    public int Connections => _connections;

    private int _connections;

    public bool TryDequeue(out ProbeCall call) => _queue.TryDequeue(out call!);

    public void Dispose()
    {
        _stop.Cancel();
        _listener.Stop();
        while (_queue.TryDequeue(out var call))
            call.Fail("the game is shutting down", -1);
        _stop.Dispose();
    }

    private async Task AcceptLoop()
    {
        while (!_stop.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(_stop.Token).ConfigureAwait(false);
            }
            catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException or SocketException)
            {
                return;
            }

            _ = Task.Run(() => Serve(client));
        }
    }

    private async Task Serve(TcpClient client)
    {
        Interlocked.Increment(ref _connections);
        try
        {
            using (client)
            {
                client.NoDelay = true;
                var stream = client.GetStream();
                using var reader = new StreamReader(stream, new UTF8Encoding(false));
                using var writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
                while (!_stop.IsCancellationRequested)
                {
                    var line = await reader.ReadLineAsync(_stop.Token).ConfigureAwait(false);
                    if (line is null)
                        return;
                    if (line.Length == 0)
                        continue;
                    var reply = await Handle(line).ConfigureAwait(false);
                    await writer.WriteLineAsync(reply).ConfigureAwait(false);
                }
            }
        }
        catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException or SocketException)
        {
            // The client went away or the game is closing.
        }
        finally
        {
            Interlocked.Decrement(ref _connections);
        }
    }

    /// <summary>Parses one request line, queues it and waits for the main thread's answer.</summary>
    internal async Task<string> Handle(string line)
    {
        JsonElement? id = null;
        ProbeCall call;
        int timeout;
        try
        {
            using var document = JsonDocument.Parse(line);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return ProbeJson.Reply(null, false, null, "a request is a JSON object: {\"cmd\": \"help\"}", -1);
            if (root.TryGetProperty("id"u8, out var idValue))
                id = idValue.Clone();
            if (!root.TryGetProperty("cmd"u8, out var cmd) || cmd.ValueKind != JsonValueKind.String || cmd.GetString() is not { Length: > 0 } name)
                return ProbeJson.Reply(id, false, null, "missing 'cmd' (a command name, see 'help')", -1);
            var args = root.TryGetProperty("args"u8, out var argsValue) ? argsValue.Clone() : default;
            timeout = root.TryGetProperty("timeoutMs"u8, out var t) && t.TryGetInt32(out var ms) ? Math.Clamp(ms, 1, MAX_TIMEOUT_MS) : DEFAULT_TIMEOUT_MS;
            call = new ProbeCall(name, args);
        }
        catch (JsonException e)
        {
            return ProbeJson.Reply(null, false, null, $"bad JSON: {e.Message}", -1);
        }

        _queue.Enqueue(call);
        _wake?.Invoke();
        using var timer = new CancellationTokenSource(timeout);
        try
        {
            var (ok, result, error, frame) = await call.Done.WaitAsync(timer.Token).ConfigureAwait(false);
            return ProbeJson.Reply(id, ok, result, error, frame);
        }
        catch (OperationCanceledException)
        {
            call.Abandoned = true;
            return ProbeJson.Reply(id, false, null, $"timed out after {timeout} ms (the game is busy, paused in a modal state or not rendering; pass timeoutMs for long waits)", -1);
        }
    }
}
