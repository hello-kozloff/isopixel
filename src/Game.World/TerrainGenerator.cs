using Game.Core;

namespace Game.World;

/// <summary>
/// Placeholder terrain for M2: a ground layer at level 0 from hashed variants and smooth value noise (dirt and stone
/// patches), with sparse solid blocks. Pure function of seed and tile coordinates, so chunks regenerate identically.
/// Needs the tile names grass_a, grass_b, grass_c, dirt, stone, block_brick and block_stone.
/// </summary>
public sealed class TerrainGenerator : ITerrainGenerator
{
    private const float PATCH_SCALE = 1f / 12f;
    private const uint VARIANT_SALT = 0x51ed270b;
    private const uint BLOCK_SALT = 0x9e3779b1;
    private const int BLOCK_ODDS = 40;

    private readonly uint _seed;
    private readonly ushort[] _grass;
    private readonly ushort _dirt;
    private readonly ushort _stone;
    private readonly ushort[] _blocks;

    public TerrainGenerator(uint seed, TileRegistry tiles)
    {
        _seed = seed;
        _grass = [tiles.IdOf("grass_a"), tiles.IdOf("grass_b"), tiles.IdOf("grass_c")];
        _dirt = tiles.IdOf("dirt");
        _stone = tiles.IdOf("stone");
        _blocks = [tiles.IdOf("block_brick"), tiles.IdOf("block_stone")];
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
    }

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
