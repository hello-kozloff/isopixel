using Isopixel.Sim;

namespace Isopixel.Render;

/// <summary>Per entity definition whether the engine's builders draw it (a body other than <see cref="EntityBody.None"/>).</summary>
public static class EntityBodies
{
    /// <summary>Indexed by definition id; index 0 (no definition) is false.</summary>
    public static bool[] Drawn(EntityDefRegistry defs)
    {
        var drawn = new bool[defs.Count + 1];
        for (ushort id = 1; id <= defs.Count; id++)
            drawn[id] = defs.IsDefined(id) && defs[id].Body != EntityBody.None;
        return drawn;
    }
}
