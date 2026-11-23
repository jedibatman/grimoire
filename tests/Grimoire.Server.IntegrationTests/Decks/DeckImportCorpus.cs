namespace Grimoire.Server.IntegrationTests.Decks;

/// <summary>
/// The raw-byte parser corpus under <c>tests/Fixtures/decks/import-corpus</c>, found by walking
/// up from the test output directory as <c>PostgreSqlFixture.FixturePath</c> does. Files are
/// listed as the Phoenix reference lists them: regular files whose name does not start with a
/// dot, by corpus-relative path with <c>/</c> separators, in ordinal order.
/// </summary>
internal static class DeckImportCorpus
{
    private static readonly string[] CorpusPath = ["tests", "Fixtures", "decks", "import-corpus"];

    /// <summary>The repository root: the directory that holds <c>tests/Fixtures/decks/import-corpus</c>.</summary>
    public static string RepositoryRoot { get; } = FindRepositoryRoot();

    public static string Directory { get; } = Path.Combine([RepositoryRoot, .. CorpusPath]);

    /// <summary>Every corpus file's relative path, in ordinal order.</summary>
    public static IReadOnlyList<string> Files { get; } = ListFiles();

    public static byte[] Read(string relativePath) =>
        File.ReadAllBytes(Path.Combine([Directory, .. relativePath.Split('/')]));

    private static string FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory);
             directory is not null;
             directory = directory.Parent)
        {
            if (System.IO.Directory.Exists(Path.Combine([directory.FullName, .. CorpusPath])))
            {
                return directory.FullName;
            }
        }

        throw new DirectoryNotFoundException("Could not find tests/Fixtures/decks/import-corpus above the test output directory.");
    }

    private static string[] ListFiles()
    {
        var root = Path.Combine([FindRepositoryRoot(), .. CorpusPath]);
        return System.IO.Directory
            .EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Where(static path => !Path.GetFileName(path).StartsWith('.'))
            .Select(path => Path.GetRelativePath(root, path).Replace(Path.DirectorySeparatorChar, '/'))
            .Order(StringComparer.Ordinal)
            .ToArray();
    }
}
