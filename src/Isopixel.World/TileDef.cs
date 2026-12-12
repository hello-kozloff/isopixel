namespace Isopixel.World;

/// <summary>What a tile id is for.</summary>
public enum TileKind : byte
{
    /// <summary>Fills a cell: ground, floor of a level, or a solid block. Standable unless <see cref="TileDef.Solid"/>.</summary>
    Floor,

    /// <summary>Thin wall on the north or west edge of a cell, stored in the chunk's edge arrays, never in the cell array.</summary>
    Wall,

    /// <summary>Cell that climbs one level toward <see cref="TileDef.ClimbX"/>, <see cref="TileDef.ClimbY"/>.</summary>
    Stairs,
}

/// <summary>
/// A tile kind as the content file defines it. <see cref="Id"/> is its index in the registry (1-based, 0 is empty).
/// <see cref="OffsetY"/> moves the sprite from the tile diamond's top corner (negative is up), <see cref="Layer"/>
/// breaks depth ties inside one tile (0..15, higher is nearer). Walls draw <see cref="Sprite"/> on a north edge and
/// <see cref="SpriteWest"/> on a west edge. <see cref="Post"/> marks the corner post of two walls (a wall on a north edge that only fills the corner square), cut by the
/// cutaway's corner rule. <see cref="Transparent"/> walls (windows) block movement when solid but not sight. <see cref="Water"/> cells are floor-like but nobody can stand in them (light still passes). Stairs rise toward (<see cref="ClimbX"/>, <see cref="ClimbY"/>), a unit step along one axis; a flight
/// of <see cref="StairSteps"/> cells climbs one level, this cell being cell <see cref="StairStep"/> of it (0 at the low end).
/// A wall's <see cref="Opening"/> is the window or doorway the cutaway outlines on it.
/// </summary>
public sealed record TileDef(
    ushort Id,
    string Name,
    string Sprite,
    int OffsetY,
    int Layer,
    bool Solid,
    TileKind Kind = TileKind.Floor,
    string? SpriteWest = null,
    int ClimbX = 0,
    int ClimbY = 0,
    bool Water = false,
    bool Post = false,
    bool Transparent = false,
    int StairStep = 0,
    int StairSteps = 1,
    WallOpening? Opening = null
);

/// <summary>
/// The opening of a wall tile (a window, a doorway) on its front face, for the wall cutaway: where a cut removes the wall, its
/// renderer outlines the opening, so a window or a door still shows in a wall cut down to its stub. <see cref="Left"/> and
/// <see cref="Right"/> run along the wall's edge, 0..1 from the end of lower x (north edges) or lower y (west edges);
/// <see cref="Bottom"/> and <see cref="Top"/> are art pixels above the wall's base (0..255).
/// </summary>
public readonly record struct WallOpening(float Left, float Right, float Bottom, float Top);
