using System.Diagnostics;
using System.Text;

namespace Isopixel.Probe;

/// <summary>
/// Starts the sample game with the probe (<c>eng/run.sh ARGS --probe-port PORT</c>), its output in a log file, and waits until the probe
/// answers. The log stays readable after a crash: <see cref="Tail"/>.
/// </summary>
internal sealed class GameLauncher
{
    public Process? Process { get; private set; }

    public string? LogPath { get; private set; }

    public int Port { get; private set; }

    /// <summary>The repository root: ISOPIXEL_ROOT, or the first parent of the working directory or of this tool holding Isopixel.slnx.</summary>
    public static string RepoRoot()
    {
        if (Environment.GetEnvironmentVariable("ISOPIXEL_ROOT") is { Length: > 0 } root)
            return root;
        foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            for (var dir = new DirectoryInfo(start); dir is not null; dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "Isopixel.slnx")))
                    return dir.FullName;
            }
        }

        throw new InvalidOperationException("cannot find the repository (Isopixel.slnx); set ISOPIXEL_ROOT");
    }

    public static string LogFile(int port) => Path.Combine(Path.GetTempPath(), "isopixel-probe", $"game-{port}.log");

    public bool Running => Process is { HasExited: false };

    /// <summary>Starts the game and waits for its probe; throws with the log tail when the game exits first or the wait times out.</summary>
    public async Task StartAsync(IReadOnlyList<string> gameArgs, string config, int port, TimeSpan timeout, CancellationToken cancel = default)
    {
        var root = RepoRoot();
        Port = port;
        LogPath = LogFile(port);
        Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
        var start = new ProcessStartInfo("/bin/bash") { WorkingDirectory = root, UseShellExecute = false };
        start.ArgumentList.Add("-c");
        start.ArgumentList.Add("exec eng/run.sh \"$@\" >\"$ISOPIXEL_PROBE_LOG\" 2>&1 </dev/null");
        start.ArgumentList.Add("isopixel");
        foreach (var arg in gameArgs)
            start.ArgumentList.Add(arg);
        start.ArgumentList.Add("--probe-port");
        start.ArgumentList.Add(port.ToString(System.Globalization.CultureInfo.InvariantCulture));
        start.Environment["CONFIG"] = config;
        start.Environment["ISOPIXEL_PROBE_LOG"] = LogPath;
        Process = Process.Start(start) ?? throw new InvalidOperationException("could not start eng/run.sh");

        var client = new ProbeClient(port);
        var deadline = Stopwatch.GetTimestamp() + (long)(timeout.TotalSeconds * Stopwatch.Frequency);
        while (Stopwatch.GetTimestamp() < deadline)
        {
            cancel.ThrowIfCancellationRequested();
            if (Process.HasExited)
                throw new InvalidOperationException($"the game exited with code {Process.ExitCode} before its probe answered. Log {LogPath}:\n{Tail(LogPath, 40)}");
            if (await client.IsUpAsync(cancel).ConfigureAwait(false))
                return;
            await Task.Delay(500, cancel).ConfigureAwait(false);
        }

        throw new TimeoutException($"the probe did not answer within {timeout.TotalSeconds:F0} s. Log {LogPath}:\n{Tail(LogPath, 40)}");
    }

    /// <summary>Waits for the launched game to exit, then kills it if it is still there.</summary>
    public async Task StopAsync(TimeSpan grace)
    {
        if (Process is not { } process)
            return;
        try
        {
            using var wait = new CancellationTokenSource(grace);
            await process.WaitForExitAsync(wait.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
        }
    }

    public void Kill()
    {
        if (Process is { HasExited: false } process)
            process.Kill(entireProcessTree: true);
    }

    /// <summary>The last <paramref name="lines"/> lines of a text file, or a note when it does not exist.</summary>
    public static string Tail(string? path, int lines)
    {
        if (path is null || !File.Exists(path))
            return "(no log)";
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var all = reader.ReadToEnd().Split('\n');
        return string.Join('\n', all.Skip(Math.Max(0, all.Length - lines)));
    }
}
