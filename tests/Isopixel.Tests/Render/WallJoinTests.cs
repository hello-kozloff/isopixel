using Isopixel.Core.Iso;
using Isopixel.Render;
using Isopixel.World;

namespace Isopixel.Tests.Render;

/// <summary>The mesher joins wall corners: the west wall drops its corner square at an inner corner, a post closes an outer one.</summary>
public sealed class WallJoinTests
{
    private const string TILES = """
        { "schema": 1, "tiles": [
          { "name": "wall", "shape": "wall", "sprite": "n", "spriteWest": "w", "spriteCorner": "c", "spritePost": "p", "offsetY": -96, "layer": 2, "solid": true },
          { "name": "plain", "shape": "wall", "sprite": "n", "spriteWest": "w", "offsetY": -96, "layer": 2, "solid": true },
          { "name": "post", "shape": "wall", "sprite": "n", "spriteWest": "w", "offsetY": -96, "layer": 2, "post": true }
        ] }
        """;

    // Atlas pages tell the sprites apart: north 1, west 2, corner 3, post 4.
    private const float NORTH = 1f, WEST = 2f, CORNER = 3f, POST = 4f;

    private sealed class Empty : ITerrainGenerator
    {
        public void Generate(Chunk chunk)
        {
        }
    }

    private static (WorldMap World, ChunkMeshCache Cache) Setup(bool joins = true)
    {
        var tiles = TileRegistry.Parse(TILES, "tiles.json");
        static SpriteRegion[] Page(int page) => [default, new(page, 0, 0, 1, 1, 64, 128), new(page, 0, 0, 1, 1, 64, 128), new(page, 0, 0, 1, 1, 64, 128)];
        var cache = joins
            ? new ChunkMeshCache(tiles, Page(1), Page(2), Page(3), Page(4))
            : new ChunkMeshCache(tiles, Page(1), Page(2));
        return (new WorldMap(new Empty()), cache);
    }

    private static SpriteInstance[] Collect(WorldMap world, ChunkMeshCache cache)
    {
        var output = new SpriteInstance[256];
        var count = cache.Collect(world, output, -100000f, -100000f, 200000f, 200000f, 7, out _);
        return output[..count];
    }

    private static float[] Pages(SpriteInstance[] instances) => [.. instances.Select(i => i.Layer).Order()];

    private static float AnchorX(int x, int y) => IsoProjection.ToScreen(x, y, 0).Item1 - 32f;

    [Fact]
    public void InnerCornerDrawsTheWestWallWithoutItsCornerSquare()
    {
        var (world, cache) = Setup();
        world.SetWall(5, 5, 0, WallEdge.North, 1);
        world.SetWall(5, 5, 0, WallEdge.West, 1);

        Assert.Equal([NORTH, CORNER], Pages(Collect(world, cache)));
    }

    [Fact]
    public void LoneWestWallKeepsItsWholeSprite()
    {
        var (world, cache) = Setup();
        world.SetWall(5, 5, 0, WallEdge.West, 1);

        Assert.Equal([WEST], Pages(Collect(world, cache)));
    }

    [Fact]
    public void OuterCornerGetsAPostInTheCellItCloses()
    {
        var (world, cache) = Setup();
        // A north wall ending at the top corner of (5, 6) from -x, a west wall ending there from -y.
        world.SetWall(4, 6, 0, WallEdge.North, 1);
        world.SetWall(5, 5, 0, WallEdge.West, 1);

        var instances = Collect(world, cache);
        Assert.Equal([NORTH, WEST, POST], Pages(instances));
        var post = instances.Single(i => i.Layer == POST);
        Assert.Equal(AnchorX(5, 6), post.X);
        Assert.Equal(IsoProjection.DepthKey(5, 6, 0, 2), post.Depth);
        Assert.Equal(0u, post.Opening);
    }

    /// <summary>Cuts only the listed wall edges, as the cutaway does: it knows nothing of the posts the mesher adds.</summary>
    private readonly struct CutEdges(params (WallSlot Slot, int X, int Y)[] edges) : IWallCut
    {
        public bool Active => true;

        public int Level => 0;

        public float CornerRadius => 8f;

        public bool Touches(int x0, int y0, int size) => true;

        public WallCutState CutAt(WallSlot slot, int x, int y) =>
            edges.Contains((slot, x, y)) ? new WallCutState(10f, -500f, 500f) : WallCutState.Uncut;
    }

