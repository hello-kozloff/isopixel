using Game.Core;

namespace Game.World;

/// <summary>
/// Placeholder terrain: a ground layer at level 0 from hashed variants and smooth value noise (dirt and stone patches),
/// sparse solid blocks, and houses (M4): one per 40x40 lot with some probability, 1 or 2 storeys, brick walls on the
/// cell edges, a door in the south wall, stairs between storeys and a flat roof. Pure function of seed and tile
/// coordinates, so chunks regenerate identically in any order.
/// Needs the tile names grass_a, grass_b, grass_c, dirt, stone, block_brick, block_stone, floor_wood, wall_brick,
/// wall_door and stairs_px.
/// </summary>
public sealed class TerrainGenerator : ITerrainGenerator
{
    private const float PATCH_SCALE = 1f / 12f;
    private const uint VARIANT_SALT = 0x51ed270b;
    private const uint BLOCK_SALT = 0x9e3779b1;
    private const int BLOCK_ODDS = 40;
    private const int LOT = 40;
    private const int HOUSE_PERCENT = 40;
    private const uint HOUSE_SALT = 0x2545f491;

    private readonly record struct House(int X, int Y, int Width, int Depth, int Floors, int DoorX, bool Present);

    private readonly uint _seed;
    private readonly ushort[] _grass;
    private readonly ushort _dirt;
    private readonly ushort _stone;
    private readonly ushort[] _blocks;
    private readonly ushort _floorWood;
    private readonly ushort _wallBrick;
    private readonly ushort _wallDoor;
    private readonly ushort _wallPost;
    private readonly ushort _wallHead;
    private readonly ushort _stairs;

    public TerrainGenerator(uint seed, TileRegistry tiles)
    {
        _seed = seed;
        _grass = [tiles.IdOf("grass_a"), tiles.IdOf("grass_b"), tiles.IdOf("grass_c")];
        _dirt = tiles.IdOf("dirt");
        _stone = tiles.IdOf("stone");
        _blocks = [tiles.IdOf("block_brick"), tiles.IdOf("block_stone")];
        _floorWood = tiles.IdOf("floor_wood");
        _wallBrick = tiles.IdOf("wall_brick");
        _wallDoor = tiles.IdOf("wall_door");
        _wallPost = tiles.IdOf("wall_post");
        _wallHead = tiles.IdOf("wall_brick_head");
        _stairs = tiles.IdOf("stairs_px");
    }

    public void Generate(Chunk chunk)
    {
        var originX = chunk.Coord.X * Chunk.SIZE;
        var originY = chunk.Coord.Y * Chunk.SIZE;
        for (var ly = 0; ly < Chunk.SIZE; ly++)
        {
            for (var lx = 0; lx < Chunk.SIZE; lx++)
            {
                var x = originX + lx;
                var y = originY + ly;
                var height = Noise(x * PATCH_SCALE, y * PATCH_SCALE);
                var variant = Hashing.Hash2(x, y, _seed ^ VARIANT_SALT);
                var tile = height switch
                {
                    < 0.28f => _dirt,
                    > 0.72f => _stone,
                    _ => _grass[variant % (uint)_grass.Length],
                };

                var block = Hashing.Hash2(x, y, _seed ^ BLOCK_SALT);
                if (height is >= 0.28f and <= 0.72f && block % BLOCK_ODDS == 0)
                    tile = _blocks[block / BLOCK_ODDS % (uint)_blocks.Length];

                chunk.Set(lx, ly, 0, tile);
            }
        }

        var firstLotX = FloorDiv(originX, LOT);
        var lastLotX = FloorDiv(originX + Chunk.SIZE - 1, LOT);
        var firstLotY = FloorDiv(originY, LOT);
        var lastLotY = FloorDiv(originY + Chunk.SIZE - 1, LOT);
        for (var lotY = firstLotY; lotY <= lastLotY; lotY++)
        {
            for (var lotX = firstLotX; lotX <= lastLotX; lotX++)
            {
                var house = HouseOf(lotX, lotY);
                if (house.Present)
                {
                    Build(chunk, house);
                    AddLamps(chunk, house);
                }
            }
        }
    }

