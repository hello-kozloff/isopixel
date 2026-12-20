using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Brutal.ImGuiApi;
using Brutal.Numerics;
using Isopixel.Core;
using Isopixel.Core.Diagnostics;
using Isopixel.Core.Imaging;
using Isopixel.Core.Iso;
using Isopixel.Render;
using Isopixel.Runtime.Input;
using Isopixel.Sim;
using Isopixel.World;

namespace Isopixel.Runtime.Probe;

/// <summary>
/// The host's probe commands (ADR 0012, docs/engine/runtime/probe.md): introspection (help, info, stats, profile, log, inspect), control (pause, step,
/// time scale, input, mouse, camera, window, quit), capture (screenshot) and the engine's world and entity state. All run on the main thread.
/// </summary>
internal static class HostCommands
{
    public static void Register(ProbeHost probe, GameContext host)
    {
        var r = probe.Registry;
        var clock = probe.Clock;

        r.Command("help", "Lists the commands with their arguments (host ones first, then the game's).", "grep?: text in name or summary", a =>
        {
            var grep = a.GetString("grep", null);
            return r.Commands
                .Where(c => grep is null || c.Name.Contains(grep, StringComparison.OrdinalIgnoreCase) || c.Summary.Contains(grep, StringComparison.OrdinalIgnoreCase))
                .OrderBy(c => c.Owner == "host" ? 0 : 1).ThenBy(c => c.Name, StringComparer.Ordinal)
                .Select(c => new { name = c.Name, owner = c.Owner, summary = c.Summary, args = c.Args })
                .ToArray();
        });

        r.Command("ping", "Answers with the frame number: the game is up and its loop runs.", "", _ => new { pong = true, frame = host.Frames, paused = clock.Paused });

        r.Command("info", "The run: process, frame, clock, window, GPU, validation counts, host options, exposed roots, what the game registered.", "", _ => new
        {
            title = host.Options.Title,
            pid = Environment.ProcessId,
            frame = host.Frames,
            uptimeSeconds = Math.Round(Stopwatch.GetElapsedTime(probe.StartTimestamp).TotalSeconds, 1),
            paused = clock.Paused,
            timeScale = clock.TimeScale,
            window = new { size = Vec(host.Window.Size), framebuffer = Vec(host.Window.FramebufferSize), contentScale = host.Window.ContentScale.X, focused = host.Window.IsFocused, iconified = host.Window.IsIconified },
            gpu = host.Vulkan.Gpu,
            validation = new { enabled = host.Vulkan.ValidationEnabled, errors = VulkanContext.ValidationErrorCount, warnings = VulkanContext.ValidationWarningCount },
            options = ProbeInspector.Render(host.Options, 2, false),
            roots = probe.Inspector.Roots(),
            world = r.World is not null,
            simulation = r.Simulation is not null,
            tiles = r.Tiles?.Count,
            probe = new { port = probe.Server.Port, connections = probe.Server.Connections, heldInputs = probe.Keys?.HeldCount ?? 0 },
        });

        r.Command("stats", "Frame timings (avg, p99, max, last over the last 240 frames), sprites, allocations, GC, world and simulation numbers.", "history?: true adds the period and CPU series (oldest first)", a =>
        {
            var s = host.FrameStats;
            var w = host.WorldStats;
            var result = new JsonObject
            {
                ["frame"] = host.Frames,
                ["periodMs"] = Summary(s.PeriodMs),
                ["fps"] = s.PeriodMs.Average() > 0 ? Math.Round(1000.0 / s.PeriodMs.Average(), 1) : 0,
                ["cpuWorkMs"] = Summary(s.CpuWorkMs),
                ["sceneMs"] = Summary(s.SceneMs),
                ["uiMs"] = Summary(s.UiMs),
                ["platformMs"] = Summary(s.PlatformMs),
                ["recordMs"] = Summary(s.RecordMs),
                ["submitMs"] = Summary(s.SubmitMs),
                ["fenceWaitMs"] = Summary(s.FenceWaitMs),
                ["acquireMs"] = Summary(s.AcquireMs),
                ["presentMs"] = Summary(s.PresentMs),
                ["sprites"] = new JsonObject { ["drawn"] = s.SpritesDrawn, ["total"] = s.SpritesTotal, ["dropped"] = host.Renderer.Sprites.Dropped, ["capacity"] = host.Renderer.Sprites.Capacity },
                ["allocations"] = new JsonObject { ["lastFrameBytes"] = s.LastFrameAllocatedBytes, ["steadyBytes"] = s.SteadyAllocatedBytes, ["steadyFrames"] = s.SteadyFrames, ["steadyFramesAllocating"] = s.SteadyFramesWithAllocations, ["firstAllocatingFrames"] = new JsonArray([.. s.AllocatingFrames.Select(f => (JsonNode)f)]) },
                ["gc"] = new JsonObject { ["gen0"] = GC.CollectionCount(0), ["gen1"] = GC.CollectionCount(1), ["gen2"] = GC.CollectionCount(2), ["heapBytes"] = GC.GetTotalMemory(false) },
                ["world"] = new JsonObject
                {
                    ["loadedChunks"] = w.LoadedChunks,
                    ["generatedChunks"] = w.GeneratedChunks,
                    ["evictedChunks"] = w.EvictedChunks,
                    ["meshes"] = w.MeshCount,
                    ["meshBytes"] = w.MeshBytes,
                    ["rebuildsThisFrame"] = w.RebuildsThisFrame,
                    ["totalRebuilds"] = w.TotalRebuilds,
                    ["edits"] = w.Edits,
                    ["entities"] = w.Entities,
                    ["ticksThisFrame"] = w.TicksThisFrame,
                    ["tickMs"] = Summary(w.TickMs),
                    ["collectMs"] = Summary(w.CollectMs),
                    ["visibilityMs"] = Summary(w.VisibilityMs),
                    ["visionMs"] = Summary(w.VisionMs),
                    ["sightMs"] = Summary(w.SightMs),
                    ["generateMs"] = Summary(w.GenerateMs),
                    ["hour"] = Math.Round(w.Hour, 2),
                    ["viewLevel"] = w.ViewLevel,
                    ["follow"] = w.Follow,
                    ["hover"] = new JsonArray(w.HoverX, w.HoverY),
                },
            };
            if (a.GetBool("history", false))
            {
                result["periodHistory"] = Series(s.PeriodMs);
                result["cpuHistory"] = Series(s.CpuWorkMs);
            }

            return result;
        });

        r.Command("profile", "Records the next N frames and replies with percentiles, the worst frames, allocations and GC counts over them.", "frames?: default 120", a =>
        {
            var frames = Math.Clamp(a.GetInt("frames", 120), 1, 100_000);
            var s = host.FrameStats;
            var samples = new List<(int Frame, float Period, float Cpu, float Scene, float Ui, float Record, float Submit, long Bytes, int Sprites)>(frames);
            var seen = host.Frames;
            var gc0 = (GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2));
            return ProbePending.Until(() =>
            {
                if (host.Frames > seen)
                {
                    seen = host.Frames;
                    samples.Add((seen, s.PeriodMs.Last, s.CpuWorkMs.Last, s.SceneMs.Last, s.UiMs.Last, s.RecordMs.Last, s.SubmitMs.Last, s.LastFrameAllocatedBytes, s.SpritesDrawn));
                }

                if (samples.Count < frames)
                    return (false, null);
                return (true, new
                {
                    frames = samples.Count,
                    from = samples[0].Frame,
                    to = samples[^1].Frame,
                    periodMs = Percentiles(samples.Select(x => x.Period)),
                    cpuWorkMs = Percentiles(samples.Select(x => x.Cpu)),
                    sceneMs = Percentiles(samples.Select(x => x.Scene)),
                    uiMs = Percentiles(samples.Select(x => x.Ui)),
                    recordMs = Percentiles(samples.Select(x => x.Record)),
                    submitMs = Percentiles(samples.Select(x => x.Submit)),
                    spritesAvg = Math.Round(samples.Average(x => x.Sprites), 1),
                    allocatedBytes = samples.Sum(x => x.Bytes),
                    framesAllocating = samples.Count(x => x.Bytes > 0),
                    gc = new { gen0 = GC.CollectionCount(0) - gc0.Item1, gen1 = GC.CollectionCount(1) - gc0.Item2, gen2 = GC.CollectionCount(2) - gc0.Item3 },
                    worst = samples.OrderByDescending(x => x.Period).Take(5).Select(x => new { frame = x.Frame, periodMs = Round(x.Period), cpuMs = Round(x.Cpu), sceneMs = Round(x.Scene), bytes = x.Bytes }).ToArray(),
                });
            });
        });

