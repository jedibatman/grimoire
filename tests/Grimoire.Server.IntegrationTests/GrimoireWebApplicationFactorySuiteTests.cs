using Microsoft.AspNetCore.Mvc.Testing;

namespace Grimoire.Server.IntegrationTests;

/// <summary>
/// Keeps every hosted-<c>Program</c> test on <see cref="GrimoireWebApplicationFactory"/>,
/// so none can fall back to the checked-in development platform connection.
/// </summary>
public sealed class GrimoireWebApplicationFactorySuiteTests
{
    private const string FactoryFile = "GrimoireWebApplicationFactory.cs";
    private const string SuiteFile = "GrimoireWebApplicationFactorySuiteTests.cs";

    [Fact]
    public void NoOtherTypeDerivesFromTheProgramFactory()
    {
        var others = typeof(GrimoireWebApplicationFactorySuiteTests).Assembly
            .GetTypes()
            .Where(static type =>
                typeof(WebApplicationFactory<Program>).IsAssignableFrom(type) &&
                type != typeof(GrimoireWebApplicationFactory))
            .Select(static type => type.FullName)
            .ToArray();

        Assert.Empty(others);
    }

    [Fact]
    public void NoTestSourceConstructsAnotherProgramFactory()
    {
        var root = FindTestProjectDirectory();
        var offenders = Directory
            .EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Where(static path =>
                !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal) &&
                !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal) &&
                Path.GetFileName(path) != FactoryFile &&
                Path.GetFileName(path) != SuiteFile)
            .Where(static path => File.ReadAllText(path).Contains(
                "WebApplicationFactory<Program>",
                StringComparison.Ordinal))
            .Select(path => Path.GetRelativePath(root, path))
            .ToArray();

        Assert.Empty(offenders);
    }

    private static string FindTestProjectDirectory()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory);
             directory is not null;
             directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, "tests", "Grimoire.Server.IntegrationTests");
            if (File.Exists(Path.Combine(candidate, FactoryFile)))
            {
                return candidate;
            }
        }

        throw new InvalidOperationException("The integration test sources were not found.");
    }
}
