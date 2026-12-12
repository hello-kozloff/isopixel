using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Isopixel.Render;

namespace Isopixel.Tests.Render;

public sealed class SpriteInstanceLayoutTests
{
    [Fact]
    public void LayoutIsSixtyFourBytesWithCutAndCellAfterFlags()
    {
        Assert.Equal(SpriteInstance.SIZE, Marshal.SizeOf<SpriteInstance>());
        Assert.Equal(64, SpriteInstance.SIZE);
        Assert.Equal(44, (int)Marshal.OffsetOf<SpriteInstance>(nameof(SpriteInstance.Flags)));
        Assert.Equal(48, (int)Marshal.OffsetOf<SpriteInstance>(nameof(SpriteInstance.Cut)));
        Assert.Equal(52, (int)Marshal.OffsetOf<SpriteInstance>(nameof(SpriteInstance.Cell)));
    }

    [Fact]
    public void ShaderStructMatchesTheStd430Size()
    {
        var source = File.ReadAllText(Path.Combine(RepoRoot.Path, "src", "Isopixel.Render", "Shaders", "sprite.vert"));
        var body = Regex.Match(source, @"struct Sprite \{(?<body>[^}]*)\};").Groups["body"].Value;
        var size = 0;
        foreach (Match m in Regex.Matches(body, @"^\s*(?<type>vec2|vec4|float|uint)\s+\w+;", RegexOptions.Multiline))
        {
            var type = m.Groups["type"].Value;
            var bytes = type switch { "vec2" => 8, "vec4" => 16, _ => 4 };
            Assert.True(size % (type == "vec4" ? 16 : bytes) == 0, $"{type} misaligned at {size}");
            size += bytes;
        }

        Assert.Equal(SpriteInstance.SIZE, size);
    }

    [Fact]
    public void NewInstancesAreNotCut()
    {
        var s = new SpriteInstance { X = 1f };
        Assert.Equal(SpriteInstance.UNCUT, s.Cut);
        Assert.Equal(0u, s.Cell);
    }

    [Fact]
    public void CellPacksWrappedCoordinatesAndLevel()
    {
        var c = SpriteInstance.PackCell(-1, 4097, 3);
        Assert.Equal(4095u, c & 4095u);
        Assert.Equal(1u, (c >> 12) & 4095u);
        Assert.Equal(3u, (c >> 24) & 15u);
        Assert.NotEqual(0u, c >> 31);
    }
}
