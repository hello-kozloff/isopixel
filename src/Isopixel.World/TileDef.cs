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
    int StairSteps = 1
);
