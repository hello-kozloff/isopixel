using Isopixel.Core.Imaging;
using Isopixel.Render;
using Isopixel.World;
using Isopixel.Modules.CharacterVisibility;

namespace Sample.Character.Tests.Render;

/// <summary>
/// The shipped test sprites (assets/test) as CPU-only atlas regions, one image per page, with their masks: lets
/// <see cref="OcclusionAudit"/> rasterise real frames of <see cref="ChunkMeshCache"/> without a GPU.
/// </summary>
internal sealed class TestAtlas
{
    private const int PAGE = 1024;

    private readonly Dictionary<string, SpriteRegion> _regions = [];

    public TestAtlas()
    {
        Masks = new SpriteMasks(PAGE);
        var page = 0;
        foreach (var path in Directory.GetFiles(Path.Combine(RepoRoot.SampleAssets, "test"), "*.png").Order(StringComparer.Ordinal))
        {
            var image = PngReader.Decode(File.ReadAllBytes(path));
            var region = new SpriteRegion(page++, 0f, 0f, image.Width / (float)PAGE, image.Height / (float)PAGE, image.Width, image.Height);
            _regions[Path.GetFileNameWithoutExtension(path)] = region;
            Masks.Add(region, image);
        }
    }

    public SpriteMasks Masks { get; }

    public SpriteRegion this[string name] => _regions[name];

    /// <summary>A mesh cache drawing the tiles of <paramref name="tiles"/> with these sprites.</summary>
    public ChunkMeshCache MeshCache(TileRegistry tiles)
    {
        var regions = new SpriteRegion[tiles.Count + 1];
        var west = new SpriteRegion[tiles.Count + 1];
        for (ushort id = 1; id <= tiles.Count; id++)
        {
            if (!tiles.IsDefined(id))
                continue;
            regions[id] = _regions[tiles[id].Sprite];
            if (tiles[id].SpriteWest is { } w)
                west[id] = _regions[w];
        }

        return new ChunkMeshCache(tiles, regions, west);
    }
}
