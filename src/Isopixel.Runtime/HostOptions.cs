using System.Globalization;
using Brutal.Numerics;
using Brutal.VulkanApi;

namespace Isopixel.Runtime;

/// <summary>
/// Host settings, parsed from the developer flags: --smoke-frames N, --smoke-resize, --present fifo|immediate|mailbox,
/// --validation, --no-validation, --stock-imgui-platform (use Brutal's GlfwBackend.NewFrame, for comparison), --no-splash,
/// --capture PATH (write the scene of frame --capture-frame N, default 120, as PNG without the UI, print the game's audit
/// line, then quit), --capture-dir DIR with --capture-every N (write every Nth frame as DIR/frame_NNNNN.png without the UI),
/// --probe (serve the debug probe on 127.0.0.1:47811, ADR 0012) or --probe-port N (on port N).
/// </summary>
public sealed record HostOptions
{
    public string Title { get; init; } = "Isopixel";

    public int2 WindowSize { get; init; } = new(1600, 900);

    public bool Validation { get; init; }

    public bool SmokeResize { get; init; }

    public bool StockImGuiPlatform { get; init; }

    /// <summary>Skips the BRUTAL logo splash (licence 2.2 asks for it before gameplay; use for development and automation only).</summary>
    public bool NoSplash { get; init; }

    /// <summary>Steps a fixed 1/120 s per frame, so frame N shows the same world on every run.</summary>
    public bool FixedStep { get; init; }

    /// <summary>Hermetic run: the game reads no live input and the streamer has no time budget.</summary>
    public bool Automation { get; init; }

    public VkPresentModeKHR PresentMode { get; init; } = VkPresentModeKHR.FifoKHR;

    /// <summary>Frames before a smoke run quits and prints its report (0: no smoke run). Smoke runs skip the splash.</summary>
    public int SmokeFrames { get; init; }

    public string? CapturePath { get; init; }

    public int CaptureFrame { get; init; } = 120;

    public string? CaptureDir { get; init; }

    public int CaptureEvery { get; init; }

    /// <summary>TCP port of the debug probe on the loopback interface (ADR 0012); 0 runs without it.</summary>
    public int ProbePort { get; init; }

    /// <summary>Parses the host flags; every other argument goes to &lt;paramref name="rest"/&gt;, in order, for the game.</summary>
    public static HostOptions Parse(ReadOnlySpan<string> args, List<string> rest)
    {
        ArgumentNullException.ThrowIfNull(rest);
#if DEBUG
        var options = new HostOptions { Validation = true };
#else
        var options = new HostOptions();
#endif
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--smoke-frames" when i + 1 < args.Length:
                    options = options with { SmokeFrames = int.Parse(args[++i], CultureInfo.InvariantCulture) };
                    break;
                case "--smoke-resize":
                    options = options with { SmokeResize = true };
                    break;
                case "--present" when i + 1 < args.Length:
                    options = options with
                    {
                        PresentMode = args[++i] switch
                        {
                            "fifo" => VkPresentModeKHR.FifoKHR,
                            "immediate" => VkPresentModeKHR.ImmediateKHR,
                            "mailbox" => VkPresentModeKHR.MailboxKHR,
                            var other => throw new ArgumentException($"Unknown present mode '{other}'", nameof(args)),
                        },
                    };
                    break;
                case "--stock-imgui-platform":
                    options = options with { StockImGuiPlatform = true };
                    break;
                case "--capture" when i + 1 < args.Length:
                    options = options with { CapturePath = args[++i] };
                    break;
                case "--capture-frame" when i + 1 < args.Length:
                    options = options with { CaptureFrame = Math.Max(1, int.Parse(args[++i], CultureInfo.InvariantCulture)) };
                    break;
                case "--capture-dir" when i + 1 < args.Length:
                    options = options with { CaptureDir = args[++i] };
                    break;
                case "--capture-every" when i + 1 < args.Length:
                    options = options with { CaptureEvery = Math.Max(1, int.Parse(args[++i], CultureInfo.InvariantCulture)) };
                    break;
                case "--probe":
                    options = options with { ProbePort = Probe.ProbeServer.DEFAULT_PORT };
                    break;
                case "--probe-port" when i + 1 < args.Length:
                    options = options with { ProbePort = int.Parse(args[++i], CultureInfo.InvariantCulture) };
                    break;
                case "--no-splash":
                    options = options with { NoSplash = true };
                    break;
                case "--validation":
                    options = options with { Validation = true };
                    break;
                case "--no-validation":
                    options = options with { Validation = false };
                    break;
                default:
                    rest.Add(args[i]);
                    break;
            }
        }

        if (options is { CaptureDir: not null, CaptureEvery: 0 })
            options = options with { CaptureEvery = 30 };
        return options;
    }
}
