# 0009: App host in Isopixel.Runtime; the runtime owns the BRUTAL splash

Status: accepted (2026-12-12)

## Context

Before E0 every concern of an executable sat in the sample's `ClientApp.Run`: GLFW and ImGui start-up, Vulkan, the
atlas, the BRUTAL logo splash, frame pacing, streaming, statistics, captures, the smoke report and the game itself. A
second game would have copied it. The BRUTAL License v1.0 asks every Product to show the unaltered logo before gameplay
(2.2) and to ship `NOTICE.txt` (2.3) ([ADR 0007](0007-brutal-distribution-and-selective-forks.md)).

## Decision

**A game is one class.** `Isopixel.Runtime` (engine; references Core, World, Sim, Render) runs it:

    public static class GameHost { public static int Run(IGame game, HostOptions options); }

    public interface IGame : IDisposable
    {
        HostSetup Configure(HostOptions options);                   // sprite capacity, atlas size: before the GPU
        void Load(GameContext context);                             // content, world, sim; context.UseWorld(...)
        void Update(in GameFrame frame);                            // input, clock, camera, sim, walks, editor, edits
        void BuildScene(in GameFrame frame, ref SceneOutput output);// sprites, view, sight mask, audit line
        void DrawTools(in GameFrame frame);                         // ImGui windows after the host's overlay
        void WriteReport(TextWriter output);                        // lines after the smoke report
    }

The host owns the window (raw GLFW keys until E1's input actions), Vulkan, the ImGui platform, the atlas texture, the
renderer, the splash, the frame loop and pacing (`FixedStep` = 1/120 s), streaming of the world the game registers with
`UseWorld`, `FrameStats`/`WorldStats`, the debug overlay, `--capture` and `--capture-dir`, the smoke report and the
exit code (1 when validation reported errors). Moved from the sample as they were: `ImGuiPlatform`, `DebugOverlay`,
`FrameStats`, `WorldStats`, `WorldStreamer`, `CameraController`, `WorldEditor`. Types that games use are public on
purpose (`FrameStats`, `WorldStats`, `CameraController`, `WorldEditor`); the rest stays internal.

**Frame order** is the prototype's, so every gate stayed byte-identical: poll, `BeginFrame`, splash, pacing, `Update`
(ending with the editor and the edits), streaming at the snapped origin (`SnappedOrigin` is pure, the host recomputes it),
the capture-dir request, the sprite batch `Begin`, `BuildScene`, `SetCount`, sight, ImGui (overlay, then `DrawTools`),
`EndFrame`, allocation accounting, smoke driver, captures. The host adds the logo to the atlas first; the game's sprites
follow in its own order, so texture pages do not move.

**The splash belongs to the runtime.** The logo ships as `src/Isopixel.Runtime/assets/brand/LOGO_BRUTAL_WHT.png` and is
copied next to every executable that references the runtime. It shows for 2.5 s (wall clock) in every game. The only
public way around it is `HostOptions.NoSplash`, set by the developer flag `--no-splash` or by automation; smoke runs
skip it too. An architecture test checks the asset and that no other public runtime member mentions the splash.
`NOTICE.txt` and the package licences: `Directory.Build.targets` imports `eng/ThirdPartyNotices.targets` for every
`Exe` project that is not a test project, so a new game gets them without a line in its csproj.

**Flags.** `HostOptions.Parse(args, rest)` takes the host flags (`--smoke-frames`, `--smoke-resize`, `--present`,
`--validation`, `--no-validation`, `--stock-imgui-platform`, `--no-splash`, `--capture`, `--capture-frame`,
`--capture-dir`, `--capture-every`) and leaves the rest, in order, to the game. **Automation** (`--tour`, `--scenario`)
is hermetic: no live keyboard or mouse, streaming without a time budget, fixed step, no splash.

Deviations from the plan's sketch (section 3):

- `Update`, `BuildScene` and `DrawTools` take `in GameFrame`; `BuildScene` takes `ref SceneOutput`, a ref struct over the
  mapped sprite span that also carries the sight mask (`SightMask` is a ref struct) and the counts.
- The host disposes the game after the loop and before the renderer, so a game's GPU objects go first.
- `GameContext` adds `Frames` and `Captures` (the tour line prints them) and a static `ContentPath(relative)`.
- The host requests the audit capture when the game sets `SceneOutput.AuditLine` on the audit frame.
- The sample's `Program` sets `NoSplash`, `FixedStep` and `Automation` with `host with { ... }` when its own flags ask
  for automation, instead of the host parser knowing `--tour` and `--scenario`: those flags are the sample's, and the
  host stays game-agnostic. The splash is still skipped only through `HostOptions.NoSplash`.
- The atlas logo is added before the renderer exists and the game's sprites after (the game needs the renderer at load).
  GPU uploads are independent of that order; the capture hashes confirm it.

## Consequences

- A new sample is an `IGame` plus its flags; window, splash, licences, statistics and the regression hooks come free.
- `GameContext` exposes the GLFW window until input actions (E1) replace raw keys.
- `WorldStats` still carries visibility fields and the overlay prints the sample's key help: cleaned up when tools get
  their own registration (E8).
- Debug builds allocate 288 B more per frame than before E0 (Release allocates nothing, as before). 144 B of it are
  measured: `IsoCamera.SnappedOrigin` allocates 72 B per call unoptimised (nullable pattern) and is now called three
  times per frame (game update, host streamer, game scene) instead of once. The rest is not traced yet.
