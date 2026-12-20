using System.Globalization;

namespace Sample.Character;

/// <summary>
/// The sample's command line (host flags such as --smoke-frames, --validation or --capture go to HostOptions first):
/// --stress N (no culling, about N floor sprites in the world), --stack S (stress: S overlapping floor sprites per tile,
/// so most of them are on screen), --fly (camera flies diagonally, to exercise chunk streaming),
/// --entities N (wandering NPCs, default 24), --start-tile X,Y (where the player and camera start, default 16,16), --spread T (wanderers spawn within T tiles of the start, default grows with the count; small values make a dense crowd), --entity-sprites (draw entities as 2D sprites instead of 3D models), --town (demo town of houses 1 to 4 storeys high, starts south of it), --keep-chunks (never evict chunks: keeps far entities simulating, for load tests),
/// --hour H (start time of day, default 9), --day-seconds S (real seconds per day, default 600, 0 freezes time; hold T to run time fast),
/// --edits N (N random tile edits per frame near the camera, to exercise chunk mesh rebuilds), --seed S (terrain seed), --zoom Z,
/// --scenario NAME (a fixed viewpoint of ViewScenarios in the demo town: no NPCs, no splash, zoom 2, frozen hour, fixed 1/120 s frame step),
/// --walk (the player walks a scripted loop: up, right, down, left on screen, 1.5 s each, for smoke runs of the visibility and camera features),
/// --tour (the scripted walk-through of the demo town, see DemoTown.Tour: fixed 1/120 s frame step, zoom 2, no NPCs, quits at the end and prints
/// camera metrics), --builder (god mode over flat grass: build with the editor, no player; see BuilderGame), --map PATH (the builder's map file,
/// default maps/builder.ipxmap), --menu (start menu: player or builder; see MenuGame; without --builder the character walks that map on flat grass instead of the generated world).
/// </summary>
internal sealed record SampleOptions(int StressSprites, int Stack, int Zoom, bool Fly, int EditsPerFrame, uint Seed, int Entities, bool KeepChunks, bool Town, bool EntitySprites, int Spread, int StartX, int StartY, float Hour, float DaySeconds,
    string? Scenario = null, bool Walk = false, bool Tour = false, bool Builder = false, string? Map = null, bool Menu = false)
{
    /// <summary>
    /// Automation runs (--tour, --scenario) are hermetic: they read no live keyboard or mouse and stream chunks without a
    /// wall-clock budget, so their output does not depend on what happens on the desktop or how fast the machine is.
    /// They also skip the splash and step a fixed 1/120 s per frame (set on the host options by Program).
    /// </summary>
    public bool Automation => Tour || Scenario is not null;

    public static SampleOptions Parse(IReadOnlyList<string> args)
    {
        var stress = 0;
        var zoom = 0;
        var stack = 1;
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
        string? scenario = null;
        var walk = false;
        var tour = false;
        var builder = false;
        string? map = null;
        var menu = false;

        for (var i = 0; i < args.Count; i++)
        {
            switch (args[i])
            {
                case "--stress" when i + 1 < args.Count:
                    stress = int.Parse(args[++i], CultureInfo.InvariantCulture);
                    break;
                case "--stack" when i + 1 < args.Count:
                    stack = Math.Max(1, int.Parse(args[++i], CultureInfo.InvariantCulture));
                    break;
                case "--zoom" when i + 1 < args.Count:
                    zoom = int.Parse(args[++i], CultureInfo.InvariantCulture);
                    break;
                case "--fly":
                    fly = true;
                    break;
                case "--edits" when i + 1 < args.Count:
                    edits = Math.Max(0, int.Parse(args[++i], CultureInfo.InvariantCulture));
                    break;
                case "--entities" when i + 1 < args.Count:
                    entities = Math.Max(0, int.Parse(args[++i], CultureInfo.InvariantCulture));
                    break;
                case "--start-tile" when i + 1 < args.Count:
                    var parts = args[++i].Split(',');
                    startX = int.Parse(parts[0], CultureInfo.InvariantCulture);
                    startY = int.Parse(parts[1], CultureInfo.InvariantCulture);
                    break;
                case "--spread" when i + 1 < args.Count:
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
                case "--seed" when i + 1 < args.Count:
                    seed = uint.Parse(args[++i], CultureInfo.InvariantCulture);
                    break;
                case "--hour" when i + 1 < args.Count:
                    hour = float.Parse(args[++i], CultureInfo.InvariantCulture);
                    break;
                case "--day-seconds" when i + 1 < args.Count:
                    daySeconds = float.Parse(args[++i], CultureInfo.InvariantCulture);
                    break;
                case "--scenario" when i + 1 < args.Count:
                    scenario = args[++i];
                    break;
                case "--walk":
                    walk = true;
                    break;
                case "--tour":
                    tour = true;
                    break;
                case "--builder":
                    builder = true;
                    break;
                case "--map" when i + 1 < args.Count:
                    map = args[++i];
                    break;
                case "--menu":
                    menu = true;
                    break;
                default:
                    throw new ArgumentException($"Unknown argument '{args[i]}'", nameof(args));
            }
        }

        if (builder && (tour || scenario is not null || stress > 0))
            throw new ArgumentException("--builder does not combine with --tour, --scenario or --stress", nameof(args));
        if (map is not null && (tour || scenario is not null || stress > 0 || town))
            throw new ArgumentException("--map does not combine with --tour, --scenario, --stress or --town", nameof(args));

        if (menu && (builder || town || map is not null || tour || scenario is not null || stress > 0))
            throw new ArgumentException("--menu picks the mode itself: it does not combine with --builder, --town, --map, --tour, --scenario or --stress", nameof(args));

        if (scenario is not null)
        {
            var view = ViewScenarios.Get(scenario);
            (town, entities, startX, startY, hour, daySeconds) = (true, 0, view.X, view.Y, view.Hour, 0f);
            if (zoom == 0)
                zoom = 2;
        }

        if (tour)
        {
            (town, entities, startX, startY, hour, daySeconds) = (true, 0, DemoTown.TOUR_START_X, DemoTown.TOUR_START_Y, 12f, 0f);
            if (zoom == 0)
                zoom = 2;
        }

        return new SampleOptions(stress, stack, zoom, fly, edits, seed, entities, keepChunks, town, entitySprites, spread, startX, startY, hour, daySeconds,
            scenario, walk, tour, builder, map, menu);
    }
}