    [Theory]
    [InlineData(true, true, 10u)]
    [InlineData(true, false, SpriteInstance.UNCUT)]
    [InlineData(false, true, SpriteInstance.UNCUT)]
    public void PostIsCutWithTheTwoWallsItJoins(bool cutNorth, bool cutWest, uint stub)
    {
        var (world, cache) = Setup();
        world.SetWall(4, 6, 0, WallEdge.North, 1);
        world.SetWall(5, 5, 0, WallEdge.West, 1);
        var edges = new List<(WallSlot, int, int)>();
        if (cutNorth)
            edges.Add((WallSlot.North, 4, 6));
        if (cutWest)
            edges.Add((WallSlot.West, 5, 5));

        var output = new SpriteInstance[16];
        var count = cache.Collect(world, output, -100000f, -100000f, 200000f, 200000f, 7, new CutEdges([.. edges]), out _);

        var post = output[..count].Single(i => i.Layer == POST);
        Assert.Equal(stub, post.Cut & 0xFF);
    }

    [Fact]
    public void NoPostWhereTheCellsOwnWallCoversTheCorner()
    {
        var (world, cache) = Setup();
        world.SetWall(4, 6, 0, WallEdge.North, 1);
        world.SetWall(5, 5, 0, WallEdge.West, 1);
        world.SetWall(5, 6, 0, WallEdge.North, 1);

        Assert.DoesNotContain(POST, Pages(Collect(world, cache)));
    }

    [Fact]
    public void WallsWithoutJointSpritesAndHandPlacedPostsJoinNothing()
    {
        var (world, cache) = Setup();
        world.SetWall(4, 6, 0, WallEdge.North, 2);
        world.SetWall(5, 5, 0, WallEdge.West, 2);
        world.SetWall(9, 9, 0, WallEdge.North, 2);
        world.SetWall(9, 9, 0, WallEdge.West, 2);
        world.SetWall(19, 20, 0, WallEdge.North, 3);
        world.SetWall(20, 19, 0, WallEdge.West, 1);

        Assert.Equal([NORTH, NORTH, NORTH, WEST, WEST, WEST], Pages(Collect(world, cache)));
    }

    [Fact]
    public void CacheWithoutJointRegionsJoinsNothing()
    {
        var (world, cache) = Setup(joins: false);
        world.SetWall(5, 5, 0, WallEdge.North, 1);
        world.SetWall(5, 5, 0, WallEdge.West, 1);
        world.SetWall(4, 9, 0, WallEdge.North, 1);
        world.SetWall(5, 8, 0, WallEdge.West, 1);

        Assert.Equal([NORTH, NORTH, WEST, WEST], Pages(Collect(world, cache)));
    }

    [Fact]
    public void WallInTheChunkToTheWestRebuildsThePostAcrossTheBorder()
    {
        var (world, cache) = Setup();
        world.SetWall(Chunk.SIZE, 5, 0, WallEdge.West, 1);
        world.GetOrCreate(new ChunkCoord(0, 0), out _);
        Assert.Equal([WEST], Pages(Collect(world, cache)));

        // The north wall lands in chunk (0, 0); the post belongs to cell (32, 6) in chunk (1, 0).
        world.SetWall(Chunk.SIZE - 1, 6, 0, WallEdge.North, 1);
        var instances = Collect(world, cache);
        Assert.Equal([NORTH, WEST, POST], Pages(instances));
        Assert.Equal(AnchorX(Chunk.SIZE, 6), instances.Single(i => i.Layer == POST).X);

        world.SetWall(Chunk.SIZE - 1, 6, 0, WallEdge.North, TileRegistry.EMPTY);
        Assert.Equal([WEST], Pages(Collect(world, cache)));
    }

    [Fact]
    public void WallInTheChunkToTheNorthClosesThePostAcrossTheBorder()
    {
        var (world, cache) = Setup();
        world.SetWall(4, Chunk.SIZE, 0, WallEdge.North, 1);
        Collect(world, cache);

        world.SetWall(5, Chunk.SIZE - 1, 0, WallEdge.West, 1);
        var instances = Collect(world, cache);
        Assert.Equal([NORTH, WEST, POST], Pages(instances));
        Assert.Equal(AnchorX(5, Chunk.SIZE), instances.Single(i => i.Layer == POST).X);
    }

    [Fact]
    public void OnlyWallsNameJointSprites()
    {
        var error = Assert.Throws<Isopixel.Core.Content.ContentException>(() =>
            TileRegistry.Parse("""{ "schema": 1, "tiles": [ { "name": "floor", "spritePost": "p" } ] }""", "tiles.json"));
        Assert.Contains("spritePost", error.Message);
    }
}
