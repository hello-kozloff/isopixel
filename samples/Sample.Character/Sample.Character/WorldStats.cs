using Isopixel.Core.Diagnostics;

namespace Sample.Character;

/// <summary>World and streaming numbers for the overlay and the smoke report.</summary>
internal sealed class WorldStats
{
    public RollingSamples GenerateMs { get; } = new(64);

    public RollingSamples TickMs { get; } = new(128);

    /// <summary>Time of each structure map relabel (buildings and rooms around the player).</summary>
    public RollingSamples RelabelMs { get; } = new(128);

    /// <summary>Time of the chunk mesh collect (level cut, cutaway patch) and of the visibility update per frame.</summary>
    public RollingSamples CollectMs { get; } = new(240);

    public RollingSamples VisibilityMs { get; } = new(240);

    /// <summary>Time of each line of sight recompute, and of the sight window rebuild that follows it.</summary>
    public RollingSamples VisionMs { get; } = new(256);

    public RollingSamples SightMs { get; } = new(256);

    public long VisionRecomputes { get; set; }

    public int Entities { get; set; }

    /// <summary>Highest level drawn: the player's level while under a roof, otherwise all.</summary>
    public int ViewLevel { get; set; }

    /// <summary>Cells of the room the player stands in (0 outside).</summary>
    public int RoomCells { get; set; }

    /// <summary>Buildings collapsed in front of the player (own building not counted).</summary>
    public int Collapsed { get; set; }

    /// <summary>Wall edges below full height (cut or moving).</summary>
    public int CutEdges { get; set; }

    /// <summary>Sprites of the chunks on screen left out this frame (levels hidden above the player).</summary>
    public int HiddenSprites { get; set; }

    public float Hour { get; set; }

    public int TicksThisFrame { get; set; }

    public bool Follow { get; set; }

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
