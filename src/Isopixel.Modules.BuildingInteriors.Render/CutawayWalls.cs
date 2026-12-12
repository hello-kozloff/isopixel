using Isopixel.World;
using Isopixel.Render;

namespace Isopixel.Modules.BuildingInteriors;

/// <summary>A <see cref="Cutaway"/> as the chunk mesh cache's wall cut.</summary>
public readonly struct CutawayWalls(Cutaway? cutaway) : IWallCut
{
    private readonly Cutaway? _cutaway = cutaway;

    public bool Active => _cutaway is { ActiveCount: > 0 };

    public int Level => _cutaway!.Level;

    public float CornerRadius => _cutaway!.CornerRadius;

    public bool Touches(int x0, int y0, int size)
    {
        var cut = _cutaway!;
        return !(cut.MaxX < x0 || cut.MinX >= x0 + size || cut.MaxY < y0 || cut.MinY >= y0 + size);
    }

    public WallCutState CutAt(WallSlot slot, int x, int y) => _cutaway!.CutAt(slot, x, y);
}
