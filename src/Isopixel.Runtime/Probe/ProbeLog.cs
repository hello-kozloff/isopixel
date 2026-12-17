using System.Text;

namespace Isopixel.Runtime.Probe;

/// <summary>
/// The last lines the game printed (stdout and stderr, so also the logger and Vulkan validation), numbered, for the <c>log</c> command.
/// Installed only with <c>--probe</c>: <see cref="Install"/> wraps the console writers in a tee that still writes everything through.
/// </summary>
internal sealed class ProbeLog
{
    private readonly (long Seq, string Stream, string Text)[] _lines;
    private readonly Lock _lock = new();
    private long _next;

    public ProbeLog(int capacity = 4000)
    {
        _lines = new (long, string, string)[capacity];
    }

    /// <summary>Sequence number the next line will get.</summary>
    public long Next
    {
        get
        {
            lock (_lock)
                return _next;
        }
    }

    public void Install()
    {
        Console.SetOut(new Tee(Console.Out, this, "out"));
        Console.SetError(new Tee(Console.Error, this, "err"));
    }

    public void Add(string stream, string text)
    {
        lock (_lock)
        {
            _lines[_next % _lines.Length] = (_next, stream, text);
            _next++;
        }
    }

    /// <summary>Lines numbered at least <paramref name="since"/>, the last <paramref name="max"/> of them, optionally only those containing <paramref name="grep"/>.</summary>
    public List<(long Seq, string Stream, string Text)> Read(long since, int max, string? grep)
    {
        var result = new List<(long, string, string)>();
        lock (_lock)
        {
            var first = Math.Max(Math.Max(0, since), _next - _lines.Length);
            for (var seq = first; seq < _next; seq++)
            {
                var line = _lines[seq % _lines.Length];
                if (grep is null || line.Text.Contains(grep, StringComparison.OrdinalIgnoreCase))
                    result.Add(line);
            }
        }

        if (result.Count > max)
            result.RemoveRange(0, result.Count - max);
        return result;
    }

    /// <summary>Writes through to the real console and collects whole lines.</summary>
    internal sealed class Tee(TextWriter inner, ProbeLog log, string stream) : TextWriter
    {
        private readonly StringBuilder _partial = new();

        public override Encoding Encoding => inner.Encoding;

        public override void Write(char value)
        {
            inner.Write(value);
            Collect(value);
        }

        public override void Write(string? value)
        {
            if (value is null)
                return;
            inner.Write(value);
            foreach (var c in value)
                Collect(c);
        }

        public override void Write(char[] buffer, int index, int count)
        {
            inner.Write(buffer, index, count);
            for (var i = 0; i < count; i++)
                Collect(buffer[index + i]);
        }

        public override void WriteLine(string? value)
        {
            Write(value);
            Write(Environment.NewLine);
        }

        public override void Flush() => inner.Flush();

        private void Collect(char c)
        {
            lock (_partial)
            {
                if (c == '\n')
                {
                    log.Add(stream, _partial.ToString().TrimEnd('\r'));
                    _partial.Clear();
                }
                else
                {
                    _partial.Append(c);
                }
            }
        }
    }
}
