namespace Grimoire.GameRules.Tests.Architecture;

internal static class RepositoryPaths
{
    public static string Root { get; } = FindRoot();

    public static string LibraryDirectory => Path.Combine(Root, "src", "backend", "Grimoire.GameRules");

    public static string LibraryProject => Path.Combine(LibraryDirectory, "Grimoire.GameRules.csproj");

    public static string TestDirectory => Path.Combine(Root, "tests", "Grimoire.GameRules.Tests");

    public static string PublicSurface => Path.Combine(TestDirectory, "PublicSurface.txt");

    public static string SourceProbes => Path.Combine(TestDirectory, "SourceProbes");

    public static string ServerTestDirectory => Path.Combine(Root, "tests", "Grimoire.Server.Tests");

    /// <summary>Every C# source file under <paramref name="directory"/>, build output excluded.</summary>
    public static IEnumerable<string> SourceFiles(string directory) =>
        Directory.EnumerateFiles(directory, "*.cs", SearchOption.AllDirectories)
            .Where(path => !IsBuildOutput(directory, path))
            .Order(StringComparer.Ordinal);

    public static bool IsBuildOutput(string directory, string path)
    {
        var relative = Path.GetRelativePath(directory, path);
        return relative.StartsWith($"bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal) ||
               relative.StartsWith($"obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal);
    }

    public static string Relative(string path) => Path.GetRelativePath(Root, path).Replace('\\', '/');

    private static string FindRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "src", "backend", "Grimoire.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException("The repository root was not found above the test output directory.");
    }
}
