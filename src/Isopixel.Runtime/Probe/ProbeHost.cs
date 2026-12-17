using System.Diagnostics;
using Brutal.GlfwApi;
using Isopixel.Runtime.Input;

namespace Isopixel.Runtime.Probe;

/// <summary>
/// The probe inside a running host (<c>--probe</c>, ADR 0012): the socket, the dispatcher, the clock, the injected keys and the console log.
/// The host calls <see cref="Pump"/> at the top of every loop iteration, <see cref="Apply"/> on the frame time, and <see cref="AfterInputRead"/>
/// after the input map read the frame. Without <c>--probe</c> none of this exists and the loop is unchanged.
/// </summary>
internal sealed class ProbeHost : IDisposable
{
    private readonly ProbeDispatcher _dispatcher;

    public ProbeHost(int port, ProbeRegistry registry, ProbeLog log)
    {
        Registry = registry;
        Log = log;
        // glfwPostEmptyEvent may be called from any thread: it wakes a loop waiting in WaitEvents (iconified window).
        Server = new ProbeServer(port, Glfw.PostEmptyEvent);
        _dispatcher = new ProbeDispatcher(registry, Server);
        Inspector = new ProbeInspector(registry);
    }

    public ProbeRegistry Registry { get; }

    public ProbeServer Server { get; }

    public ProbeLog Log { get; }

    public ProbeInspector Inspector { get; }

    public ProbeClock Clock { get; } = new();

    public ProbeKeySource? Keys { get; private set; }

    public long StartTimestamp { get; } = Stopwatch.GetTimestamp();

    /// <summary>Wraps the window's key source so the probe can hold keys.</summary>
    public IKeySource WrapKeys(IKeySource inner)
    {
        Keys = new ProbeKeySource(inner);
        return Keys;
    }

    /// <summary>Registers the host's commands; called once the context exists, before the game loads (its commands come after).</summary>
    public void Attach(GameContext host)
    {
        HostCommands.Register(this, host);
        Registry.BeginGame();
        Console.WriteLine($"probe: listening on 127.0.0.1:{Server.Port} (eng/probe.sh call help)");
    }

    public void Pump(int frames)
    {
        _dispatcher.Frame = frames;
        _dispatcher.Pump();
    }

    public float Apply(float deltaSeconds) => Clock.Apply(deltaSeconds);

    public void AfterInputRead() => Keys?.AfterRead();

    public void Dispose() => Server.Dispose();
}
