using Isopixel.Sim;
using Isopixel.World;

namespace Isopixel.Runtime.Probe;

/// <summary>A command of the probe: a name, a one-line summary, the arguments in words, the owner (host or game) and the handler.</summary>
public sealed record ProbeCommand(string Name, string Summary, string Args, string Owner, Func<ProbeArgs, object?> Handler);

/// <summary>
/// What the probe can reach (ADR 0012): commands (the host's built-ins and the game's own) and named objects the reflection commands
/// (<c>inspect</c>, <c>set</c>, <c>invoke</c>) start from. A game registers both at load through <see cref="GameContext.Probe"/>; the registry
/// exists whether or not the probe server runs (<c>--probe</c>), so registering costs nothing at run time. Handlers run on the main thread
/// between frames: they may read and change any game state. A handler returns a value the reply serialises (anonymous objects, records,
/// arrays, dictionaries, JSON nodes), or a <see cref="ProbePending"/> for a reply that needs frames to pass.
/// </summary>
public sealed class ProbeRegistry
{
    private readonly Dictionary<string, ProbeCommand> _commands = new(StringComparer.Ordinal);
    private readonly Dictionary<string, object> _roots = new(StringComparer.Ordinal);
    private string _owner = "host";

    public IEnumerable<ProbeCommand> Commands => _commands.Values;

    public IReadOnlyDictionary<string, object> Roots => _roots;

    /// <summary>The tile names the world commands print and accept (<see cref="UseTiles"/>).</summary>
    public TileRegistry? Tiles { get; private set; }

    /// <summary>The simulation the entity commands read and change (<see cref="UseSimulation"/>).</summary>
    public EntitySimulation? Simulation { get; private set; }

    /// <summary>The streamed world (set by <see cref="GameContext.UseWorld"/>, or <see cref="UseWorld"/> for a world the host does not stream).</summary>
    public WorldMap? World { get; private set; }

    /// <summary>Adds a command. Names are dotted lowercase words (<c>player.walk</c>); a second command of the same name is an error.</summary>
    public void Command(string name, string summary, string args, Func<ProbeArgs, object?> handler)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        ArgumentNullException.ThrowIfNull(handler);
        if (!_commands.TryAdd(name, new ProbeCommand(name, summary, args, _owner, handler)))
            throw new InvalidOperationException($"Probe command '{name}' is already registered");
    }

    /// <summary>Names an object for the reflection commands: <c>inspect {path: "name.Member[2]"}</c>. Exposing a name again replaces it.</summary>
    public void Expose(string name, object target)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        ArgumentNullException.ThrowIfNull(target);
        if (name.Contains('.', StringComparison.Ordinal) || name.Contains('[', StringComparison.Ordinal))
            throw new ArgumentException($"Probe root '{name}' must not contain '.' or '['", nameof(name));
        _roots[name] = target;
    }

    public void UseTiles(TileRegistry tiles)
    {
        ArgumentNullException.ThrowIfNull(tiles);
        Tiles = tiles;
        Expose("tiles", tiles);
    }

    public void UseSimulation(EntitySimulation simulation)
    {
        ArgumentNullException.ThrowIfNull(simulation);
        Simulation = simulation;
        Expose("sim", simulation);
        Expose("store", simulation.Store);
    }

    public void UseWorld(WorldMap world)
    {
        ArgumentNullException.ThrowIfNull(world);
        World = world;
        Expose("world", world);
    }

    /// <summary>Commands added after this call are listed as the game's.</summary>
    internal void BeginGame() => _owner = "game";

    internal object? Invoke(string name, ProbeArgs args)
    {
        if (_commands.TryGetValue(name, out var command))
            return command.Handler(args);
        var close = _commands.Keys.Where(k => k.Contains(name, StringComparison.OrdinalIgnoreCase) || name.Contains(k, StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal).Take(8);
        throw new ProbeException($"unknown command '{name}' (try 'help'{(close.Any() ? "; close: " + string.Join(", ", close) : "")})");
    }
}
