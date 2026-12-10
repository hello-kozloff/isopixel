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
    public void DepthCoversNearerSpritesAndHigherLevelsOnly()
    {
        var o = PlayerOccluder.At(10.5f, 4.5f, 0f, 0);
        Assert.True(IsoProjection.DepthKey(11, 4, 0, 2) > o.Depth, "wall one diagonal in front");
        Assert.True(IsoProjection.DepthKey(10, 4, 0, 2) < o.Depth, "wall behind");
        Assert.True(IsoProjection.DepthKey(8, 3, 1, 0) - o.Depth > 131072f, "roof of a house behind is still on a higher level");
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
