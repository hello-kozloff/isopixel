using System.Globalization;
using Brutal.VulkanApi;

namespace Game.Client;

/// <summary>
/// Command line: --smoke-frames N, --smoke-resize, --present fifo|immediate, --validation, --no-validation,
/// --stress N (no culling, about N floor sprites in the world), --stack S (stress: S overlapping floor sprites per tile,
/// so most of them are on screen), --zoom Z, --no-splash, --stock-imgui-platform (use Brutal's GlfwBackend.NewFrame, for comparison).
/// </summary>
internal sealed record ClientOptions(int SmokeFrames, bool SmokeResize, VkPresentModeKHR PresentMode, bool Validation, int StressSprites, int Stack, int Zoom, bool StockImGuiPlatform, bool Splash)
{
    public static ClientOptions Parse(ReadOnlySpan<string> args)
    {
        var smokeFrames = 0;
        var smokeResize = false;
        var stress = 0;
        var zoom = 0;
        var stack = 1;
        var stockPlatform = false;
        var splash = true;
        var presentMode = VkPresentModeKHR.FifoKHR;
#if DEBUG
        var validation = true;
#else
        var validation = false;
#endif

        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--smoke-frames" when i + 1 < args.Length:
                    smokeFrames = int.Parse(args[++i], CultureInfo.InvariantCulture);
                    break;
                case "--smoke-resize":
                    smokeResize = true;
                    break;
                case "--present" when i + 1 < args.Length:
                    presentMode = args[++i] switch
                    {
                        "fifo" => VkPresentModeKHR.FifoKHR,
                        "immediate" => VkPresentModeKHR.ImmediateKHR,
                        "mailbox" => VkPresentModeKHR.MailboxKHR,
                        var other => throw new ArgumentException($"Unknown present mode '{other}'", nameof(args)),
                    };
                    break;
                case "--stress" when i + 1 < args.Length:
                    stress = int.Parse(args[++i], CultureInfo.InvariantCulture);
                    break;
                case "--stack" when i + 1 < args.Length:
                    stack = Math.Max(1, int.Parse(args[++i], CultureInfo.InvariantCulture));
                    break;
                case "--zoom" when i + 1 < args.Length:
                    zoom = int.Parse(args[++i], CultureInfo.InvariantCulture);
                    break;
                case "--stock-imgui-platform":
                    stockPlatform = true;
                    break;
                case "--no-splash":
                    splash = false;
                    break;
                case "--validation":
                    validation = true;
                    break;
                case "--no-validation":
                    validation = false;
                    break;
                default:
                    throw new ArgumentException($"Unknown argument '{args[i]}'", nameof(args));
            }
        }

        return new ClientOptions(smokeFrames, smokeResize, presentMode, validation, stress, stack, zoom, stockPlatform, splash);
    }
}
