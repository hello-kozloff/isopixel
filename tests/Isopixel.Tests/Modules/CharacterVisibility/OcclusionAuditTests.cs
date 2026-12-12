using Isopixel.Core.Imaging;
using Isopixel.Core.Iso;
using Isopixel.Render;
using Isopixel.World;
using Isopixel.Modules.CharacterVisibility;

namespace Isopixel.Tests.Modules.CharacterVisibility;

public sealed class OcclusionAuditTests
{
    private const int PAGE = 256;

    /// <summary>A solid 64x128 wall image at texel (0, 0) of page 0 and a solid 16x40 person at (100, 0).</summary>
    private static (SpriteMasks Masks, SpriteRegion Wall, SpriteMask Person) Setup()
    {
        var masks = new SpriteMasks(PAGE);
        var wall = new SpriteRegion(0, 0f, 0f, 64f / PAGE, 128f / PAGE, 64, 128);
        masks.Add(wall, Solid(64, 128));
        var personRegion = new SpriteRegion(0, 100f / PAGE, 0f, 116f / PAGE, 40f / PAGE, 16, 40);
        masks.Add(personRegion, Solid(16, 40));
        return (masks, wall, masks.Get(personRegion)!);
    }

    private static RgbaImage Solid(int w, int h)
    {
        var pixels = new byte[w * h * 4];
        Array.Fill(pixels, (byte)255);
        return new RgbaImage(w, h, pixels);
    }

    /// <summary>A north wall on cell (x, y) as ChunkMeshCache emits it.</summary>
    private static SpriteInstance Wall(in SpriteRegion region, int x, int y, byte alpha = 255)
    {
        var (sx, sy) = IsoProjection.ToScreen(x, y, 0);
        return new SpriteInstance
        {
            X = sx - region.Width / 2f,
            Y = sy - 96,
            Width = region.Width,
            Height = region.Height,
            U0 = region.U0,
            V0 = region.V0,
            U1 = region.U1,
            V1 = region.V1,
            Depth = IsoProjection.DepthKey(x, y, 0, 2),
            Tint = SpriteInstance.PackTint(255, 255, 255, alpha),
            Cell = SpriteInstance.PackCell(x, y, 0),
        };
    }

    [Fact]
    public void OpenFieldShowsAllOfThePlayer()
    {
        var (masks, _, person) = Setup();
        var target = Silhouette.At(10.5f, 10.5f, 0f, 0, person);
        Assert.Equal(1f, OcclusionAudit.VisibleFraction([], masks, target, null));
    }

    [Fact]
    public void WallOneDiagonalAheadCoversTheFeetAndTheHoleClearsThem()
    {
        var (masks, wall, person) = Setup();
        var target = Silhouette.At(10.5f, 10.5f, 0f, 0, person);
        SpriteInstance[] front = [Wall(wall, 11, 11)];
        var covered = OcclusionAudit.VisibleFraction(front, masks, target, null);
        Assert.True(covered < 0.6f, $"wall in front should hide much of the player, visible {covered}");

        var hole = PlayerOccluder.At(10.5f, 10.5f, 0f, 0);
        Assert.Equal(1f, OcclusionAudit.VisibleFraction(front, masks, target, hole));

        SpriteInstance[] behind = [Wall(wall, 10, 10)];
        Assert.Equal(1f, OcclusionAudit.VisibleFraction(behind, masks, target, null));
    }

    [Fact]
    public void DitheredWallLetsPartOfThePlayerThrough()
    {
        var (masks, wall, person) = Setup();
        var target = Silhouette.At(10.5f, 10.5f, 0f, 0, person);
        var solid = OcclusionAudit.VisibleFraction([Wall(wall, 11, 11)], masks, target, null);
        var faded = OcclusionAudit.VisibleFraction([Wall(wall, 11, 11, 80)], masks, target, null);
        Assert.True(faded > solid + 0.3f, $"faded {faded} vs solid {solid}");
        Assert.Equal(1, OcclusionAudit.CountCut([Wall(wall, 11, 11, 80), Wall(wall, 3, 3)]));
    }

    [Fact]
    public void AStubIsNoOccluderSoTheHoleKeepsIt()
    {
        var (masks, wall, _) = Setup();
        var hole = PlayerOccluder.At(10.5f, 10.5f, 0f, 0);
        var whole = Wall(wall, 11, 11);
        var stub = whole with { Cut = SpriteInstance.PackCut(10, WallSlot.North, rim: true), CutSpan = SpriteInstance.PackCutSpan(-1000f, 1000f, 0f) };
        // A point 5 px above the base of the wall's front face, at the anchor column: inside the stub.
        var (ax, ay) = IsoProjection.ToScreen(11, 11, 0);
        var px = ax + 0.5f;
        var py = SpriteInstance.CutBase(WallSlot.North, ax, ay, px) - 5f;
        Assert.False(OcclusionAudit.Covers(whole, masks, px, py, hole), "the hole clears a whole wall near the player");
        Assert.True(OcclusionAudit.Covers(stub, masks, px, py, hole), "but not the stub");
        Assert.False(OcclusionAudit.Covers(stub, masks, px, py - 20f, null), "above the stub nothing is drawn");
    }

    [Fact]
    public void DitherFollowsArtPixelsNotTheScreen()
    {
        var (masks, wall, _) = Setup();
        var faded = Wall(wall, 11, 11, 128);
        var (ax, ay) = IsoProjection.ToScreen(11, 11, 0);
        var differs = false;
        for (var i = 0; i < 4; i++)
        {
            var px = ax + i + 0.5f;
            var py = ay - 40.5f;
            // The 4x4 pattern repeats every 4 art pixels wherever the camera is: same answer 4 px to the side, different neighbours.
            Assert.Equal(OcclusionAudit.Covers(faded, masks, px, py, null), OcclusionAudit.Covers(faded, masks, px + 4f, py, null));
            differs |= OcclusionAudit.Covers(faded, masks, px, py, null) != OcclusionAudit.Covers(faded, masks, px + 1f, py, null);
        }

        Assert.True(differs);
    }
}
