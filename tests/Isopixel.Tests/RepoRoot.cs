namespace Isopixel.Tests;

internal static class RepoRoot
{
    private static readonly Lazy<string> _path = new(Find);

    public static string Path => _path.Value;

    /// <summary>The character sample's content (defs, test sprites, models), which several engine tests use as fixtures.</summary>
    public static string SampleAssets => System.IO.Path.Combine(Path, "samples", "Sample.Character", "assets");

    private static string Find()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(System.IO.Path.Combine(dir.FullName, "Isopixel.slnx")))
                return dir.FullName;
        }

        throw new InvalidOperationException("Isopixel.slnx not found above " + AppContext.BaseDirectory);
    }
}
