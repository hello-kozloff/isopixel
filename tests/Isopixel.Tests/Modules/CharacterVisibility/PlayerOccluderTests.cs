using Isopixel.Core.Iso;
using Isopixel.Render;
using Isopixel.Modules.CharacterVisibility;

namespace Isopixel.Tests.Modules.CharacterVisibility;

public sealed class PlayerOccluderTests
{
    [Fact]
    public void HoleSitsAtChestHeightAboveTheFeet()
    {
        var o = PlayerOccluder.At(10.5f, 4.5f, 0f, 0);
        var (sx, sy) = IsoProjection.ToScreen(10.5f, 4.5f, 0f);
        Assert.Equal(sx, o.X);
        Assert.Equal(sy - PlayerOccluder.CHEST_HEIGHT, o.Y);
    }

    [Fact]
    public void HoleIsSmallRoundAndClearAtTheCore()
    {
        Assert.Equal(1.75f * IsoProjection.TILE_WIDTH, PlayerOccluder.RADIUS); // 1.75 cells: the silhouette, not the street
        Assert.True(PlayerOccluder.RADIUS > 2 * PlayerOccluder.CHEST_HEIGHT);
        Assert.Equal(0f, PlayerOccluder.MIN_ALPHA);
    }

    [Fact]
    public void OnlySpritesWithinThreeDiagonalsSouthEastAreInRange()
    {
        var o = PlayerOccluder.At(10.5f, 10.5f, 0f, 0);
        Assert.True(o.InRange(SpriteInstance.PackCell(11, 11, 0)));
        Assert.True(o.InRange(SpriteInstance.PackCell(13, 13, 0)), "three diagonals");
        Assert.True(o.InRange(SpriteInstance.PackCell(9, 12, 0)), "one cell west, still in front");
        Assert.False(o.InRange(SpriteInstance.PackCell(14, 13, 0)), "beyond three diagonals");
        Assert.False(o.InRange(SpriteInstance.PackCell(8, 12, 0)), "two cells west");
        Assert.False(o.InRange(SpriteInstance.PackCell(11, 11, 0) & ~(1u << 31)), "no cell (entities)");
        var upstairs = PlayerOccluder.At(10.5f, 10.5f, 1f, 1);
        Assert.False(upstairs.InRange(SpriteInstance.PackCell(11, 11, 0)), "a lower level never covers");
        var wrapped = PlayerOccluder.At(4095.5f, 4095.5f, 0f, 0);
        Assert.True(wrapped.InRange(SpriteInstance.PackCell(4097, 4096, 0)), "12 bit wrap");
    }

    [Fact]
    public void DepthCoversNearerSpritesAndHigherLevelsOnly()
    {
        var o = PlayerOccluder.At(10.5f, 4.5f, 0f, 0);
        Assert.True(IsoProjection.DepthKey(11, 4, 0, 2) > o.Depth, "wall one diagonal in front");
        Assert.True(IsoProjection.DepthKey(10, 4, 0, 2) < o.Depth, "wall behind");
        Assert.True(IsoProjection.DepthKey(8, 3, 1, 0) - o.Depth > 131072f, "roof of a house behind is still on a higher level");
    }

    [Fact]
    public void PlayerNeverCountsAsBeingBehindItself()
    {
        // The hole's depth must equal the key the player is drawn with at every spot of the tile, else a sprite one diagonal ahead
        // loses its cut-away in half of the tile (or the player's own tall sprite erases itself).
        for (var fx = 0.05f; fx < 1f; fx += 0.15f)
        {
            for (var fy = 0.05f; fy < 1f; fy += 0.15f)
            {
                var o = PlayerOccluder.At(7 + fx, 3 + fy, 0f, 0);
                Assert.Equal(IsoProjection.EntityDepthKey(7 + fx, 3 + fy, 0), o.Depth);
                Assert.True(IsoProjection.DepthKey(8, 3, 0, 2) > o.Depth, "next diagonal wall stays in front");
            }
        }
    }

    [Fact]
    public void StairLiftMovesTheHoleUpButNotTheDepthLevel()
    {
        var flat = PlayerOccluder.At(5.5f, 5.5f, 0f, 0);
        var lifted = PlayerOccluder.At(5.5f, 5.5f, 0.5f, 0);
        // On stairs the person is ordered one diagonal nearer (drawn over the flight), still on its level.
        Assert.Equal(IsoProjection.EntityDepthKey(6.5f, 6.5f, 0), lifted.Depth);
        Assert.True(lifted.Depth < IsoProjection.DepthKey(0, 0, 1, 0) + IsoProjection.EntityDepthKey(0f, 0f, 0) || lifted.Level == 0);
        Assert.Equal(flat.Y - IsoProjection.LEVEL_HEIGHT / 2f, lifted.Y);
    }
}
