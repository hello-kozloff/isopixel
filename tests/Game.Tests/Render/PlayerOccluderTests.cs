using Game.Core.Iso;
using Game.Render;

namespace Game.Tests.Render;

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
    public void HoleIsRoundClearAtTheCoreAndLargerThanAPerson()
    {
        Assert.True(PlayerOccluder.RADIUS > 4 * PlayerOccluder.CHEST_HEIGHT);
        Assert.Equal(0f, PlayerOccluder.MIN_ALPHA);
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
        Assert.Equal(flat.Depth, lifted.Depth);
        Assert.Equal(flat.Y - IsoProjection.LEVEL_HEIGHT / 2f, lifted.Y);
    }
}
