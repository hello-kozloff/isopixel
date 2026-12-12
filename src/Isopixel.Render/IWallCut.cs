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

    /// <summary>Whether a cut wall may lie in the square of cells (x0, y0)..(x0 + size - 1, y0 + size - 1).</summary>
    bool Touches(int x0, int y0, int size);

    /// <summary>Height of the wall in <paramref name="slot"/> of cell (x, y), <see cref="WallCut.FULL"/> when uncut.</summary>
    float HeightAt(WallSlot slot, int x, int y);
}

/// <summary>No wall cut: every wall at full height.</summary>
public readonly struct NoWallCut : IWallCut
{
    public bool Active => false;

    public int Level => 0;

    public bool Touches(int x0, int y0, int size) => false;

    public float HeightAt(WallSlot slot, int x, int y) => WallCut.FULL;
}
