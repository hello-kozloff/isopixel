namespace Isopixel.Runtime;

/// <summary>
/// A game run by <see cref="GameHost.Run"/>. The host owns the window, Vulkan, the ImGui platform, the splash, the frame loop,
/// pacing, world streaming, frame statistics, captures and the smoke report; the game owns its content and rules.
/// Per frame the host calls <see cref="Update"/>, streams the registered world, starts the sprite batch, calls
/// <see cref="BuildScene"/>, draws its overlay, then calls <see cref="DrawTools"/>. The host disposes the game after the loop,
/// before the renderer.
/// </summary>
public interface IGame : IDisposable
{
    /// <summary>Sprite capacity and atlas size: called before the window and the GPU exist.</summary>
    HostSetup Configure(HostOptions options);

    /// <summary>Content, world, simulation and registries. Call <see cref="GameContext.UseWorld"/> to have the host stream a world.</summary>
    void Load(GameContext context);

    /// <summary>Input, clock, camera, simulation, scripted walks, editing: everything before the world streams.</summary>
    void Update(in GameFrame frame);

    /// <summary>Writes the frame's sprites into <paramref name="output"/> and sets the view.</summary>
    void BuildScene(in GameFrame frame, ref SceneOutput output);

    /// <summary>Whether the host draws its debug overlay this frame (a start menu turns it off).</summary>
    bool ShowOverlay => true;

    /// <summary>ImGui windows, after the host's overlay.</summary>
    void DrawTools(in GameFrame frame);

    /// <summary>Lines printed after the smoke report, when the run ends.</summary>
    void WriteReport(TextWriter output);
}
