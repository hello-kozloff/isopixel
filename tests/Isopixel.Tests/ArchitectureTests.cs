using System.Reflection;
using System.Xml.Linq;

namespace Isopixel.Tests;

/// <summary>
/// Enforces the layout of docs/adr/0008 from the project files themselves, so the rules hold even before an assembly uses anything
/// from its references: every project under src/, samples/ and tests/ is classified (engine, module, sample, tests), its references
/// stay within its row of the allowed table (tools under tools/ reference no engine project), the module graph is acyclic, headless projects stay headless and deterministic, and the
/// runtime owns the BRUTAL splash.
/// </summary>
public sealed class ArchitectureTests
{
    private enum Kind
    {
        Engine,
        Module,
        Sample,
        Tests,
        Tool,
    }

    private static readonly string[] _engine = ["Isopixel.Core", "Isopixel.World", "Isopixel.Sim", "Isopixel.Persistence", "Isopixel.Render", "Isopixel.Runtime"];

    private static readonly string[] _modules =
    [
        "Isopixel.Modules.CharacterCamera",
        "Isopixel.Modules.FogOfWar",
        "Isopixel.Modules.BuildingInteriors",
        "Isopixel.Modules.CharacterVisibility",
        "Isopixel.Modules.Items",
        "Isopixel.Modules.BuildingInteriors.Render",
        "Isopixel.Modules.FogOfWar.Render",
        "Isopixel.Modules.CharacterVisibility.Render",
        "Isopixel.Modules.Items.Render",
    ];

    /// <summary>Upper bound of each project's references (docs/plans/E0-engine-sample-split.md, 2.1 and 2.3).</summary>
    private static readonly Dictionary<string, string[]> _allowed = new()
    {
        ["Isopixel.Core"] = [],
        ["Isopixel.World"] = ["Isopixel.Core"],
        ["Isopixel.Sim"] = ["Isopixel.Core", "Isopixel.World"],
        ["Isopixel.Persistence"] = ["Isopixel.Core", "Isopixel.World", "Isopixel.Sim"],
        ["Isopixel.Render"] = ["Isopixel.Core", "Isopixel.World", "Isopixel.Sim"],
        ["Isopixel.Runtime"] = ["Isopixel.Core", "Isopixel.World", "Isopixel.Sim", "Isopixel.Persistence", "Isopixel.Render"],

        ["Isopixel.Modules.CharacterCamera"] = ["Isopixel.Core"],
        ["Isopixel.Modules.FogOfWar"] = ["Isopixel.Core", "Isopixel.World"],
        ["Isopixel.Modules.BuildingInteriors"] = ["Isopixel.Core", "Isopixel.World"],
        ["Isopixel.Modules.CharacterVisibility"] = ["Isopixel.Core", "Isopixel.World", "Isopixel.Modules.FogOfWar", "Isopixel.Modules.BuildingInteriors"],
        ["Isopixel.Modules.Items"] = ["Isopixel.Core", "Isopixel.World", "Isopixel.Sim"],
        ["Isopixel.Modules.BuildingInteriors.Render"] = ["Isopixel.Core", "Isopixel.World", "Isopixel.Render", "Isopixel.Modules.BuildingInteriors"],
        ["Isopixel.Modules.FogOfWar.Render"] =
            ["Isopixel.Core", "Isopixel.World", "Isopixel.Render", "Isopixel.Modules.FogOfWar", "Isopixel.Modules.BuildingInteriors", "Isopixel.Modules.CharacterVisibility"],
        ["Isopixel.Modules.CharacterVisibility.Render"] =
        [
            "Isopixel.Core", "Isopixel.World", "Isopixel.Sim", "Isopixel.Render", "Isopixel.Modules.CharacterVisibility", "Isopixel.Modules.BuildingInteriors",
            "Isopixel.Modules.BuildingInteriors.Render", "Isopixel.Modules.FogOfWar", "Isopixel.Modules.FogOfWar.Render",
        ],
        ["Isopixel.Modules.Items.Render"] = ["Isopixel.Core", "Isopixel.World", "Isopixel.Sim", "Isopixel.Render", "Isopixel.Modules.Items"],

        ["Sample.Character.Sim"] = ["Isopixel.Core", "Isopixel.World", "Isopixel.Sim", "Isopixel.Modules.Items"],
        ["Sample.Character"] = [.. _engine, .. _modules, "Sample.Character.Sim"],

        ["Isopixel.Tests"] = [.. _engine, .. _modules],

        // Developer tools speak the engine's wire protocols only (the probe client, ADR 0012): no engine project.
        ["Isopixel.Probe"] = [],
        ["Sample.Character.Tests"] = [.. _engine, .. _modules, "Sample.Character.Sim"],
    };

    /// <summary>Headless projects: no Vulkan, GLFW or ImGui, and deterministic (Persistence keeps its exemption from the bans).</summary>
    private static readonly string[] _headless =
    [
        "Isopixel.Core", "Isopixel.World", "Isopixel.Sim", "Isopixel.Persistence",
        "Isopixel.Modules.CharacterCamera", "Isopixel.Modules.FogOfWar", "Isopixel.Modules.BuildingInteriors", "Isopixel.Modules.CharacterVisibility",
        "Isopixel.Modules.Items", "Sample.Character.Sim",
    ];

    private static readonly string[] _notDeterministic = ["Isopixel.Persistence"];

    /// <summary>The only engine projects that may use presentation packages.</summary>
    private static readonly string[] _presentationEngine = ["Isopixel.Render", "Isopixel.Runtime"];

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

    private static readonly Lazy<Dictionary<string, (Kind Kind, XDocument Project)>> _projects = new(Discover);

    private static Dictionary<string, (Kind Kind, XDocument Project)> Projects => _projects.Value;

