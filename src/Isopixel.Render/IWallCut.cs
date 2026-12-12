using Isopixel.World;

namespace Isopixel.Render;

/// <summary>
/// Walls cut down to stubs on one level for <see cref="ChunkMeshCache"/> (in the copy; the cached meshes stay whole). Implemented by
/// readonly structs, so the generic <c>Collect</c> is specialised per implementation.
/// </summary>
public interface IWallCut
{
    /// <summary>Whether any wall is cut.</summary>
    bool Active { get; }

    /// <summary>Level the cut walls are on.</summary>
    int Level { get; }

    /// <summary>Radius in art pixels of the rounded corners where a cut ends at its window's left and right edges (0: square).</summary>
    float CornerRadius { get; }

    /// <summary>Whether a cut wall may lie in the square of cells (x0, y0)..(x0 + size - 1, y0 + size - 1).</summary>
    bool Touches(int x0, int y0, int size);

    /// <summary>The cut of the wall in <paramref name="slot"/> of cell (x, y), <see cref="WallCutState.Uncut"/> when uncut.</summary>
    WallCutState CutAt(WallSlot slot, int x, int y);
}

/// <summary>No wall cut: every wall at full height.</summary>
public readonly struct NoWallCut : IWallCut
{
    public bool Active => false;

    public int Level => 0;

    public float CornerRadius => 0f;

    public bool Touches(int x0, int y0, int size) => false;

    public WallCutState CutAt(WallSlot slot, int x, int y) => WallCutState.Uncut;
}
