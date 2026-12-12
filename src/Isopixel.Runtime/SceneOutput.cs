using Isopixel.Render;

namespace Isopixel.Runtime;

/// <summary>What <see cref="IGame.BuildScene"/> hands back to the host: the sprite span it fills, the counts, the view and the sight mask.</summary>
public ref struct SceneOutput
{
    internal SceneOutput(Span<SpriteInstance> sprites)
    {
        Sprites = sprites;
    }

    /// <summary>This frame's sprite instances (mapped GPU memory).</summary>
    public Span<SpriteInstance> Sprites { get; }

    public int Count { get; private set; }

    /// <summary>Sprites in the scene before culling, for the statistics.</summary>
    public int Total { get; private set; }

    public SceneView View { get; set; }

    /// <summary>Printed by the host before the <c>capture:</c> line on the audit frame; setting it requests the capture.</summary>
    public string? AuditLine { get; set; }

    internal bool HasSight { get; private set; }

    internal SightMask Sight { get; private set; }

    public void SetSpriteCount(int count, int total)
    {
        Count = count;
        Total = total;
    }

    public void SetSight(SightMask sight)
    {
        Sight = sight;
        HasSight = true;
    }
}