    /// <summary>The house of a lot, a pure function of the lot and the seed. The lot at the origin stays empty: it is the spawn area.</summary>
    private House HouseOf(int lotX, int lotY)
    {
        if (lotX == 0 && lotY == 0)
            return default;
        var h = Hashing.Hash2(lotX, lotY, _seed ^ HOUSE_SALT);
        if (h % 100 >= HOUSE_PERCENT)
            return default;
        var width = 6 + (int)(h >> 8) % 5;
        var depth = 5 + (int)(h >> 12) % 4;
        var x = lotX * LOT + 3 + (int)(h >> 16) % (LOT - width - 6);
        var y = lotY * LOT + 3 + (int)(h >> 20) % (LOT - depth - 6);
        var floors = 1 + (int)(h >> 24) % 2;
        var doorX = x + 2 + (int)(h >> 26) % (width - 3);
        return new House(x, y, width, depth, floors, doorX, true);
    }

    private void Build(Chunk chunk, House house)
    {
        var originX = chunk.Coord.X * Chunk.SIZE;
        var originY = chunk.Coord.Y * Chunk.SIZE;
        var stairsX = house.X + 1;
        var stairsY = house.Y + 1;

        for (var y = house.Y; y <= house.Y + house.Depth; y++)
        {
            for (var x = house.X; x <= house.X + house.Width; x++)
            {
                var lx = x - originX;
                var ly = y - originY;
                if ((uint)lx >= Chunk.SIZE || (uint)ly >= Chunk.SIZE)
                    continue;

                var inside = x < house.X + house.Width && y < house.Y + house.Depth;
                if (inside)
                {
                    for (var level = 0; level <= house.Floors; level++)
                    {
                        var stairwell = house.Floors == 2 && level == 1 && x == stairsX && y == stairsY;
                        if (!stairwell)
                            chunk.Set(lx, ly, level, _floorWood);
                    }

                    if (house.Floors == 2 && x == stairsX && y == stairsY)
                        chunk.Set(lx, ly, 0, _stairs);
                }

                // North edges: the house's north wall (row Y) and south wall (the north edge of the row below the last).
                if (x < house.X + house.Width && (y == house.Y || y == house.Y + house.Depth))
                {
                    for (var level = 0; level < house.Floors; level++)
                    {
                        var door = level == 0 && y == house.Y + house.Depth && x == house.DoorX;
                        chunk.SetWall(WallEdge.North, lx, ly, level, door ? _wallDoor : _wallBrick);
                    }
                }

                // The south-east corner cell has neither wall: a post fills the corner square. Not solid, so it blocks nothing.
                if (x == house.X + house.Width && y == house.Y + house.Depth)
                {
                    for (var level = 0; level < house.Floors; level++)
                        chunk.SetWall(WallEdge.North, lx, ly, level, _wallPost);
                }

                // West edges: the west wall (column X) and the east wall (the west edge of the column right of the last).
                if (y < house.Y + house.Depth && (x == house.X || x == house.X + house.Width))
                {
                    for (var level = 0; level < house.Floors; level++)
                        chunk.SetWall(WallEdge.West, lx, ly, level, x == house.X && y == house.Y ? _wallHead : _wallBrick);
                }
            }
        }
    }

    /// <summary>One warm lamp in the middle of every storey of the house, when that cell is in this chunk.</summary>
    private static void AddLamps(Chunk chunk, House house)
    {
        var x = house.X + house.Width / 2;
        var y = house.Y + house.Depth / 2;
        if (ChunkCoord.OfTile(x, y) != chunk.Coord)
            return;
        for (var level = 0; level < house.Floors; level++)
            chunk.AddLight(new LightSource(x, y, level, 255, 190, 110, 8));
    }

    private static int FloorDiv(int value, int divisor) => value >= 0 ? value / divisor : -((-value + divisor - 1) / divisor);

    /// <summary>Bilinear value noise in [0, 1), smoothstep-weighted so patches have soft, blobby edges.</summary>
    private float Noise(float x, float y)
    {
        var x0 = (int)MathF.Floor(x);
        var y0 = (int)MathF.Floor(y);
        var fx = Smooth(x - x0);
        var fy = Smooth(y - y0);
        var a = Hashing.Unit(x0, y0, _seed);
        var b = Hashing.Unit(x0 + 1, y0, _seed);
        var c = Hashing.Unit(x0, y0 + 1, _seed);
        var d = Hashing.Unit(x0 + 1, y0 + 1, _seed);
        var top = a + (b - a) * fx;
        var bottom = c + (d - c) * fx;
        return top + (bottom - top) * fy;
    }

    private static float Smooth(float t) => t * t * (3f - 2f * t);
}
