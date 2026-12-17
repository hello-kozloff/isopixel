using Isopixel.Render;
using Isopixel.World;

namespace Sample.Character;

/// <summary>Atlas regions of every tile (north or cell sprite, and the west, corner and post sprites of walls), indexed by tile id, for <see cref="ChunkMeshCache"/>.</summary>
internal static class TileSprites
{
    public static ChunkMeshCache Meshes(SpriteAtlas atlas, TileRegistry tiles)
    {
        var (tileRegions, westRegions, cornerRegions, postRegions) = Regions(atlas, tiles);
        return new ChunkMeshCache(tiles, tileRegions, westRegions, cornerRegions, postRegions);
    }

    public static (SpriteRegion[] Tiles, SpriteRegion[] West, SpriteRegion[] Corner, SpriteRegion[] Post) Regions(SpriteAtlas atlas, TileRegistry tiles)
    {
        var tileRegions = new SpriteRegion[tiles.Count + 1];
        var westRegions = new SpriteRegion[tiles.Count + 1];
        var cornerRegions = new SpriteRegion[tiles.Count + 1];
        var postRegions = new SpriteRegion[tiles.Count + 1];
        for (ushort id = 1; id <= tiles.Count; id++)
        {
            if (!tiles.IsDefined(id))
                continue;
            tileRegions[id] = atlas.Get(tiles[id].Sprite);
            if (tiles[id].SpriteWest is { } west)
                westRegions[id] = atlas.Get(west);
            if (tiles[id].SpriteCorner is { } corner)
                cornerRegions[id] = atlas.Get(corner);
            if (tiles[id].SpritePost is { } post)
                postRegions[id] = atlas.Get(post);
        }

        return (tileRegions, westRegions, cornerRegions, postRegions);
    }

    public static TileRegistry Load() =>
        TileRegistry.Parse(File.ReadAllText(Isopixel.Runtime.GameContext.ContentPath(Path.Combine("defs", "tiles.json"))), "defs/tiles.json");
}
