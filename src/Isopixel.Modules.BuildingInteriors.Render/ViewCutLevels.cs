using Isopixel.World;
using Isopixel.Render;

namespace Isopixel.Modules.BuildingInteriors;

/// <summary>A <see cref="ViewCut"/> (with its <see cref="StructureMap"/>) as the chunk mesh cache's level cut.</summary>
public readonly struct ViewCutLevels(ViewCut? view) : ILevelCut
{
    private readonly ViewCut? _view = view;

    public bool Enabled => _view is { Enabled: true, Structure: not null };

    public int Level => _view!.Level;

    public int RevealLevel => _view!.RevealLevel;

    public float RevealAlpha => _view!.RevealAlpha;

    public bool RevealTouches(int x0, int y0, int size)
    {
        var structure = _view!.Structure!;
        var building = _view.RevealBuilding;
        if (building <= 0 || building > structure.BuildingCount)
            return false;
        ref readonly var b = ref structure[building];
        return b.MaxX + 1 >= x0 && b.MinX < x0 + size && b.MaxY + 1 >= y0 && b.MinY < y0 + size;
    }

    public bool HiddenTouches(int x0, int y0, int size)
    {
        var view = _view!;
        return view.AnyHidden && !(view.HiddenMaxX < x0 || view.HiddenMinX >= x0 + size || view.HiddenMaxY < y0 || view.HiddenMinY >= y0 + size);
    }

    public float Alpha(WallSlot slot, int x, int y, int level) => _view!.LevelAlpha(_view.Structure!.OwnerOf(slot, x, y), level);
}