        r.Command("screenshot", "Captures the next frame as PNG: the scene only, or with the ImGui overlay. Replies with the file path.", "path?: output .png (default a temp file), ui?: include the overlay (default false), maxWidth?: shrink by an integer factor to at most this width", a =>
        {
            var overlay = a.GetBool("ui", false);
            var maxWidth = a.GetInt("maxWidth", 0);
            var path = a.GetString("path", null) ?? Path.Combine(Path.GetTempPath(), "isopixel-probe", string.Create(CultureInfo.InvariantCulture, $"shot-{Environment.ProcessId}-{host.Frames:D6}.png"));
            if (overlay)
                host.Renderer.RequestOverlayCapture();
            else
                host.Renderer.RequestCapture();
            return ProbePending.Until(() =>
            {
                if (host.Renderer.TakeCapture() is not { } image)
                {
                    if (overlay)
                        host.Renderer.RequestOverlayCapture();
                    else
                        host.Renderer.RequestCapture();
                    return (false, null);
                }

                var full = (image.Width, image.Height);
                if (maxWidth > 0 && image.Width > maxWidth)
                    image = Shrink(image, (image.Width + maxWidth - 1) / maxWidth);
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
                File.WriteAllBytes(path, PngWriter.Encode(image));
                return (true, new { path = Path.GetFullPath(path), width = image.Width, height = image.Height, framebuffer = new[] { full.Width, full.Height }, ui = overlay, frame = host.Frames });
            });
        });

