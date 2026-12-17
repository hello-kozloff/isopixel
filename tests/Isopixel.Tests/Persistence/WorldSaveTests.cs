using Isopixel.Core.Content;
using Isopixel.Persistence;
using Isopixel.World;

namespace Isopixel.Tests.Persistence;

/// <summary>Builder map files: round trip, tiles matched by name, errors, and saved chunks surviving eviction.</summary>
public sealed class WorldSaveTests
{
    private static TileRegistry Parse(string tiles) => TileRegistry.Parse($$"""{ "schema": 1, "tiles": [ {{tiles}} ] }""", "tiles.json");

    private static readonly TileRegistry _tiles = Parse("""{ "name": "grass" }, { "name": "floor" }, { "name": "wall" }, { "name": "roof" }""");

    /// <summary>Level 0 all tile 1, like the builder's flat ground.</summary>
    private sealed class Ground : ITerrainGenerator
    {
        public void Generate(Chunk chunk)
        {
            for (var y = 0; y < Chunk.SIZE; y++)
            {
                for (var x = 0; x < Chunk.SIZE; x++)
                    chunk.Set(x, y, 0, 1);
            }
        }
    }

    private static WorldMap Built()
    {
        var world = new WorldMap(new Ground());
        world.SetTile(3, 4, 0, 2);
        world.SetTile(-5, 7, 1, 4);
        world.SetWall(3, 4, 0, WallEdge.North, 3);
        world.SetWall(40, -2, 2, WallEdge.West, 3);
        world.ToggleLight(3, 4, 0, 255, 190, 110, 8);
        return world;
    }

    private static byte[] Save(WorldMap world, TileRegistry tiles)
    {
        var saved = new SavedChunks();
        saved.StoreModified(world);
        using var stream = new MemoryStream();
        WorldSave.Write(stream, saved, tiles);
        return stream.ToArray();
    }

    private static SavedChunks Load(byte[] bytes, TileRegistry tiles) => WorldSave.Read(new MemoryStream(bytes), tiles, "test.ipxmap");

    [Fact]
    public void RoundTripRestoresTilesWallsAndLamps()
    {
        var saved = Load(Save(Built(), _tiles), _tiles);
        Assert.Equal(3, saved.Count);
        var world = new WorldMap(new SavedTerrain(new Ground(), saved));
        world.GetOrCreate(ChunkCoord.OfTile(3, 4), out _);
        world.GetOrCreate(ChunkCoord.OfTile(-5, 7), out _);
        world.GetOrCreate(ChunkCoord.OfTile(40, -2), out _);

        Assert.Equal(2, world.GetTile(3, 4, 0));
        Assert.Equal(1, world.GetTile(4, 4, 0));
        Assert.Equal(4, world.GetTile(-5, 7, 1));
        Assert.Equal(3, world.GetWall(3, 4, 0, WallEdge.North));
        Assert.Equal(0, world.GetWall(3, 4, 0, WallEdge.West));
        Assert.Equal(3, world.GetWall(40, -2, 2, WallEdge.West));
        world.TryGetChunk(ChunkCoord.OfTile(3, 4), out var chunk);
        Assert.Equal([new LightSource(3, 4, 0, 255, 190, 110, 8)], chunk.Lights!);
        Assert.True(chunk.HighestLevel >= 0);
    }

    [Fact]
    public void TilesAreMatchedByNameWhenTheRegistryIsReordered()
    {
        var reordered = Parse("""{ "name": "roof" }, { "name": "wall" }, { "name": "grass" }, { "name": "floor" }""");
        var saved = Load(Save(Built(), _tiles), reordered);
        var world = new WorldMap(new SavedTerrain(new Ground(), saved));
        world.GetOrCreate(ChunkCoord.OfTile(3, 4), out _);
        Assert.Equal(reordered.IdOf("floor"), world.GetTile(3, 4, 0));
        Assert.Equal(reordered.IdOf("grass"), world.GetTile(4, 4, 0));
        Assert.Equal(reordered.IdOf("wall"), world.GetWall(3, 4, 0, WallEdge.North));
    }

    [Fact]
    public void AMissingTileIsAnErrorOnlyWhenACellUsesIt()
    {
        var bytes = Save(Built(), _tiles);
        // "roof" (only on -5, 7) is gone: that chunk names it.
        var e = Assert.Throws<ContentException>(() => Load(bytes, Parse("""{ "name": "grass" }, { "name": "floor" }, { "name": "wall" }""")));
        Assert.Contains("test.ipxmap", e.Message);
        Assert.Contains("'roof'", e.Message);

        var world = new WorldMap(new Ground());
        world.SetTile(1, 1, 0, 2);
        _ = Load(Save(world, _tiles), Parse("""{ "name": "grass" }, { "name": "floor" }"""));
    }

    [Fact]
    public void ForeignOrNewerOrTruncatedFilesAreContentErrors()
    {
        Assert.Throws<ContentException>(() => Load("NOTAMAP-and-more"u8.ToArray(), _tiles));
        var bytes = Save(Built(), _tiles);
        var newer = (byte[])bytes.Clone();
        newer[6] = 99;
        Assert.Contains("version 99", Assert.Throws<ContentException>(() => Load(newer, _tiles)).Message);
        Assert.Throws<ContentException>(() => Load(bytes[..(bytes.Length / 2)], _tiles));
    }

    [Fact]
    public void SavedChunksComeBackAfterEviction()
    {
        var saved = Load(Save(Built(), _tiles), _tiles);
        var world = new WorldMap(new SavedTerrain(new Ground(), saved));
        var coord = ChunkCoord.OfTile(3, 4);
        world.GetOrCreate(coord, out _);
        world.TryGetChunk(coord, out var loaded);
        Assert.False(loaded.Modified); // loaded from the map, not edited: the streamer may evict it

        var removed = new List<ChunkCoord>();
        Assert.Equal(1, world.UnloadOutside(ChunkRect.FromTiles(1000, 1000, 1001, 1001), removed));
        world.GetOrCreate(coord, out var generated);
        Assert.True(generated);
        Assert.Equal(2, world.GetTile(3, 4, 0));
        Assert.Equal(3, world.GetWall(3, 4, 0, WallEdge.North));
    }

    [Fact]
    public void WriteFileReplacesTheMapAndAMissingFileReadsEmpty()
    {
        var directory = Directory.CreateTempSubdirectory("isopixel-map-");
        try
        {
            var path = Path.Combine(directory.FullName, "sub", "town.ipxmap");
            Assert.Equal(0, WorldSave.ReadFileOrEmpty(path, _tiles).Count);
            var saved = new SavedChunks();
            saved.StoreModified(Built());
            WorldSave.WriteFile(path, saved, _tiles);
            WorldSave.WriteFile(path, saved, _tiles);
            Assert.Equal(3, WorldSave.ReadFileOrEmpty(path, _tiles).Count);
            Assert.False(File.Exists(path + ".tmp"));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}
