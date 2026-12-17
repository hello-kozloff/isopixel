namespace Isopixel.World;

/// <summary>The geometry of a tile: where it is stored and how the mesher, collision and stairs treat it. What a tile means goes in tags.</summary>
public enum TileShape : byte
{
    /// <summary>Fills a cell: ground, floor of a level, or a solid block. Standable unless <see cref="TileDef.Solid"/> or not <see cref="TileDef.Walk"/>.</summary>
    Floor,

    /// <summary>Thin wall on the north or west edge of a cell, stored in the chunk's edge arrays, never in the cell array.</summary>
    Wall,

    /// <summary>Cell that climbs one level toward <see cref="TileDef.ClimbX"/>, <see cref="TileDef.ClimbY"/>.</summary>
    Stairs,
}

/// <summary>
/// One tag of a <see cref="TileRegistry"/>: a bit of <see cref="TileDef.Tags"/>, interned per registry (<see cref="TileRegistry.Tag"/>).
/// The default value is no tag: <see cref="TileDef.Has"/> is false for it.
/// </summary>
public readonly record struct TileTag(ulong Mask);

/// <summary>
/// A tile as the content file defines it. <see cref="Id"/> is its index in the registry (1-based, 0 is empty).
/// <see cref="OffsetY"/> moves the sprite from the tile diamond's top corner (negative is up), <see cref="Layer"/>
/// breaks depth ties inside one tile (0..15, higher is nearer). Walls draw <see cref="Sprite"/> on a north edge and
/// <see cref="SpriteWest"/> on a west edge. <see cref="Post"/> marks the corner post of two walls (a wall on a north edge that only fills the corner square), cut by the
/// cutaway's corner rule. <see cref="Transparent"/> walls (windows) block movement when solid but not sight. Cells that are not <see cref="Walk"/> (water) are
/// floor-like but nobody can stand in them (light still passes). <see cref="Cost"/> is the movement cost of the cell (at least 1, for navigation).
/// <see cref="Tags"/> is the mask of the tile's tags (see <see cref="Has"/>): games and modules branch on tags, the engine only on the typed fields.
/// Stairs rise toward (<see cref="ClimbX"/>, <see cref="ClimbY"/>), a unit step along one axis; a flight
/// of <see cref="StairSteps"/> cells climbs one level, this cell being cell <see cref="StairStep"/> of it (0 at the low end).
/// A wall's <see cref="Opening"/> is the window or doorway the cutaway outlines on it. Walls join at corners by themselves when they name
/// the two joint sprites: <see cref="SpriteCorner"/> is the west sprite without the corner square, drawn where the same cell also has a north
/// wall (the square belongs to the north wall there), and <see cref="SpritePost"/> is the corner square alone, drawn in the cell whose corner
/// closes an outer corner (a north wall ending there from -x and a west wall ending there from -y, the cell having neither).
/// </summary>
public sealed record TileDef(
    ushort Id,
    string Name,
    string Sprite,
    int OffsetY,
    int Layer,
    bool Solid,
    TileShape Shape = TileShape.Floor,
    string? SpriteWest = null,
    int ClimbX = 0,
    int ClimbY = 0,
    bool Walk = true,
    bool Post = false,
    bool Transparent = false,
    int StairStep = 0,
    int StairSteps = 1,
    WallOpening? Opening = null,
    float Cost = 1f,
    ulong Tags = 0,
    string? SpriteCorner = null,
    string? SpritePost = null
)
{
    /// <summary>Whether this tile carries <paramref name="tag"/> (one AND; false for the default tag).</summary>
    public bool Has(TileTag tag) => (Tags & tag.Mask) != 0;
}

/// <summary>
/// The opening of a wall tile (a window, a doorway) on its front face, for the wall cutaway: where a cut removes the wall, its
/// renderer outlines the opening, so a window or a door still shows in a wall cut down to its stub. <see cref="Left"/> and
/// <see cref="Right"/> run along the wall's edge, 0..1 from the end of lower x (north edges) or lower y (west edges);
/// <see cref="Bottom"/> and <see cref="Top"/> are art pixels above the wall's base (0..255).
/// </summary>
public readonly record struct WallOpening(float Left, float Right, float Bottom, float Top);
