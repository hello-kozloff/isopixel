using Isopixel.Persistence;
using Isopixel.World;

namespace Sample.Character;

/// <summary>Builder maps on disk (see <see cref="WorldSave"/>).</summary>
internal static class MapFile
{
    /// <summary>Where <c>--builder</c> keeps its map without <c>--map</c>, relative to the working directory (the repository root with eng/run.sh).</summary>
    public const string DEFAULT_PATH = "maps/builder.ipxmap";

    /// <summary>The saved chunks of the map at <paramref name="path"/>; an empty map when there is no file, unless <paramref name="mustExist"/>.</summary>
    public static SavedChunks Load(string path, TileRegistry tiles, bool mustExist)
    {
        if (mustExist && !File.Exists(path))
            throw new FileNotFoundException($"No map file '{Path.GetFullPath(path)}' (build one with --builder --map PATH)", path);
        return WorldSave.ReadFileOrEmpty(path, tiles);
    }
}