    [Fact]
    public void EveryProjectIsClassifiedAndHasAReferenceRule()
    {
        Assert.Equal(_allowed.Keys.Order(StringComparer.Ordinal), Projects.Keys.Order(StringComparer.Ordinal));
        foreach (var name in _engine)
            Assert.Equal(Kind.Engine, Projects[name].Kind);
        foreach (var name in _modules)
            Assert.Equal(Kind.Module, Projects[name].Kind);
    }

    [Fact]
    public void ProjectReferencesStayWithinTheirRule()
    {
        foreach (var (name, allowed) in _allowed)
        {
            var forbidden = References(name).Except(allowed).ToArray();
            Assert.True(forbidden.Length == 0, $"{name} must not reference {string.Join(", ", forbidden)}");
        }
    }

    [Fact]
    public void EngineReferencesNoModuleOrSampleAndModulesReferenceNoSample()
    {
        foreach (var (name, (kind, _)) in Projects)
        {
            if (kind is not (Kind.Engine or Kind.Module))
                continue;
            foreach (var reference in References(name))
            {
                var target = Projects[reference].Kind;
                Assert.False(target == Kind.Sample, $"{name} must not reference the sample project {reference}");
                Assert.False(kind == Kind.Engine && target != Kind.Engine, $"engine project {name} must not reference {reference}");
            }
        }
    }

    [Fact]
    public void ModuleGraphIsAcyclic()
    {
        // Kahn's algorithm over the module-to-module references.
        var incoming = _modules.ToDictionary(m => m, m => References(m).Count(r => Projects[r].Kind == Kind.Module));
        var ready = new Queue<string>(incoming.Where(p => p.Value == 0).Select(p => p.Key).Order(StringComparer.Ordinal));
        var sorted = new List<string>();
        while (ready.TryDequeue(out var module))
        {
            sorted.Add(module);
            foreach (var other in _modules.Where(m => References(m).Contains(module)))
            {
                if (--incoming[other] == 0)
                    ready.Enqueue(other);
            }
        }

        Assert.True(sorted.Count == _modules.Length, "module references form a cycle among " + string.Join(", ", _modules.Except(sorted)));
    }

    [Fact]
    public void HeadlessProjectsReferenceNoPresentationPackageAndAreDeterministic()
    {
        foreach (var name in _headless)
        {
            var forbidden = PresentationPackages(name);
            Assert.True(forbidden.Length == 0, $"{name} must stay headless but references {string.Join(", ", forbidden)}");
            if (_notDeterministic.Contains(name))
                continue;
            var flag = Projects[name].Project.Descendants("IsopixelDeterministic").SingleOrDefault()?.Value;
            Assert.True(flag == "true", $"{name} must set <IsopixelDeterministic>true</IsopixelDeterministic>");
        }
    }

    [Fact]
    public void EngineTestsReferenceNoSample()
    {
        Assert.DoesNotContain(References("Isopixel.Tests"), r => Projects[r].Kind == Kind.Sample);
    }

    [Fact]
    public void OnlyRenderAndRuntimeUsePresentationPackagesAmongEngineProjects()
    {
        foreach (var name in _engine.Except(_presentationEngine))
            Assert.Empty(PresentationPackages(name));
    }

    [Fact]
    public void RuntimeOwnsTheSplashAndOnlyNoSplashSkipsIt()
    {
        // BRUTAL licence 2.2: the logo shows before gameplay. The asset ships with the runtime, and HostOptions.NoSplash
        // (development and automation) is the only public way around it.
        Assert.True(File.Exists(Path.Combine(RepoRoot.Path, "src", "Isopixel.Runtime", "assets", "brand", "LOGO_BRUTAL_WHT.png")));
        const BindingFlags all = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        var members = typeof(Runtime.GameHost).Assembly.GetExportedTypes()
            .SelectMany(t => t.GetMembers(all).Select(m => (Type: t, Member: m)))
            .Where(p => p.Member is not MethodInfo { IsSpecialName: true })
            .Where(p => p.Member.Name.Contains("splash", StringComparison.OrdinalIgnoreCase) || p.Type.Name.Contains("splash", StringComparison.OrdinalIgnoreCase))
            .Select(p => p.Type.Name + "." + p.Member.Name)
            .ToArray();
        Assert.Equal(["HostOptions.NoSplash"], members);
    }

    private static string[] References(string project) =>
        Projects[project].Project
            .Descendants("ProjectReference")
            .Select(r => Path.GetFileNameWithoutExtension(r.Attribute("Include")!.Value))
            .ToArray();

    private static string[] PresentationPackages(string project) =>
        Projects[project].Project
            .Descendants("PackageReference")
            .Select(p => p.Attribute("Include")!.Value)
            .Where(p => _presentationPackagePrefixes.Any(prefix => p.StartsWith(prefix, StringComparison.Ordinal)))
            .ToArray();

    private static Dictionary<string, (Kind, XDocument)> Discover()
    {
        var projects = new Dictionary<string, (Kind, XDocument)>();
        foreach (var root in new[] { "src", "samples", "tests", "tools" })
        {
            foreach (var path in Directory.EnumerateFiles(Path.Combine(RepoRoot.Path, root), "*.csproj", SearchOption.AllDirectories))
            {
                var name = Path.GetFileNameWithoutExtension(path);
                var kind = root switch
                {
                    "src" when name.StartsWith("Isopixel.Modules.", StringComparison.Ordinal) => Kind.Module,
                    "src" => Kind.Engine,
                    "samples" => Kind.Sample,
                    "tools" => Kind.Tool,
                    _ => Kind.Tests,
                };
                projects.Add(name, (kind, XDocument.Load(path)));
            }
        }

        return projects;
    }
}
