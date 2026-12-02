namespace Grimoire.Server.Tests.Catalog;

/// <summary>
/// The browser fixture manifest under <c>tests/Fixtures/playtest/e2e-seed</c> is for the two browser
/// playtest servers only. The image and the production configuration never name its directory, and
/// only the browser stack support points <c>Catalog__SeedDirectory</c> at it.
/// </summary>
public sealed class BrowserFixtureManifestConfigurationTests
{
    private const string FixtureDirectoryName = "e2e-seed";

    [Fact]
    public void NoImageOrProductionConfigurationNamesTheFixtureManifestDirectory()
    {
        var root = RepositoryRoot();
        string[] files =
        [
            "Dockerfile",
            .. Directory.GetFiles(root, "compose*.yml").Select(path => Path.GetFileName(path)),
            .. Directory.GetFiles(Path.Combine(root, "src", "backend", "Grimoire.Server"), "appsettings*.json")
                .Select(path => Path.GetRelativePath(root, path)),
        ];

        Assert.Contains("compose.yml", files);
        Assert.Contains(Path.Combine("src", "backend", "Grimoire.Server", "appsettings.json"), files);
        Assert.All(files, file => Assert.DoesNotContain(FixtureDirectoryName, File.ReadAllText(Path.Combine(root, file)), StringComparison.Ordinal));
    }

    [Fact]
    public void OnlyTheBrowserStackSupportNamesTheFixtureManifestDirectory()
    {
        var root = RepositoryRoot();
        var frontend = Path.Combine(root, "src", "frontend");
        var namers = Directory.EnumerateFiles(frontend, "*.*", SearchOption.AllDirectories)
            .Where(static path => !path.Contains($"{Path.DirectorySeparatorChar}node_modules{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !path.Contains($"{Path.DirectorySeparatorChar}dist{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && (path.EndsWith(".ts", StringComparison.Ordinal) || path.EndsWith(".mjs", StringComparison.Ordinal) || path.EndsWith(".json", StringComparison.Ordinal)))
            .Where(path => File.ReadAllText(path).Contains(FixtureDirectoryName, StringComparison.Ordinal))
            .Select(path => Path.GetRelativePath(root, path).Replace(Path.DirectorySeparatorChar, '/'));

        Assert.Equal(["src/frontend/e2e/support/stack.ts"], namers);
    }

    private static string RepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "src", "backend", "Directory.Packages.props")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException("The repository root was not found above the test output directory.");
    }
}
