using System.Text.Json.Nodes;

namespace Isopixel.Runtime.Probe;

/// <summary>
/// Runs probe calls on the main thread: <see cref="Pump"/> (once per loop iteration, before the game's update) first polls the pending
/// replies, then runs the calls that arrived. A handler that throws answers with the exception's message; the game keeps running.
/// </summary>
internal sealed class ProbeDispatcher(ProbeRegistry registry, ProbeServer server)
{
    private readonly List<(ProbeCall Call, ProbePending Pending)> _pending = [];

    public ProbeServer Server => server;

    public int PendingCount => _pending.Count;

    /// <summary>The frame number stamped on replies.</summary>
    public int Frame { get; set; }

    public void Pump()
    {
        for (var i = _pending.Count - 1; i >= 0; i--)
        {
            var (call, pending) = _pending[i];
            if (call.Abandoned)
            {
                _pending.RemoveAt(i);
                continue;
            }

            try
            {
                var (done, result) = pending.Poll();
                if (!done)
                    continue;
                _pending.RemoveAt(i);
                call.Complete(Detach(ProbeJson.ToNode(result)), Frame);
            }
            catch (Exception e)
            {
                _pending.RemoveAt(i);
                call.Fail(Describe(e), Frame);
            }
        }

        while (server.TryDequeue(out var call))
        {
            try
            {
                var result = registry.Invoke(call.Command, new ProbeArgs(call.Args));
                if (result is ProbePending pending)
                    _pending.Add((call, pending));
                else
                    call.Complete(Detach(ProbeJson.ToNode(result)), Frame);
            }
            catch (Exception e)
            {
                call.Fail(Describe(e), Frame);
            }
        }
    }

    private static JsonNode? Detach(JsonNode? node) => node?.Parent is null ? node : node.DeepClone();

    private static string Describe(Exception e)
    {
        if (e is System.Reflection.TargetInvocationException { InnerException: { } inner })
            e = inner;
        return e is ProbeException ? e.Message : $"{e.GetType().Name}: {e.Message}\n{e.StackTrace}";
    }
}
