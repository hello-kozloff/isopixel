using System.Globalization;
using Brutal.VulkanApi;

namespace Sample.Character;

/// <summary>
/// Command line: --smoke-frames N, --smoke-resize, --present fifo|immediate, --validation, --no-validation,
/// --stress N (no culling, about N floor sprites in the world), --stack S (stress: S overlapping floor sprites per tile,
/// so most of them are on screen), --fly (camera flies diagonally, to exercise chunk streaming),
/// --entities N (wandering NPCs, default 24), --start-tile X,Y (where the player and camera start, default 16,16), --spread T (wanderers spawn within T tiles of the start, default grows with the count; small values make a dense crowd), --entity-sprites (draw entities as 2D sprites instead of 3D models), --town (demo town of houses 1 to 4 storeys high, starts south of it), --keep-chunks (never evict chunks: keeps far entities simulating, for load tests),
/// --hour H (start time of day, default 9), --day-seconds S (real seconds per day, default 600, 0 freezes time; hold T to run time fast),
/// --edits N (N random tile edits per frame near the camera, to exercise chunk mesh rebuilds), --seed S (terrain seed), --zoom Z, --no-splash, --stock-imgui-platform (use Brutal's GlfwBackend.NewFrame, for comparison),
/// --scenario NAME (a fixed viewpoint of Isopixel.World.ViewScenarios in the demo town: no NPCs, no splash, zoom 2, frozen hour, fixed 1/120 s frame step),
/// --capture PATH (write the scene of frame --capture-frame N, default 120, as PNG without the UI, print occlusion metrics, then quit),
/// --walk (the player walks a scripted loop: up, right, down, left on screen, 1.5 s each, for smoke runs of the visibility and camera features),
/// --tour (the scripted walk-through of the demo town, see DemoTown.Tour: fixed 1/120 s frame step, zoom 2, no NPCs, quits at the end and prints
/// camera metrics), --capture-dir DIR with --capture-every N (write every Nth frame of the run as DIR/frame_NNNNN.png without the UI).
/// </summary>
internal sealed record ClientOptions(int SmokeFrames, bool SmokeResize, VkPresentModeKHR PresentMode, bool Validation, int StressSprites, int Stack, int Zoom, bool StockImGuiPlatform, bool Splash, bool Fly, int EditsPerFrame, uint Seed, int Entities, bool KeepChunks, bool Town, bool EntitySprites, int Spread, int StartX, int StartY, float Hour, float DaySeconds,
    string? Scenario = null, string? CapturePath = null, int CaptureFrame = 120, bool Walk = false, bool Tour = false, string? CaptureDir = null, int CaptureEvery = 0)
{
    /// <summary>
    /// Automation runs (--tour, --scenario) are hermetic: they read no live keyboard or mouse and stream chunks without a
    /// wall-clock budget, so their output does not depend on what happens on the desktop or how fast the machine is.
    /// </summary>
    public bool Automation => Tour || Scenario is not null;

    public static ClientOptions Parse(ReadOnlySpan<string> args)
    {
        var smokeFrames = 0;
        var smokeResize = false;
        var stress = 0;
        var zoom = 0;
        var stack = 1;
        var stockPlatform = false;
        var splash = true;
        var fly = false;
        var edits = 0;
        uint seed = 1;
        var entities = 24;
        var keepChunks = false;
        var town = false;
        var entitySprites = false;
        var spread = 0;
        var startX = 16;
        var startY = 16;
        var hour = 9f;
        var daySeconds = 600f;
        var presentMode = VkPresentModeKHR.FifoKHR;
        string? scenario = null;
        string? capturePath = null;
        var captureFrame = 120;
        var walk = false;
        var tour = false;
        string? captureDir = null;
        var captureEvery = 0;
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
                case "--fly":
                    fly = true;
                    break;
                case "--edits" when i + 1 < args.Length:
                    edits = Math.Max(0, int.Parse(args[++i], CultureInfo.InvariantCulture));
                    break;
                case "--entities" when i + 1 < args.Length:
                    entities = Math.Max(0, int.Parse(args[++i], CultureInfo.InvariantCulture));
                    break;
                case "--start-tile" when i + 1 < args.Length:
                    var parts = args[++i].Split(',');
                    startX = int.Parse(parts[0], CultureInfo.InvariantCulture);
                    startY = int.Parse(parts[1], CultureInfo.InvariantCulture);
                    break;
                case "--spread" when i + 1 < args.Length:
                    spread = Math.Max(1, int.Parse(args[++i], CultureInfo.InvariantCulture));
                    break;
                case "--entity-sprites":
                    entitySprites = true;
                    break;
                case "--town":
                    town = true;
                    break;
                case "--keep-chunks":
                    keepChunks = true;
                    break;
                case "--seed" when i + 1 < args.Length:
                    seed = uint.Parse(args[++i], CultureInfo.InvariantCulture);
                    break;
                case "--hour" when i + 1 < args.Length:
                    hour = float.Parse(args[++i], CultureInfo.InvariantCulture);
                    break;
                case "--day-seconds" when i + 1 < args.Length:
                    daySeconds = float.Parse(args[++i], CultureInfo.InvariantCulture);
                    break;
                case "--scenario" when i + 1 < args.Length:
                    scenario = args[++i];
                    break;
                case "--capture" when i + 1 < args.Length:
                    capturePath = args[++i];
                    break;
                case "--capture-frame" when i + 1 < args.Length:
                    captureFrame = Math.Max(1, int.Parse(args[++i], CultureInfo.InvariantCulture));
                    break;
                case "--walk":
                    walk = true;
                    break;
                case "--tour":
                    tour = true;
                    break;
                case "--capture-dir" when i + 1 < args.Length:
                    captureDir = args[++i];
                    break;
                case "--capture-every" when i + 1 < args.Length:
                    captureEvery = Math.Max(1, int.Parse(args[++i], CultureInfo.InvariantCulture));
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

        if (scenario is not null)
        {
            var view = Isopixel.World.ViewScenarios.Get(scenario);
            (town, entities, splash, startX, startY, hour, daySeconds) = (true, 0, false, view.X, view.Y, view.Hour, 0f);
            if (zoom == 0)
                zoom = 2;
        }

        if (tour)
        {
            (town, entities, splash, startX, startY, hour, daySeconds) = (true, 0, false, Isopixel.World.DemoTown.TOUR_START_X, Isopixel.World.DemoTown.TOUR_START_Y, 12f, 0f);
            if (zoom == 0)
                zoom = 2;
        }

        if (captureDir is not null && captureEvery == 0)
            captureEvery = 30;

        return new ClientOptions(smokeFrames, smokeResize, presentMode, validation, stress, stack, zoom, stockPlatform, splash, fly, edits, seed, entities, keepChunks, town, entitySprites, spread, startX, startY, hour, daySeconds,
            scenario, capturePath, captureFrame, walk, tour, captureDir, captureEvery);
    }
}