        r.Command("pause", "Freezes game time: frames keep rendering, the game gets a zero time step (input still reads).", "", _ =>
        {
            clock.Paused = true;
            return Clock(clock, host);
        });
        r.Command("resume", "Lets game time run again.", "", _ =>
        {
            clock.Paused = false;
            return Clock(clock, host);
        });
        r.Command("step", "Pauses and advances N frames of a fixed time step; replies after they ran.", "frames?: default 1, dt?: seconds per frame (default 1/120)", a =>
        {
            var frames = Math.Clamp(a.GetInt("frames", 1), 1, 100_000);
            clock.Step(frames, Math.Clamp(a.GetFloat("dt", 1f / 120f), 0f, 1f));
            var target = host.Frames + frames;
            return ProbePending.When(() => clock.StepFrames == 0 && host.Frames >= target, () => Clock(clock, host));
        });
        r.Command("timescale", "Multiplies the frame time the game sees (0.25 slow motion, 4 fast forward).", "value: scale, 0..16", a =>
        {
            clock.TimeScale = Math.Clamp(a.GetFloat("value"), 0f, 16f);
            return Clock(clock, host);
        });
        r.Command("wait", "Replies after N more frames have finished (lets input, steps or the simulation take effect).", "frames?: default 1", a =>
        {
            var target = host.Frames + Math.Clamp(a.GetInt("frames", 1), 1, 1_000_000);
            return ProbePending.When(() => host.Frames >= target, () => new { frame = host.Frames });
        });

        RegisterInput(probe, host);
        RegisterCamera(r, host);
        RegisterWorld(r, host);
        RegisterEntities(r);

        r.Command("log", "The last lines the game printed (stdout, stderr, logger, validation), numbered; pass since to read only new ones.", "since?: first sequence number, lines?: at most (default 100), grep?: substring filter", a =>
        {
            var lines = probe.Log.Read(a.GetInt("since", 0), Math.Clamp(a.GetInt("lines", 100), 1, 4000), a.GetString("grep", null));
            return new { next = probe.Log.Next, lines = lines.Select(l => new { seq = l.Seq, stream = l.Stream, text = l.Text }).ToArray() };
        });

        r.Command("inspect", "Reads any exposed object by path (reflection): 'camera', 'store.X[0]', 'game._driver'. No path lists the roots.", "path?: root.member[index]..., depth?: default 1, all?: include private members, offset?/count?: window of a collection", a =>
            probe.Inspector.Get(a.GetString("path", null) ?? "", Math.Clamp(a.GetInt("depth", 1), 0, 6), a.GetBool("all", false), Math.Max(0, a.GetInt("offset", 0)), Math.Clamp(a.GetInt("count", 32), 0, 256)));
        r.Command("set", "Assigns a property, field or element by path (structs are written back into their parents).", "path, value: JSON value, all?: allow private members and readonly fields", a =>
            probe.Inspector.Set(a.GetString("path"), a.Raw("value") ?? JsonDocument.Parse("null").RootElement, a.GetBool("all", false)));
        r.Command("invoke", "Invokes a method by path with JSON arguments: 'camera.SetZoom' [3], 'editor.Undo'.", "path, args?: array of JSON values, all?: allow private methods", a =>
            probe.Inspector.Call(a.GetString("path"), a.Raw("args") ?? default, a.GetBool("all", false)));

        r.Command("window", "Reads or changes the window: size in points, focus.", "width?, height?, focus?: true raises the window", a =>
        {
            var window = host.Window;
            if (a.Has("width") || a.Has("height"))
                window.Size = new int2(a.GetInt("width", window.Size.X), a.GetInt("height", window.Size.Y));
            if (a.GetBool("focus", false))
                window.Focus();
            return new { size = Vec(window.Size), framebuffer = Vec(window.FramebufferSize), contentScale = window.ContentScale.X, focused = window.IsFocused };
        });

