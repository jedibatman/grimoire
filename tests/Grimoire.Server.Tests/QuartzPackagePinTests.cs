using System.Xml.Linq;

namespace Grimoire.Server.Tests;

/// <summary>
/// The scheduler dependency stays exactly as the ingestion design pins it: <c>Quartz</c>
/// at 4.7.3, centrally, and none of the 4.x companion packages, which ship empty because
/// their code moved into <c>Quartz</c> (migrate-catalog-ingestion-operations design
/// Decision 2). Every MSBuild file in the backend and test trees is checked (project files,
/// <c>Directory.Packages.props</c>, and <c>Directory.Build.*</c>), through <c>Include</c> and
/// <c>Update</c> items and <c>Version</c> or <c>VersionOverride</c> attributes or metadata, so
/// no file can reintroduce a companion or move Quartz off its pin.
/// </summary>
public sealed class QuartzPackagePinTests
{
    private static readonly string[] EmptyCompanionPackages =
    [
        "Quartz.Extensions.DependencyInjection",
        "Quartz.Extensions.Hosting",
        "Quartz.Serialization.SystemTextJson"
    ];

    [Fact]
    public void QuartzIsPinnedCentrallyAtExactly473()
    {
        var pins = PackageVersions(Path.Combine(RepositoryRoot(), "src", "backend", "Directory.Packages.props"));

        Assert.Equal("4.7.3", Assert.Single(pins, static pin => pin.Name == "Quartz").Version);
    }

    [Fact]
    public void NoProjectOrPinReferencesAnEmptyCompanionPackage()
    {
        foreach (var (file, item) in PackageItems())
        {
            foreach (var companion in EmptyCompanionPackages)
            {
                Assert.False(
                    string.Equals(item.Name, companion, StringComparison.OrdinalIgnoreCase),
                    $"{file} {item.Element} names the empty companion package {companion}.");
            }
        }
    }

    /// <summary>
    /// Only the central pin gives Quartz a version: no other file pins it, overrides it with
    /// <c>VersionOverride</c>, or sets a version through an <c>Update</c> item, as an attribute or
    /// as child metadata, including <c>Directory.Build.*</c> files.
    /// </summary>
    [Fact]
    public void NoFileButTheCentralPinGivesQuartzAVersion()
    {
        var central = Path.GetFullPath(Path.Combine(RepositoryRoot(), "src", "backend", "Directory.Packages.props"));
        var quartzItems = PackageItems()
            .Where(static entry => entry.Item.Name.StartsWith("Quartz", StringComparison.OrdinalIgnoreCase))
            .ToArray();

        Assert.Contains(quartzItems, entry => entry.File == central && entry.Item.Element == "PackageVersion");
        foreach (var (file, item) in quartzItems)
        {
            Assert.False(item.VersionOverride, $"{file} sets VersionOverride on {item.Name}.");
            if (file != central)
            {
                Assert.False(item.Version, $"{file} gives {item.Name} a version outside the central pin.");
                Assert.NotEqual("PackageVersion", item.Element);
            }
        }
    }

    [Theory]
    [InlineData("""<Project><ItemGroup><PackageReference Include="Quartz" VersionOverride="4.8.0" /></ItemGroup></Project>""")]
    [InlineData("""<Project><ItemGroup><PackageReference Include="Quartz"><VersionOverride>4.8.0</VersionOverride></PackageReference></ItemGroup></Project>""")]
    [InlineData("""<Project><ItemGroup><PackageVersion Update="Quartz" Version="4.8.0" /></ItemGroup></Project>""")]
    [InlineData("""<Project><ItemGroup><PackageReference Update="quartz.extensions.hosting" /></ItemGroup></Project>""")]
    [InlineData("""<Project><ItemGroup><GlobalPackageReference Include="Quartz" Version="4.8.0" /></ItemGroup></Project>""")]
    public void TheScanSeesEveryWayToNameOrVersionAPackage(string project)
    {
        var item = Assert.Single(ReadItems(XDocument.Parse(project)));
        Assert.StartsWith("quartz", item.Name, StringComparison.OrdinalIgnoreCase);
        Assert.True(item.Version || item.VersionOverride || item.Name.Contains('.', StringComparison.Ordinal));
    }

    /// <summary>
    /// Every package item in every MSBuild file of the backend and test trees: project files,
    /// <c>Directory.Packages.props</c>, <c>Directory.Build.props</c> and <c>.targets</c>, and any
    /// other <c>.props</c> or <c>.targets</c>, outside <c>bin</c> and <c>obj</c>.
    /// </summary>
    private static List<(string File, PackageItem Item)> PackageItems()
    {
        var root = RepositoryRoot();
        var files = new[] { Path.Combine(root, "src", "backend"), Path.Combine(root, "tests") }
            .SelectMany(static directory => Directory.EnumerateFiles(directory, "*.*", SearchOption.AllDirectories))
            .Where(static path => Path.GetExtension(path) is ".csproj" or ".props" or ".targets")
            .Where(static path => !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Select(Path.GetFullPath)
            .ToArray();

        Assert.NotEmpty(files);
        Assert.Contains(files, static file => Path.GetFileName(file) == "Directory.Build.props");
        return [.. files.SelectMany(static file => ReadItems(XDocument.Load(file)).Select(item => (file, item)))];
    }

    private static IEnumerable<PackageItem> ReadItems(XDocument document) =>
        document.Descendants()
            .Where(static element => element.Name.LocalName is "PackageVersion" or "PackageReference" or "GlobalPackageReference")
            .Select(static element => new PackageItem(
                element.Name.LocalName,
                ((string?)element.Attribute("Include") ?? (string?)element.Attribute("Update") ?? string.Empty).Trim(),
                element.Attribute("Version") is not null || element.Elements().Any(static child => child.Name.LocalName == "Version"),
                element.Attribute("VersionOverride") is not null
                    || element.Elements().Any(static child => child.Name.LocalName == "VersionOverride")));

    private sealed record PackageItem(string Element, string Name, bool Version, bool VersionOverride);

    private static (string Name, string? Version)[] PackageVersions(string path) =>
        [.. XDocument.Load(path).Descendants()
            .Where(static element => element.Name.LocalName == "PackageVersion")
            .Select(static element => ((string)element.Attribute("Include")!, (string?)element.Attribute("Version")))];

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
