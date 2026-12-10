using System.Runtime.CompilerServices;

namespace Game.World;

/// <summary>Which edge of a cell a wall stands on: north is the edge toward -y (screen upper right), west the edge toward -x (upper left).</summary>
public enum WallEdge : byte
{
    North,
    West,
}

/// <summary>Chunk grid position (not tile position): chunk (cx, cy) covers tiles cx*32 .. cx*32+31.</summary>
public readonly record struct ChunkCoord(int X, int Y)
{
    /// <summary>Chunk holding a tile; floors toward negative infinity so tile -1 is in chunk -1.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ChunkCoord OfTile(int tileX, int tileY) => new(tileX >> Chunk.SHIFT, tileY >> Chunk.SHIFT);
}

/// <summary>Inclusive rectangle of chunks.</summary>
public readonly record struct ChunkRect(int MinX, int MinY, int MaxX, int MaxY)
{
    public bool Contains(ChunkCoord coord) => coord.X >= MinX && coord.X <= MaxX && coord.Y >= MinY && coord.Y <= MaxY;

    public ChunkRect Expand(int chunks) => new(MinX - chunks, MinY - chunks, MaxX + chunks, MaxY + chunks);

    /// <summary>Chunks covering an inclusive tile rectangle.</summary>
    public static ChunkRect FromTiles(int minTileX, int minTileY, int maxTileX, int maxTileY) =>
        new(minTileX >> Chunk.SHIFT, minTileY >> Chunk.SHIFT, maxTileX >> Chunk.SHIFT, maxTileY >> Chunk.SHIFT);
}
