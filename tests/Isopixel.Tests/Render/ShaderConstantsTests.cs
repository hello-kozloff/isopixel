using System.Globalization;
using System.Text.RegularExpressions;
using Isopixel.Core.Iso;
using Isopixel.Render;

namespace Isopixel.Tests.Render;

/// <summary>The constants of Shaders/constants.glsl must equal the C# ones the CPU replicas (SeeThroughHole, OcclusionAudit) use.</summary>
public sealed partial class ShaderConstantsTests
{
    [GeneratedRegex(@"^const\s+(float|int)\s+(\w+)\s*=\s*([-0-9.]+)\s*;", RegexOptions.Multiline)]
    private static partial Regex Constant();

    [Fact]
    public void ShaderConstantsMatchTheCSharpOnes()
    {
        var text = File.ReadAllText(Path.Combine(RepoRoot.Path, "src", "Isopixel.Render", "Shaders", "constants.glsl"));
        var values = Constant().Matches(text).ToDictionary(m => m.Groups[2].Value, m => double.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture));
        var expected = new Dictionary<string, double>
        {
            ["TILE_HEIGHT"] = IsoProjection.TILE_HEIGHT,
            ["LEVEL_HEIGHT"] = IsoProjection.LEVEL_HEIGHT,
            ["DEPTH_PER_DIAGONAL"] = IsoProjection.DEPTH_PER_DIAGONAL,
            ["HALF_LEVEL_DEPTH"] = SeeThroughHole.HALF_LEVEL_DEPTH,
            ["CUT_BASE_OFFSET"] = SpriteInstance.CUT_BASE_OFFSET,
            ["TALL_SPRITE_PX"] = SeeThroughHole.TALL_SPRITE_PX,
            ["CHEST_HEIGHT"] = SeeThroughHole.CHEST_HEIGHT,
            ["BODY_HALF_WIDTH"] = SeeThroughHole.BODY_HALF_WIDTH,
            ["BODY_HEIGHT"] = SeeThroughHole.BODY_HEIGHT,
            ["HOLE_SOFT_START"] = SeeThroughHole.HOLE_SOFT_START,
            ["HOLE_DIAGONALS"] = SeeThroughHole.DIAGONALS,
            ["SIGHT_SIDE"] = SightMask.SIDE,
        };

        Assert.Equal(expected.Keys.Order(), values.Keys.Order());
        foreach (var (name, value) in expected)
            Assert.True(Math.Abs(values[name] - value) < 1e-4, $"{name}: shader {values[name]}, C# {value}");
    }

    [Fact]
    public void TheDefaultWallThicknessIsTheArtsSlab() =>
        Assert.Equal(SpriteInstance.CUT_BASE_OFFSET, Isopixel.Modules.CharacterVisibility.VisibilityTuning.WALL_THICKNESS);

    [Fact]
    public void EveryStageThatIncludesDeclaresTheExtension()
    {
        foreach (var path in Directory.GetFiles(Path.Combine(RepoRoot.Path, "src", "Isopixel.Render", "Shaders")))
        {
            var text = File.ReadAllText(path);
            if (text.Contains("#include", StringComparison.Ordinal) && !path.EndsWith(".glsl", StringComparison.Ordinal))
                Assert.Contains("#extension GL_GOOGLE_include_directive : require", text, StringComparison.Ordinal);
        }
    }
}
