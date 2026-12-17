namespace Isopixel.Tests;

/// <summary>
/// Rules checked on the C# sources themselves (E1, docs/plans/E1-data-driven-content.md section 6): content is listed by
/// manifests, not by folder scans; removed types stay removed.
/// </summary>
public sealed class SourceRulesTests
{
    /// <summary>Every *.cs file under src/ and samples/ (build output excluded), as (repo-relative path, text).</summary>
    private static IEnumerable<(string Path, string Text)> Sources(params string[] roots)
    {
        foreach (var root in roots)
        {
            foreach (var path in Directory.EnumerateFiles(System.IO.Path.Combine(RepoRoot.Path, root), "*.cs", SearchOption.AllDirectories))
            {
                var relative = System.IO.Path.GetRelativePath(RepoRoot.Path, path).Replace('\\', '/');
                if (relative.Contains("/bin/", StringComparison.Ordinal) || relative.Contains("/obj/", StringComparison.Ordinal))
                    continue;
                yield return (relative, File.ReadAllText(path));
            }
        }
    }

    [Fact]
    public void ClosedKindEnumsStayRemoved()
    {
        var offenders = new List<string>();
        foreach (var (path, text) in Sources("src", "samples", "tests"))
        {
            if (path.EndsWith("SourceRulesTests.cs", StringComparison.Ordinal))
                continue;
            if (text.Contains("EntityKind", StringComparison.Ordinal) || text.Contains("TileKind", StringComparison.Ordinal))
                offenders.Add(path);
        }

        Assert.Empty(offenders);
    }

    [Fact]
    public void OnlyRuntimeAndRenderUseGlfw()
    {
        // Games and modules read input through Isopixel.Runtime's actions; the Vulkan surface needs the window in Render.
        var offenders = new List<string>();
        foreach (var (path, text) in Sources("src", "samples", "tests"))
        {
            if (path.StartsWith("src/Isopixel.Runtime/", StringComparison.Ordinal) || path.StartsWith("src/Isopixel.Render/", StringComparison.Ordinal)
                || path.EndsWith("SourceRulesTests.cs", StringComparison.Ordinal))
                continue;
            if (text.Contains("Brutal.GlfwApi", StringComparison.Ordinal) || text.Contains("GlfwKey", StringComparison.Ordinal))
                offenders.Add(path);
        }

        Assert.Empty(offenders);
    }

    [Fact]
    public void ContentIsNotFoundByScanningFolders()
    {
        var offenders = new List<string>();
        foreach (var (path, text) in Sources("src", "samples"))
        {
            if (text.Contains("Directory.GetFiles", StringComparison.Ordinal) || text.Contains("Directory.EnumerateFiles", StringComparison.Ordinal))
                offenders.Add(path);
        }

        Assert.Empty(offenders);
    }
}
