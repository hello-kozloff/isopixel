using Isopixel.Core.Atlas;

namespace Isopixel.Tests.Core;

public sealed class ShelfPackerTests
{
    [Fact]
    public void RectanglesNeverOverlapAndStayInsidePages()
    {
        var packer = new ShelfPacker(256, 32);
        var placed = new List<AtlasRect>();
        for (var i = 0; i < 300; i++)
        {
            var w = 8 + i * 7 % 40;
            var h = 8 + i * 13 % 50;
            Assert.True(packer.TryPack(w, h, out var rect));
            Assert.InRange(rect.X, 1, 256);
            Assert.InRange(rect.X + rect.Width, 1, 255);
            Assert.InRange(rect.Y + rect.Height, 1, 255);
            placed.Add(rect);
        }

        for (var i = 0; i < placed.Count; i++)
        {
            for (var j = i + 1; j < placed.Count; j++)
            {
                var a = placed[i];
                var b = placed[j];
                if (a.Page != b.Page)
                    continue;
                var apart =
                    a.X + a.Width + ShelfPacker.GUTTER <= b.X
                    || b.X + b.Width + ShelfPacker.GUTTER <= a.X
                    || a.Y + a.Height + ShelfPacker.GUTTER <= b.Y
                    || b.Y + b.Height + ShelfPacker.GUTTER <= a.Y;
                Assert.True(apart, $"{a} overlaps {b}");
            }
        }
    }

    [Fact]
    public void ReportsFullWhenPageBudgetIsSpent()
    {
        var packer = new ShelfPacker(64, 1);
        Assert.True(packer.TryPack(60, 60, out _));
        Assert.False(packer.TryPack(60, 60, out _));
    }

    [Fact]
    public void RejectsRectangleLargerThanPage()
    {
        var packer = new ShelfPacker(64, 1);
        Assert.Throws<ArgumentOutOfRangeException>(() => packer.TryPack(64, 8, out _));
    }

    [Fact]
    public void IsDeterministic()
    {
        static List<AtlasRect> Run()
        {
            var packer = new ShelfPacker(128, 4);
            var list = new List<AtlasRect>();
            for (var i = 0; i < 60; i++)
            {
                packer.TryPack(10 + i % 17, 10 + i % 11, out var rect);
                list.Add(rect);
            }
            return list;
        }

        Assert.Equal(Run(), Run());
    }
}
