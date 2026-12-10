using Game.Core.Diagnostics;

namespace Game.Client;

/// <summary>World and streaming numbers for the overlay and the smoke report.</summary>
internal sealed class WorldStats
{
    public RollingSamples GenerateMs { get; } = new(64);

    public int LoadedChunks { get; set; }

    public int MeshCount { get; set; }

    public long MeshBytes { get; set; }

    public long GeneratedChunks { get; set; }

    public long EvictedChunks { get; set; }

    public int RebuildsThisFrame { get; set; }

    public long TotalRebuilds { get; set; }

    public long Edits { get; set; }

    public string SelectedTile { get; set; } = "";

    public int EditLevel { get; set; }

    public int HoverX { get; set; }

    public int HoverY { get; set; }
}