        r.Command("quit", "Closes the window after this frame; the game writes its report and exits.", "", _ =>
        {
            host.Close();
            return new { closing = true, frame = host.Frames };
        });
    }

    private static void RegisterInput(ProbeHost probe, GameContext host)
    {
        var r = probe.Registry;
        var input = host.Input;
        r.Command("input.actions", "Every bound input action: kind, directions and inputs; whether the game reads it.", "", _ =>
            input.Bindings().Select(b => new
            {
                name = b.Binding.Name,
                kind = b.Binding.Kind.ToString(),
                read = b.Registered,
                inputs = b.Binding.Kind switch
                {
                    InputActionKind.Button => (object)b.Binding.Codes[0].Select(InputBindings.NameOf).ToArray(),
                    InputActionKind.Axis1 => new { prev = b.Binding.Codes[0].Select(InputBindings.NameOf), next = b.Binding.Codes[1].Select(InputBindings.NameOf) },
                    _ => new { up = b.Binding.Codes[0].Select(InputBindings.NameOf), down = b.Binding.Codes[1].Select(InputBindings.NameOf), left = b.Binding.Codes[2].Select(InputBindings.NameOf), right = b.Binding.Codes[3].Select(InputBindings.NameOf) },
                },
            }).ToArray());
        r.Command("press", "Holds an action (or a raw key or mouse button) for N frames: a tap by default. Automation runs ignore injected input.", "action: name (dir: up/down/left/right or prev/next for axes) or key: GLFW key name / MouseLeft, frames?: default 1", a =>
        {
            var code = ResolveCode(input, a);
            Keys(probe).Hold(code, Math.Clamp(a.GetInt("frames", 1), 1, 1_000_000));
            return Held(probe);
        });
        r.Command("hold", "Holds an action or key down until 'release'.", "action (+ dir) or key", a =>
        {
            Keys(probe).Hold(ResolveCode(input, a), -1);
            return Held(probe);
        });
        r.Command("release", "Releases a held action or key, or everything.", "action (+ dir) or key, or all: true", a =>
        {
            if (a.GetBool("all", false))
                Keys(probe).ReleaseAll();
            else
                Keys(probe).Release(ResolveCode(input, a));
            return Held(probe);
        });
        r.Command("mouse", "Moves the virtual mouse (ImGui's mouse position, which the game reads) until the real mouse moves.", "x, y, space?: window (points, default) or device (framebuffer pixels)", a =>
        {
            var scale = host.Window.ContentScale.X;
            var device = string.Equals(a.GetString("space", "window"), "device", StringComparison.Ordinal);
            var x = a.GetFloat("x");
            var y = a.GetFloat("y");
            var (px, py) = device ? (x / scale, y / scale) : (x, y);
            ImGui.GetIO().AddMousePosEvent(px, py);
            return new { window = new[] { px, py }, device = new[] { px * scale, py * scale }, tile = Pick(host, px * scale, py * scale, 0) };
        });
    }

    private static void RegisterCamera(ProbeRegistry r, GameContext host)
    {
        r.Expose("camera", host.Camera);
        r.Expose("frameStats", host.FrameStats);
        r.Expose("worldStats", host.WorldStats);
        r.Expose("renderer", host.Renderer);
        r.Expose("input", host.Input);
        r.Expose("options", host.Options);

        r.Command("camera", "The camera: centre (art pixels), zoom, follow anchor, the tile at the centre and the visible tile corners on level 0.", "", _ => Camera(host));
        r.Command("camera.set", "Moves the camera to art pixels (x, y) or a tile (tileX, tileY, level), sets the zoom (1, 2, 3, 4, 6, 8). A game that follows a player moves it back.", "x?, y? or tileX?, tileY?, level?; zoom?", a =>
        {
            var camera = host.Camera;
            if (a.Has("tileX") || a.Has("tileY"))
            {
                var (sx, sy) = IsoProjection.ToScreen(a.GetFloat("tileX") + 0.5f, a.GetFloat("tileY") + 0.5f, a.GetFloat("level", 0f));
                (camera.CenterX, camera.CenterY) = (sx, sy);
            }

            if (a.Has("x"))
                camera.CenterX = a.GetFloat("x");
            if (a.Has("y"))
                camera.CenterY = a.GetFloat("y");
            if (a.Has("zoom"))
            {
                var zoom = a.GetInt("zoom");
                if (!IsoCamera.ZoomSteps.Contains(zoom))
                    throw new ProbeException($"zoom {zoom} is not a step (1, 2, 3, 4, 6, 8)");
                camera.SetZoom(zoom);
            }

            return Camera(host);
        });
        r.Command("pick", "The world tile under a screen point (and what stands there on every level).", "x, y, space?: window (points, default) or device, level?: plane height (default 0)", a =>
        {
            var scale = host.Window.ContentScale.X;
            var device = string.Equals(a.GetString("space", "window"), "device", StringComparison.Ordinal);
            var x = a.GetFloat("x") * (device ? 1f : scale);
            var y = a.GetFloat("y") * (device ? 1f : scale);
            var tile = Pick(host, x, y, a.GetInt("level", 0));
            return r.World is null ? tile : new { tile, cell = Cell(r, host, tile[0], tile[1]) };
        });
    }

    private static void RegisterWorld(ProbeRegistry r, GameContext host)
    {
        r.Command("world.tile", "One cell: tiles and walls on every level (id, name), lights, its chunk.", "x, y", a => Cell(r, host, a.GetInt("x"), a.GetInt("y")));
        r.Command("world.set", "Places a tile (or a wall on the north or west edge); tile 0 or \"empty\" clears.", "x, y, level?: default 0, tile: name or id, edge?: north|west", a =>
        {
            var world = World(r);
            var (x, y, level) = (a.GetInt("x"), a.GetInt("y"), a.GetInt("level", 0));
            var tile = TileId(r, a);
            var edge = a.GetString("edge", null);
            var changed = edge is null
                ? world.SetTile(x, y, level, tile)
                : world.SetWall(x, y, level, ParseEdge(edge), tile);
            if (changed)
                host.WorldStats.Edits++;
            return new { changed, cell = Cell(r, host, x, y) };
        });
        r.Command("world.region", "A rectangle of one level as text rows, one character per cell, with a legend; walls listed apart.", "x, y, w?, h?: default 32 (max 128), level?: default 0, or top: true for the highest tile of each cell; walls?: list walls", a =>
        {
            var world = World(r);
            var (x0, y0) = (a.GetInt("x"), a.GetInt("y"));
            var (w, h) = (Math.Clamp(a.GetInt("w", 32), 1, 128), Math.Clamp(a.GetInt("h", 32), 1, 128));
            var top = a.GetBool("top", false);
            var level = a.GetInt("level", 0);
            const string glyphs = "#ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789@$%&*+=?!~^";
            var legend = new Dictionary<ushort, char>();
            var rows = new string[h];
            var line = new StringBuilder(w);
            for (var dy = 0; dy < h; dy++)
            {
                line.Clear();
                for (var dx = 0; dx < w; dx++)
                {
                    var (x, y) = (x0 + dx, y0 + dy);
                    if (!world.IsLoaded(x, y))
                    {
                        line.Append(' ');
                        continue;
                    }

                    var id = TileRegistry.EMPTY;
                    if (top)
                    {
                        for (var l = Chunk.LEVELS - 1; l >= 0 && id == TileRegistry.EMPTY; l--)
                            id = world.GetTile(x, y, l);
                    }
                    else
                    {
                        id = world.GetTile(x, y, level);
                    }

                    if (id == TileRegistry.EMPTY)
                    {
                        line.Append('.');
                        continue;
                    }

                    if (!legend.TryGetValue(id, out var glyph))
                    {
                        glyph = legend.Count < glyphs.Length ? glyphs[legend.Count] : '?';
                        legend[id] = glyph;
                    }

                    line.Append(glyph);
                }

                rows[dy] = line.ToString();
            }

            var walls = new List<object>();
            if (a.GetBool("walls", false))
            {
                for (var l = top ? 0 : level; l <= (top ? Chunk.LEVELS - 1 : level); l++)
                {
                    for (var dy = 0; dy < h && walls.Count < 1000; dy++)
                    {
                        for (var dx = 0; dx < w; dx++)
                        {
                            foreach (var edge in (ReadOnlySpan<WallEdge>)[WallEdge.North, WallEdge.West])
                            {
                                var wall = world.GetWall(x0 + dx, y0 + dy, l, edge);
                                if (wall != TileRegistry.EMPTY)
                                    walls.Add(new { x = x0 + dx, y = y0 + dy, level = l, edge = edge.ToString().ToLowerInvariant(), wall = TileName(r, wall) });
                            }
                        }
                    }
                }
            }

            return new
            {
                origin = new[] { x0, y0 },
                size = new[] { w, h },
                level = top ? "top" : level.ToString(CultureInfo.InvariantCulture),
                key = "row = y (from origin), column = x; '.' empty, ' ' chunk not loaded",
                rows,
                legend = legend.ToDictionary(p => p.Value.ToString(), p => TileName(r, p.Key)),
                walls,
            };
        });
        r.Command("world.chunks", "Loaded chunks: coordinates, modified, highest level, version.", "limit?: default 256", a =>
        {
            var world = World(r);
            return new
            {
                count = world.ChunkCount,
                pooled = world.PooledCount,
                chunkSize = Chunk.SIZE,
                chunks = world.Chunks.OrderBy(c => c.Coord.Y).ThenBy(c => c.Coord.X).Take(Math.Clamp(a.GetInt("limit", 256), 0, 4096))
                    .Select(c => new { x = c.Coord.X, y = c.Coord.Y, modified = c.Modified, highestLevel = c.HighestLevel, version = c.Version, lights = c.Lights?.Count ?? 0 }).ToArray(),
            };
        });
        r.Command("tiles", "The tile definitions: id, name, shape, solid, walk, cost.", "grep?: text in the name", a =>
        {
            var tiles = r.Tiles ?? throw new ProbeException("the game registered no tile registry (Probe.UseTiles)");
            var grep = a.GetString("grep", null);
            var list = new List<object>();
            for (ushort id = 1; id <= tiles.Count; id++)
            {
                if (tiles.IsDefined(id) && (grep is null || tiles[id].Name.Contains(grep, StringComparison.OrdinalIgnoreCase)))
                {
                    var t = tiles[id];
                    list.Add(new { id, name = t.Name, shape = t.Shape.ToString(), solid = t.Solid, walk = t.Walk, transparent = t.Transparent, layer = t.Layer, cost = t.Cost });
                }
            }

            return list;
        });
    }

    private static void RegisterEntities(ProbeRegistry r)
    {
        r.Command("entities", "Living entities: id, definition, position, level, facing, speed; optionally near a point or of one definition.", "x?, y?, radius?: filter by distance, def?: definition name, limit?: default 64", a =>
        {
            var sim = Simulation(r);
            var store = sim.Store;
            var near = a.Has("x") && a.Has("y");
            var (x, y, radius) = (a.GetFloat("x", 0f), a.GetFloat("y", 0f), a.GetFloat("radius", 16f));
            var def = a.GetString("def", null);
            var limit = Math.Clamp(a.GetInt("limit", 64), 1, 10_000);
            var list = new List<(float Distance, object Entity)>();
            for (var i = 0; i < store.HighWater; i++)
            {
                if (!store.IsAliveAt(i))
                    continue;
                var name = DefName(sim, store.Def[i]);
                if (def is not null && name != def)
                    continue;
                var distance = MathF.Sqrt((store.X[i] - x) * (store.X[i] - x) + (store.Y[i] - y) * (store.Y[i] - y));
                if (near && distance > radius)
                    continue;
                list.Add((near ? distance : i, Summary(sim, i)));
            }

            return new { count = store.Count, matched = list.Count, entities = list.OrderBy(e => e.Distance).Take(limit).Select(e => e.Entity).ToArray() };
        });
        r.Command("entity", "Every column of one entity (the engine's and the ones modules and the game registered).", "index: slot index", a =>
        {
            var sim = Simulation(r);
            var i = AliveIndex(sim.Store, a.GetInt("index"));
            var columns = new JsonObject();
            foreach (var (name, column) in Columns(sim.Store))
                columns[name] = ProbeInspector.Render(column.GetValue(i), 1, false);
            return new { id = new { index = i, generation = sim.Store.GenerationAt(i) }, def = DefName(sim, sim.Store.Def[i]), columns };
        });
        r.Command("entity.set", "Changes columns of one entity by name (X, Y set the previous position too, so it teleports without a slide).", "index, then column: value pairs, e.g. X: 12.5, Y: 8.5, Level: 0, Speed: 3", a =>
        {
            var sim = Simulation(r);
            var store = sim.Store;
            var i = AliveIndex(store, a.GetInt("index"));
            var columns = Columns(store).ToDictionary(c => c.Name, c => c.Column, StringComparer.OrdinalIgnoreCase);
            var changed = new List<string>();
            foreach (var name in a.Names)
            {
                if (name == "index")
                    continue;
                if (!columns.TryGetValue(name, out var column))
                    throw new ProbeException($"no column '{name}' (columns: {string.Join(", ", columns.Keys)})");
                column.SetValue(ProbeJson.Convert(a.Raw(name)!.Value, column.GetType().GetElementType()!), i);
                changed.Add(name);
            }

            if (changed.Contains("X", StringComparer.OrdinalIgnoreCase))
                store.PrevX[i] = store.X[i];
            if (changed.Contains("Y", StringComparer.OrdinalIgnoreCase))
                store.PrevY[i] = store.Y[i];
            if (changed.Contains("Level", StringComparer.OrdinalIgnoreCase))
                store.PrevHeight[i] = store.Level[i] + store.Lift[i];
            return new { changed, entity = Summary(sim, i) };
        });
        r.Command("entity.spawn", "Spawns an entity of a definition at the free tile nearest to (x, y).", "def: name or id, x, y, level?: default 0, radius?: search radius (default 8)", a =>
        {
            var sim = Simulation(r);
            var (id, name) = a.IdOrName("def");
            ushort def;
            try
            {
                def = name is null ? (ushort)id : sim.Defs.IdOf(name);
            }
            catch (KeyNotFoundException e)
            {
                throw new ProbeException(e.Message);
            }

            var entity = sim.SpawnNear(def, a.GetFloat("x"), a.GetFloat("y"), a.GetInt("level", 0), a.GetInt("radius", 8));
            if (entity.IsNone)
                throw new ProbeException("no free tile within the search radius");
            return Summary(sim, entity.Index);
        });
        r.Command("entity.destroy", "Removes an entity.", "index", a =>
        {
            var sim = Simulation(r);
            var i = AliveIndex(sim.Store, a.GetInt("index"));
            return new { destroyed = sim.Store.Destroy(new EntityId(i, sim.Store.GenerationAt(i))) };
        });
    }

    private static object Summary(EntitySimulation sim, int i)
    {
        var s = sim.Store;
        return new
        {
            index = i,
            generation = s.GenerationAt(i),
            def = DefName(sim, s.Def[i]),
            x = Round(s.X[i]),
            y = Round(s.Y[i]),
            tile = new[] { (int)MathF.Floor(s.X[i]), (int)MathF.Floor(s.Y[i]) },
            level = s.Level[i],
            lift = Round(s.Lift[i]),
            facing = s.Facing[i],
            speed = Round(s.Speed[i]),
            moving = s.MoveX[i] != 0 || s.MoveY[i] != 0,
            running = s.Running[i],
        };
    }

    /// <summary>The engine's per-slot arrays (public array properties as long as the capacity) and the registered columns.</summary>
    private static IEnumerable<(string Name, Array Column)> Columns(EntityStore store)
    {
        foreach (var property in typeof(EntityStore).GetProperties())
        {
            if (property.PropertyType.IsArray && property.GetValue(store) is Array array && array.Length == store.Capacity)
                yield return (property.Name, array);
        }

        foreach (var name in store.ColumnNames.ToArray())
            yield return (name, store.GetColumn(name));
    }

    private static int AliveIndex(EntityStore store, int index) =>
        (uint)index < (uint)store.Capacity && store.IsAliveAt(index) ? index : throw new ProbeException($"no living entity at index {index}");

    private static string DefName(EntitySimulation sim, ushort def) => sim.Defs.IsDefined(def) ? sim.Defs[def].Name : def.ToString(CultureInfo.InvariantCulture);

    private static EntitySimulation Simulation(ProbeRegistry r) => r.Simulation ?? throw new ProbeException("the game registered no simulation (Probe.UseSimulation)");

    private static WorldMap World(ProbeRegistry r) => r.World ?? throw new ProbeException("the game streams no world (GameContext.UseWorld)");

    private static object Cell(ProbeRegistry r, GameContext host, int x, int y)
    {
        var world = World(r);
        var levels = new List<object>();
        for (var level = 0; level < Chunk.LEVELS; level++)
        {
            var tile = world.GetTile(x, y, level);
            var north = world.GetWall(x, y, level, WallEdge.North);
            var west = world.GetWall(x, y, level, WallEdge.West);
            if (tile == TileRegistry.EMPTY && north == TileRegistry.EMPTY && west == TileRegistry.EMPTY)
                continue;
            levels.Add(new { level, tile = TileRef(r, tile), wallNorth = TileRef(r, north), wallWest = TileRef(r, west) });
        }

        var coord = ChunkCoord.OfTile(x, y);
        var loaded = world.TryGetChunk(coord, out var chunk);
        var lights = loaded && chunk.Lights is { } list ? list.Where(l => l.X == x && l.Y == y).Select(l => new { level = l.Level, rgb = new[] { l.R, l.G, l.B }, radius = l.Radius }).ToArray() : [];
        var (sx, sy) = IsoProjection.ToScreen(x + 0.5f, y + 0.5f, 0);
        return new
        {
            x,
            y,
            loaded,
            chunk = new { x = coord.X, y = coord.Y, modified = loaded && chunk.Modified },
            levels,
            lights,
            screen = new { artX = Round(sx), artY = Round(sy), onScreen = OnScreen(host, sx, sy) },
        };
    }

    private static object? TileRef(ProbeRegistry r, ushort id) => id == TileRegistry.EMPTY ? null : new { id, name = TileName(r, id) };

    private static string TileName(ProbeRegistry r, ushort id) => r.Tiles is { } tiles && tiles.IsDefined(id) ? tiles[id].Name : id.ToString(CultureInfo.InvariantCulture);

    private static ushort TileId(ProbeRegistry r, ProbeArgs a)
    {
        var (id, name) = a.IdOrName("tile");
        if (name is null)
            return (ushort)Math.Clamp(id, 0, ushort.MaxValue);
        if (name is "empty" or "none")
            return TileRegistry.EMPTY;
        var tiles = r.Tiles ?? throw new ProbeException("tile names need a tile registry (Probe.UseTiles); pass an id");
        try
        {
            return tiles.IdOf(name);
        }
        catch (KeyNotFoundException e)
        {
            throw new ProbeException(e.Message);
        }
    }

    private static WallEdge ParseEdge(string edge) => edge.ToLowerInvariant() switch
    {
        "north" or "n" => WallEdge.North,
        "west" or "w" => WallEdge.West,
        _ => throw new ProbeException($"edge '{edge}' is not north or west"),
    };

    private static int[] Pick(GameContext host, float deviceX, float deviceY, int level)
    {
        var fb = host.Window.FramebufferSize;
        var (ax, ay) = host.Camera.DeviceToWorld(deviceX, deviceY, fb.X, fb.Y);
        var (wx, wy) = IsoProjection.ToWorld(ax, ay, level);
        return [(int)MathF.Floor(wx), (int)MathF.Floor(wy)];
    }

    private static bool OnScreen(GameContext host, float artX, float artY)
    {
        var fb = host.Window.FramebufferSize;
        var (ox, oy) = host.Camera.SnappedOrigin(fb.X, fb.Y);
        var zoom = host.Camera.Zoom;
        return artX >= ox && artY >= oy && artX <= ox + fb.X / (float)zoom && artY <= oy + fb.Y / (float)zoom;
    }

    private static object Camera(GameContext host)
    {
        var camera = host.Camera;
        var fb = host.Window.FramebufferSize;
        var (ox, oy) = camera.SnappedOrigin(fb.X, fb.Y);
        var (cx, cy) = IsoProjection.ToWorld(camera.CenterX, camera.CenterY, 0);
        float[] Corner(float sx, float sy)
        {
            var (wx, wy) = IsoProjection.ToWorld(sx, sy, 0);
            return [Round(wx), Round(wy)];
        }

        var (w, h) = (fb.X / (float)camera.Zoom, fb.Y / (float)camera.Zoom);
        return new
        {
            centerX = Round(camera.CenterX),
            centerY = Round(camera.CenterY),
            zoom = camera.Zoom,
            anchor = camera.Anchor is { } anchor ? new[] { Round(anchor.X), Round(anchor.Y) } : null,
            origin = new[] { Round(ox), Round(oy) },
            centerTile = new[] { (int)MathF.Floor(cx), (int)MathF.Floor(cy) },
            visibleTiles = new { topLeft = Corner(ox, oy), topRight = Corner(ox + w, oy), bottomLeft = Corner(ox, oy + h), bottomRight = Corner(ox + w, oy + h) },
            framebuffer = Vec(fb),
        };
    }

    private static int ResolveCode(InputMap input, ProbeArgs a)
    {
        if (a.GetString("key", null) is { } key)
        {
            var code = InputBindings.CodeOf(key);
            return code >= 0 ? code : throw new ProbeException($"unknown key '{key}' (GLFW key names: W, Space, LeftShift, Number1, F5, Escape; MouseLeft, MouseRight, MouseMiddle)");
        }

        var action = a.GetString("action", null) ?? throw new ProbeException("pass action (see input.actions) or key");
        return input.CodeFor(action, a.GetString("dir", null)) ?? throw new ProbeException($"no binding for action '{action}'{(a.Has("dir") ? $" direction '{a.GetString("dir")}'" : "")} (see input.actions; axes need dir)");
    }

    private static ProbeKeySource Keys(ProbeHost probe) => probe.Keys ?? throw new ProbeException("input injection is not wired");

    private static object Held(ProbeHost probe) =>
        new { held = probe.Keys!.Held.Select(p => new { input = InputBindings.NameOf(p.Key), frames = p.Value }).ToArray() };

    private static object Clock(ProbeClock clock, GameContext host) => new { paused = clock.Paused, timeScale = clock.TimeScale, stepFramesLeft = clock.StepFrames, frame = host.Frames };

    private static JsonObject Summary(RollingSamples samples) => new()
    {
        ["avg"] = Round(samples.Average()),
        ["p99"] = Round(samples.Percentile(0.99f)),
        ["max"] = Round(samples.Max()),
        ["last"] = Round(samples.Last),
    };

    private static JsonArray Series(RollingSamples samples)
    {
        var values = samples.Values;
        var series = new JsonArray();
        for (var i = 0; i < values.Length; i++)
            series.Add(Round(values[(samples.OldestIndex + i) % values.Length]));
        return series;
    }

    private static object Percentiles(IEnumerable<float> values)
    {
        var sorted = values.Order().ToArray();
        float At(float p) => sorted[Math.Clamp((int)MathF.Ceiling(p * sorted.Length) - 1, 0, sorted.Length - 1)];
        return new { avg = Round(sorted.Average()), p50 = Round(At(0.5f)), p95 = Round(At(0.95f)), p99 = Round(At(0.99f)), max = Round(sorted[^1]) };
    }

    /// <summary>Box-shrinks by an integer factor after cropping the right and bottom edges to a multiple of it.</summary>
    private static RgbaImage Shrink(RgbaImage image, int factor)
    {
        var width = image.Width - image.Width % factor;
        var height = image.Height - image.Height % factor;
        if (width != image.Width || height != image.Height)
        {
            var pixels = new byte[width * height * 4];
            for (var y = 0; y < height; y++)
                image.Pixels.AsSpan(y * image.Width * 4, width * 4).CopyTo(pixels.AsSpan(y * width * 4));
            image = new RgbaImage(width, height, pixels);
        }

        return ImageScaling.BoxDownscale(image, factor);
    }

    private static int[] Vec(int2 v) => [v.X, v.Y];

    private static float Round(float value) => MathF.Round(value, 3);
}
