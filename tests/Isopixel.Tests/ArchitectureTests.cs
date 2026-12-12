using System.Xml.Linq;

namespace Isopixel.Tests;

/// <summary>
/// Enforces the one-way assembly layering from the project files themselves, so the rule holds
/// even before an assembly uses anything from its references.
/// </summary>
public sealed class ArchitectureTests
{
    private static readonly Dictionary<string, string[]> _allowedProjectReferences = new()
    {
        ["Isopixel.Core"] = [],
        ["Isopixel.World"] = ["Isopixel.Core"],
        ["Isopixel.Sim"] = ["Isopixel.Core", "Isopixel.World"],
        ["Isopixel.Persistence"] = ["Isopixel.Core", "Isopixel.World", "Isopixel.Sim"],
        ["Isopixel.Render"] = ["Isopixel.Core", "Isopixel.World", "Isopixel.Sim"],
    };

    private static readonly string[] _headlessProjects = ["Isopixel.Core", "Isopixel.World", "Isopixel.Sim", "Isopixel.Persistence"];

    private static readonly string[] _presentationPackagePrefixes =
    [
        "Ahwoo.BRUTAL.Vulkan",
        "Ahwoo.BRUTAL.Glfw",
        "Ahwoo.BRUTAL.ImGui",
        "Ahwoo.BRUTAL.ImPlot",
        "Ahwoo.BRUTAL.OpenGl",
        "Ahwoo.BRUTAL.Sdl",
        "Ahwoo.BRUTAL.ShaderC",
        "Ahwoo.BRUTAL.Slang",
    ];

    private static readonly string[] _deterministicProjects = ["Isopixel.Core", "Isopixel.World", "Isopixel.Sim"];

    [Fact]
    public void EverySourceProjectHasALayeringRule()
    {
        var projects = Directory
            .GetDirectories(Path.Combine(RepoRoot.Path, "src"))
            .Select(Path.GetFileName)
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(_allowedProjectReferences.Keys.Order(StringComparer.Ordinal), projects);
    }

    [Fact]
    public void ProjectReferencesFollowLayering()
    {
        foreach (var (project, allowed) in _allowedProjectReferences)
        {
            var references = Load(project)
                .Descendants("ProjectReference")
                .Select(r => Path.GetFileNameWithoutExtension(r.Attribute("Include")!.Value))
                .ToArray();

            var forbidden = references.Except(allowed).ToArray();
            Assert.True(forbidden.Length == 0, $"{project} must not reference {string.Join(", ", forbidden)}");
        }
    }

    [Fact]
    public void HeadlessProjectsDoNotReferenceRenderingOrWindowingPackages()
    {
        foreach (var project in _headlessProjects)
        {
            var packages = Load(project).Descendants("PackageReference").Select(p => p.Attribute("Include")!.Value);
            var forbidden = packages
                .Where(p => _presentationPackagePrefixes.Any(prefix => p.StartsWith(prefix, StringComparison.Ordinal)))
                .ToArray();
            Assert.True(forbidden.Length == 0, $"{project} must stay headless but references {string.Join(", ", forbidden)}");
        }
    }

    [Fact]
    public void DeterministicProjectsOptIntoBannedApiAnalyzer()
    {
        foreach (var project in _deterministicProjects)
        {
            var flag = Load(project).Descendants("IsopixelDeterministic").SingleOrDefault()?.Value;
            Assert.True(flag == "true", $"{project} must set <IsopixelDeterministic>true</IsopixelDeterministic>");
        }
    }

    private static XDocument Load(string project) =>
        XDocument.Load(Path.Combine(RepoRoot.Path, "src", project, project + ".csproj"));
}
