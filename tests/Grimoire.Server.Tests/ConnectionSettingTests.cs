using System.Text.RegularExpressions;
using Grimoire.Server.Configuration;

namespace Grimoire.Server.Tests;

/// <summary>
/// The application has one database and two credentials for it: the web role's
/// <c>Platform</c> connection and the migration role's <c>PlatformMigrations</c>
/// connection. No code reads any other connection setting, so there is no inspection or
/// second database connection.
/// </summary>
public sealed partial class ConnectionSettingTests
{
    [Fact]
    public void TheServerReadsOnlyThePlatformConnectionSettings()
    {
        var source = Path.Combine(RepositoryRoot(), "src", "backend", "Grimoire.Server");
        var reads = Directory
            .EnumerateFiles(source, "*.cs", SearchOption.AllDirectories)
            .Where(static path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .SelectMany(static path => ConnectionRead().Matches(File.ReadAllText(path)).Select(match => match.Groups["name"].Value))
            .ToHashSet(StringComparer.Ordinal);

        Assert.Equal(
            ["PlatformConnectionName", "PlatformMigrationsConnectionName"],
            reads.Order(StringComparer.Ordinal));
        Assert.Equal("Platform", PersistenceConfiguration.PlatformConnectionName);
        Assert.Equal("PlatformMigrations", PersistenceConfiguration.PlatformMigrationsConnectionName);
    }

    [Fact]
    public void ShippedSettingsNameOnlyThePlatformConnection()
    {
        var settings = File.ReadAllText(Path.Combine(RepositoryRoot(), "src", "backend", "Grimoire.Server", "appsettings.json"));
        using var document = System.Text.Json.JsonDocument.Parse(settings);
        var names = document.RootElement.GetProperty("ConnectionStrings").EnumerateObject().Select(static property => property.Name);

        Assert.Equal(["Platform"], names);
    }

    /// <summary>A <c>GetConnectionString</c> call and the argument it passes.</summary>
    [GeneratedRegex("""GetConnectionString\(\s*(?:PersistenceConfiguration\.)?(?<name>[^)\s]+)\s*\)""")]
    private static partial Regex ConnectionRead();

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
