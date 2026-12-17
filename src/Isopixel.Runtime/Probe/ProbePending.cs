namespace Isopixel.Runtime.Probe;

/// <summary>
/// A command result that is not ready yet (a screenshot, a step, a wait, a profile): the probe polls it once per frame on the main thread,
/// before it runs new calls, until it reports done. The reply goes out then; a caller that gave up (timeout) cancels the poll.
/// </summary>
public sealed class ProbePending
{
    private readonly Func<(bool Done, object? Result)> _poll;

    private ProbePending(Func<(bool Done, object? Result)> poll)
    {
        _poll = poll;
    }

    /// <summary>Polls <paramref name="poll"/> every frame until it returns Done; its Result is the reply.</summary>
    public static ProbePending Until(Func<(bool Done, object? Result)> poll)
    {
        ArgumentNullException.ThrowIfNull(poll);
        return new ProbePending(poll);
    }

    /// <summary>Replies with <paramref name="result"/> once <paramref name="done"/> is true.</summary>
    public static ProbePending When(Func<bool> done, Func<object?> result)
    {
        ArgumentNullException.ThrowIfNull(done);
        ArgumentNullException.ThrowIfNull(result);
        return new ProbePending(() => done() ? (true, result()) : (false, null));
    }

    internal (bool Done, object? Result) Poll() => _poll();
}
