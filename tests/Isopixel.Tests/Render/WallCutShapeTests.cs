using Isopixel.Render;
using Isopixel.World;

namespace Isopixel.Tests.Render;

/// <summary>The cutaway's shape on a wall (SpriteInstance.CutDistance, repeated by sprite.glsl): a stub inside a window with rounded ends.</summary>
public sealed class WallCutShapeTests
{
    private const float STUB = 10f;
    private const float RADIUS = 16f;

    private static float Distance(float x, float height) => SpriteInstance.CutDistance(x, height, STUB, RADIUS, 0f, 200f);

    [Fact]
    public void InTheMiddleEverythingAboveTheStubIsCut()
    {
        Assert.True(Distance(100f, STUB + 1f) < 0f);
        Assert.True(Distance(100f, 90f) < 0f);
        Assert.Equal(1f, Distance(100f, STUB - 1f), 3);
        Assert.Equal(0f, Distance(100f, STUB), 3);
    }

    [Fact]
    public void OutsideTheWindowTheWallStandsWhole()
    {
        Assert.True(Distance(-1f, 90f) > 0f);
        Assert.True(Distance(201f, 90f) > 0f);
    }

    [Fact]
    public void AtTheWindowsEndsTheCutRisesThroughAQuarterCircle()
    {
        // Above stub + radius the edge is vertical, right at the window's end.
        Assert.True(Distance(0.5f, STUB + RADIUS + 10f) < 0f);
        Assert.True(Distance(199.5f, STUB + RADIUS + 10f) < 0f);
        // Halfway into the corner the cut line stands r (1 - sqrt(3) / 2) above the stub.
        var rise = RADIUS * (1f - MathF.Sqrt(3f) / 2f);
        Assert.True(Distance(RADIUS / 2f, STUB + rise - 0.1f) > 0f);
        Assert.True(Distance(RADIUS / 2f, STUB + rise + 0.1f) < 0f);
        Assert.True(Distance(200f - RADIUS / 2f, STUB + rise + 0.1f) < 0f);
        // The corner keeps a little more wall than a square cut would.
        Assert.True(Distance(2f, STUB + 2f) > 0f);
    }

    [Fact]
    public void AZeroRadiusIsTheOldSquareCut()
    {
        Assert.True(SpriteInstance.CutDistance(0.5f, STUB + 0.5f, STUB, 0f, 0f, 200f) < 0f);
        Assert.Equal(2f, SpriteInstance.CutDistance(100f, STUB - 2f, STUB, 0f, 0f, 200f), 3);
    }

    [Fact]
    public void TheCapIsABandAsDeepAsTheSlabAboveTheCutLine()
    {
        // In the middle: a band CUT_BASE_OFFSET deep above the stub, removed above it.
        var inBand = STUB + SpriteInstance.CUT_BASE_OFFSET / 2f;
        var d = Distance(100f, inBand);
        Assert.True(SpriteInstance.CutCap(WallSlot.North, 100f, inBand, STUB, RADIUS, 0f, 200f, d));
        d = Distance(100f, STUB + SpriteInstance.CUT_BASE_OFFSET + 0.5f);
        Assert.False(SpriteInstance.CutCap(WallSlot.North, 100f, STUB + SpriteInstance.CUT_BASE_OFFSET + 0.5f, STUB, RADIUS, 0f, 200f, d));
        // Along the vertical edges: a north slab shows its end face at the window's left end only, a west slab at the right end only.
        var high = STUB + RADIUS + 20f;
        Assert.True(SpriteInstance.CutCap(WallSlot.North, 1f, high, STUB, RADIUS, 0f, 200f, Distance(1f, high)));
        Assert.False(SpriteInstance.CutCap(WallSlot.North, 199f, high, STUB, RADIUS, 0f, 200f, Distance(199f, high)));
        Assert.False(SpriteInstance.CutCap(WallSlot.West, 1f, high, STUB, RADIUS, 0f, 200f, Distance(1f, high)));
        Assert.True(SpriteInstance.CutCap(WallSlot.West, 199f, high, STUB, RADIUS, 0f, 200f, Distance(199f, high)));
    }

