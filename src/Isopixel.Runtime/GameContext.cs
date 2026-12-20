using Brutal.GlfwApi;
using Brutal.Numerics;
using Isopixel.Core.Iso;
using Isopixel.Runtime.Input;
using Isopixel.Runtime.Probe;
using Isopixel.Render;
using Isopixel.World;

namespace Isopixel.Runtime;

/// <summary>What the host gives the game at load: input actions, the GPU objects, the atlas and the shared state. The window stays inside the runtime.</summary>
public sealed class GameContext
{
    internal GameContext(HostOptions options, GlfwWindow window, InputMap input, VulkanContext vulkan, FrameRenderer renderer, SpriteAtlas atlas, SpriteMasks masks, IsoCamera camera, FrameStats frameStats, WorldStats worldStats, ProbeRegistry probe)
    {
        Probe = probe;
        Options = options;
        Window = window;
        Input = input;
        Vulkan = vulkan;
        Renderer = renderer;
        Atlas = atlas;
        Masks = masks;
        Camera = camera;
        FrameStats = frameStats;
        WorldStats = worldStats;
    }

    public HostOptions Options { get; }

    internal GlfwWindow Window { get; }

    /// <summary>Named input actions; register the ones the game reads at load (see <see cref="InputMap"/>).</summary>
    public InputMap Input { get; }

    /// <summary>Device pixels per window point (2 on Retina).</summary>
    public float2 ContentScale => Window.ContentScale;

    /// <summary>The framebuffer size in device pixels.</summary>
    public int2 FramebufferSize => Window.FramebufferSize;

    /// <summary>Asks the host to close the window after this frame.</summary>
    public void Close() => Window.ShouldClose = true;

    /// <summary>Brings the window to the front: an app started from a launcher script can open behind the active one.</summary>
    public void Focus() => Window.Focus();

    public VulkanContext Vulkan { get; }

    public FrameRenderer Renderer { get; }

    /// <summary>The sprite atlas; the host's splash logo is already in it.</summary>
    public SpriteAtlas Atlas { get; }

    public SpriteMasks Masks { get; }

    public IsoCamera Camera { get; }

    public FrameStats FrameStats { get; }

    public WorldStats WorldStats { get; }

    /// <summary>
    /// The debug probe's registry (ADR 0012): expose objects and add commands at load so tools (and Claude) can read and drive the game
    /// over <c>--probe</c>. Always present; without <c>--probe</c> nothing listens and registering costs nothing per frame.
    /// </summary>
    public ProbeRegistry Probe { get; }

    /// <summary>Frames finished so far (splash frames not counted).</summary>
    public int Frames { get; internal set; }

    /// <summary>Frames written by --capture-dir so far.</summary>
    public int Captures { get; internal set; }

    internal WorldStreamer? Streamer { get; private set; }

    /// <summary>A content file next to the executable: &lt;c&gt;assets/&lt;paramref name="relative"/&gt;&lt;/c&gt;.</summary>
    public static string ContentPath(string relative) => Path.Combine(AppContext.BaseDirectory, "assets", relative);

    /// <summary>Has the host stream &lt;paramref name="world"/&gt; around the view every frame and show its numbers in the overlay.</summary>
    public void UseWorld(WorldMap world, ChunkMeshCache meshes, bool evict)
    {
        Streamer = new WorldStreamer(world, meshes, WorldStats, evict, Options.Automation);
        Probe.UseWorld(world);
    }
}
