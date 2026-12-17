using Isopixel.Render;
using Isopixel.World;

namespace Sample.Character;

/// <summary>Atlas regions of every tile (north or cell sprite, and the west sprite of walls), indexed by tile id, for <see cref="ChunkMeshCache"/>.</summary>
internal static class TileSprites
{
    public static (SpriteRegion[] Tiles, SpriteRegion[] West) Regions(SpriteAtlas atlas, TileRegistry tiles)
    {
        var tileRegions = new SpriteRegion[tiles.Count + 1];
        var westRegions = new SpriteRegion[tiles.Count + 1];
        for (ushort id = 1; id <= tiles.Count; id++)
        {
            if (!tiles.IsDefined(id))
                continue;
            tileRegions[id] = atlas.Get(tiles[id].Sprite);
            if (tiles[id].SpriteWest is { } west)
                westRegions[id] = atlas.Get(west);
        }

        return (tileRegions, westRegions);
    }

    public static TileRegistry Load() =>
        TileRegistry.Parse(File.ReadAllText(Isopixel.Runtime.GameContext.ContentPath(Path.Combine("defs", "tiles.json"))), "defs/tiles.json");
}
