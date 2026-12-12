using Isopixel.World;

namespace Isopixel.Render;

/// <summary>
/// A per-building level cut for <see cref="ChunkMeshCache"/>: up to <see cref="Level"/> everything is drawn; above it each tile and
/// wall gets the opacity <see cref="Alpha"/> gives its owner (0 hides it). Implemented by readonly structs, so the generic
/// <c>Collect</c> is specialised per implementation (no interface dispatch, no boxing).
/// </summary>
public interface ILevelCut
{
    /// <summary>False: no cut, every level is drawn.</summary>
    bool Enabled { get; }

    /// <summary>The highest level drawn whole.</summary>
    int Level { get; }

    /// <summary>Level a building is fading in or out on after a level change (-1 for none).</summary>
    int RevealLevel { get; }

    /// <summary>Opacity of that fade (1 when there is none).</summary>
    float RevealAlpha { get; }

    /// <summary>Whether the fading building touches the square of cells (x0, y0)..(x0 + size - 1, y0 + size - 1).</summary>
    bool RevealTouches(int x0, int y0, int size);

    /// <summary>Whether anything above <see cref="Level"/> may be hidden or faded in that square.</summary>
    bool HiddenTouches(int x0, int y0, int size);

    /// <summary>Opacity of the sprite in wall slot <paramref name="slot"/> of cell (x, y) on <paramref name="level"/> (1 drawn, 0 hidden).</summary>
    float Alpha(WallSlot slot, int x, int y, int level);
}

/// <summary>No level cut: everything is drawn.</summary>
public readonly struct NoLevelCut : ILevelCut
{
    public bool Enabled => false;

    public int Level => Chunk.LEVELS - 1;

    public int RevealLevel => -1;

    public float RevealAlpha => 1f;

    public bool RevealTouches(int x0, int y0, int size) => false;

    public bool HiddenTouches(int x0, int y0, int size) => false;

    public float Alpha(WallSlot slot, int x, int y, int level) => 1f;
}
