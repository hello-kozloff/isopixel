using Isopixel.World;

namespace Sample.Character;

/// <summary>Flat ground for the builder: level 0 of every chunk is one floor tile, everything above is empty.</summary>
public sealed class FlatGround(ushort ground) : ITerrainGenerator
{
    /// <summary>The ground tile used by the builder and by maps played in the character sample.</summary>
    public const string DEFAULT_TILE = "grass_a";

    public FlatGround(TileRegistry tiles, string tile = DEFAULT_TILE)
        : this(tiles.IdOf(tile))
    {
    }

    public void Generate(Chunk chunk)
    {
        for (var y = 0; y < Chunk.SIZE; y++)
        {
            for (var x = 0; x < Chunk.SIZE; x++)
                chunk.Set(x, y, 0, ground);
        }
    }
}