    [Fact]
    public void AnOpeningIsOutlinedOnePixelOutsideItsRectangle()
    {
        var opening = SpriteInstance.PackOpening(new WallOpening(0.25f, 0.75f, 36f, 80f));
        // A north face starts CUT_BASE_OFFSET left of its anchor: along 8..24 art px is anchor x + 6.4 .. 22.4.
        var off = SpriteInstance.CUT_BASE_OFFSET;
        Assert.True(SpriteInstance.OpeningOutline(opening, WallSlot.North, 0f, 8f - off - 0.5f, 50f), "left side");
        Assert.True(SpriteInstance.OpeningOutline(opening, WallSlot.North, 0f, 16f - off, 80.5f), "top");
        Assert.False(SpriteInstance.OpeningOutline(opening, WallSlot.North, 0f, 16f - off, 50f), "inside");
        Assert.False(SpriteInstance.OpeningOutline(opening, WallSlot.North, 0f, 16f - off, 83f), "above the frame");
        // A west face runs leftward from anchor x + CUT_BASE_OFFSET.
        Assert.True(SpriteInstance.OpeningOutline(opening, WallSlot.West, 0f, off - 8f + 0.5f, 50f), "west, its left end along the edge");
        Assert.False(SpriteInstance.OpeningOutline(0u, WallSlot.North, 0f, 8f - off - 0.5f, 50f), "no opening");
        Assert.False(SpriteInstance.OpeningOutline(opening, WallSlot.Post, 0f, 8f - off - 0.5f, 50f), "posts have none");
    }

    [Fact]
    public void SpanAndRadiusPackRoundTrip()
    {
        var span = SpriteInstance.PackCutSpan(-150f, 300f, 1000f);
        Assert.Equal((-150f, 300f), SpriteInstance.UnpackCutSpan(span, 1000f));
        var far = SpriteInstance.PackCutSpan(-1e9f, 1e9f, 0f);
        Assert.Equal(((float)short.MinValue, (float)short.MaxValue), SpriteInstance.UnpackCutSpan(far, 0f));
        var cut = SpriteInstance.PackCut(10, WallSlot.West, rim: true, radius: 20);
        Assert.Equal(10u, cut & 0xFF);
        Assert.Equal(WallSlot.West, SpriteInstance.CutSlot(cut));
        Assert.Equal(20u, SpriteInstance.CutRadius(cut));
        Assert.Equal(SpriteInstance.MAX_CUT_RADIUS, SpriteInstance.CutRadius(SpriteInstance.PackCut(10, WallSlot.West, rim: true, radius: 999)));
    }

    [Fact]
    public void IsCutAwayReadsTheSpriteLikeTheShader()
    {
        // A north wall anchored at (0, 0): the sprite is 64 x 128 with its anchor 32 px above its bottom centre.
        var s = new SpriteInstance { X = -32f, Y = -96f, Width = 64f, Height = 128f };
        s.Cut = SpriteInstance.PackCut(10, WallSlot.North, rim: true, radius: 16);
        s.CutSpan = SpriteInstance.PackCutSpan(-100f, 20f, 0f);
        var baseAt = (float x) => SpriteInstance.CutBase(WallSlot.North, 0f, 0f, x);
        Assert.True(SpriteInstance.IsCutAway(s, 5f, baseAt(5.5f) - 40f), "inside the window, above the stub");
        Assert.False(SpriteInstance.IsCutAway(s, 5f, baseAt(5.5f) - 5f), "the stub stays");
        Assert.False(SpriteInstance.IsCutAway(s, 25f, baseAt(25.5f) - 40f), "right of the window the wall stands");
        Assert.False(SpriteInstance.IsCutAway(s, 19f, baseAt(19.5f) - 12f), "the rounded corner keeps the wall near the window's end");
    }
}
