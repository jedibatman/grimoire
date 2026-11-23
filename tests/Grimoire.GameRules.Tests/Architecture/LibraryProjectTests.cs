using System.Text.RegularExpressions;
using System.Xml.Linq;
using Grimoire.GameRules.Engine;

namespace Grimoire.GameRules.Tests.Architecture;

/// <summary>
/// The library's reference and analyzer rules: no package or project references,
/// shared-framework assemblies only, and no weakening of the analyzers.
/// </summary>
public sealed partial class LibraryProjectTests
{
    private static readonly string[] CultureRules = ["CA1304", "CA1305", "CA1309", "CA1310", "CA1311"];

    /// <summary>MSBuild properties that would weaken or redefine analyzer severities in the library project.</summary>
    private static readonly string[] WeakeningProperties =
    [
        "NoWarn", "WarningsNotAsErrors", "TreatWarningsAsErrors", "CodeAnalysisTreatWarningsAsErrors", "RunAnalyzers",
        "RunAnalyzersDuringBuild", "EnableNETAnalyzers", "EnforceCodeStyleInBuild",
    ];

    [Fact]
    public void LibraryProjectHasNoPackageOrProjectReferences()
    {
        var project = XDocument.Load(RepositoryPaths.LibraryProject);
        var references = project.Descendants()
            .Where(static element => element.Name.LocalName is "PackageReference" or "ProjectReference" or "Reference")
            .Select(static element => $"{element.Name.LocalName} {(string?)element.Attribute("Include")}");

        Assert.Empty(references);
    }

    [Fact]
    public void LibraryReferencesOnlySharedFrameworkAssemblies()
    {
        var frameworkDirectory = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        Assert.Contains("Microsoft.NETCore.App", frameworkDirectory, StringComparison.Ordinal);

        var scan = MetadataScanner.Scan(typeof(RulesContract).Assembly.Location, static _ => false, sweepTables: false);
        Assert.NotEmpty(scan.AssemblyReferences);
        Assert.Empty(scan.AssemblyReferences.Where(name => !File.Exists(Path.Combine(frameworkDirectory, $"{name}.dll"))));
    }

    [Fact]
    public void LibraryProjectRaisesTheCultureRulesToErrors()
    {
        var project = XDocument.Load(RepositoryPaths.LibraryProject);
        var configs = project.Descendants()
            .Where(static element => element.Name.LocalName == "GlobalAnalyzerConfigFiles")
            .Select(static element => (string?)element.Attribute("Include") ?? string.Empty)
            .ToArray();
        Assert.Equal(["CultureRules.globalconfig"], configs);

        var entries = ConfigEntries(Path.Combine(RepositoryPaths.LibraryDirectory, "CultureRules.globalconfig"));
        foreach (var rule in CultureRules)
        {
            Assert.Contains($"dotnet_diagnostic.{rule}.severity=error", entries);
        }
    }

    [Fact]
    public void NoSourceOrBuildFileWeakensTheAnalyzers()
    {
        var violations = new List<string>();
        var project = XDocument.Load(RepositoryPaths.LibraryProject);
        violations.AddRange(project.Descendants()
            .Where(static element => WeakeningProperties.Contains(element.Name.LocalName, StringComparer.Ordinal) ||
                element.Name.LocalName.StartsWith("AnalysisLevel", StringComparison.Ordinal) ||
                element.Name.LocalName.StartsWith("AnalysisMode", StringComparison.Ordinal))
            .Select(static element => $"Grimoire.GameRules.csproj sets {element.Name.LocalName}"));

        foreach (var buildFile in BuildFilesThatApply())
        {
            var document = XDocument.Load(buildFile);
            violations.AddRange(document.Descendants()
                .Where(static element => element.Name.LocalName is "NoWarn" or "WarningsNotAsErrors" ||
                    (element.Name.LocalName == "TreatWarningsAsErrors" && element.Value.Trim() != "true"))
                .Select(element => $"{RepositoryPaths.Relative(buildFile)} sets {element.Name.LocalName}"));
        }

        foreach (var config in AnalyzerConfigsThatApply())
        {
            violations.AddRange(ConfigWeakening(config));
        }

        foreach (var source in RepositoryPaths.SourceFiles(RepositoryPaths.LibraryDirectory))
        {
            violations.AddRange(SourceWeakening(source));
        }

        Assert.NotEmpty(AnalyzerConfigsThatApply());
        Assert.Empty(violations);
    }

    [Fact]
    public void WeakeningScanReportsExactlyTheProbeEntries()
    {
        var config = Path.Combine(RepositoryPaths.SourceProbes, "AnalyzerWeakening.globalconfig.probe");
        var source = Path.Combine(RepositoryPaths.SourceProbes, "AnalyzerWeakening.cs.probe");
        var probe = "tests/Grimoire.GameRules.Tests/SourceProbes/";

        Assert.Equal(
            [
                $"{probe}AnalyzerWeakening.globalconfig.probe sets dotnet_diagnostic.CA1305.severity=suggestion",
                $"{probe}AnalyzerWeakening.globalconfig.probe sets dotnet_analyzer_diagnostic.category-Globalization.severity=warning",
                $"{probe}AnalyzerWeakening.globalconfig.probe sets dotnet_code_quality.CA1305.excluded_symbol_names=Format",
            ],
            ConfigWeakening(config));
        Assert.Equal(
            [
                $"{probe}AnalyzerWeakening.cs.probe has #pragma warning disable",
                $"{probe}AnalyzerWeakening.cs.probe has SuppressMessage",
            ],
            SourceWeakening(source));
    }

    /// <summary>
    /// Entries of one analyzer config that weaken analysis: a <c>dotnet_diagnostic</c> or
    /// <c>dotnet_analyzer_diagnostic</c> severity below error, and any <c>dotnet_code_quality</c> option.
    /// </summary>
    internal static string[] ConfigWeakening(string config) =>
    [
        .. ConfigEntries(config)
            .Where(static entry =>
                ((entry.StartsWith("dotnet_diagnostic.", StringComparison.Ordinal) ||
                  entry.StartsWith("dotnet_analyzer_diagnostic.", StringComparison.Ordinal)) &&
                 entry.Contains(".severity=", StringComparison.Ordinal) &&
                 !entry.EndsWith("=error", StringComparison.Ordinal)) ||
                entry.StartsWith("dotnet_code_quality.", StringComparison.Ordinal) ||
                entry.StartsWith("dotnet_code_quality_", StringComparison.Ordinal))
            .Select(entry => $"{RepositoryPaths.Relative(config)} sets {entry}"),
    ];

    /// <summary>A source file's suppressions: <c>#pragma warning disable</c> and <c>SuppressMessage</c>.</summary>
    internal static string[] SourceWeakening(string source)
    {
        var text = File.ReadAllText(source);
        var violations = new List<string>();
        if (PragmaDisable().IsMatch(text))
        {
            violations.Add($"{RepositoryPaths.Relative(source)} has #pragma warning disable");
        }

        if (text.Contains("SuppressMessage", StringComparison.Ordinal))
        {
            violations.Add($"{RepositoryPaths.Relative(source)} has SuppressMessage");
        }

        return [.. violations];
    }

    /// <summary>The <c>key=value</c> entries of an analyzer config file, comments and whitespace removed.</summary>
    private static string[] ConfigEntries(string path) =>
    [
        .. File.ReadAllLines(path)
            .Select(static line => line.Split('#', ';')[0].Replace(" ", string.Empty, StringComparison.Ordinal).Trim())
            .Where(static line => line.Contains('=', StringComparison.Ordinal)),
    ];

    /// <summary>Directory.Build.props and .targets files from the library directory up to the repository root.</summary>
    private static IEnumerable<string> BuildFilesThatApply() =>
        AncestorDirectories().SelectMany(static directory => new[]
        {
            Path.Combine(directory, "Directory.Build.props"),
            Path.Combine(directory, "Directory.Build.targets"),
        }).Where(File.Exists);

    /// <summary>Every .editorconfig and .globalconfig that applies to the library, plus the library's own configs.</summary>
    private static string[] AnalyzerConfigsThatApply() =>
    [
        .. AncestorDirectories()
            .SelectMany(static directory => new[] { Path.Combine(directory, ".editorconfig"), Path.Combine(directory, ".globalconfig") })
            .Where(File.Exists)
            .Concat(Directory.EnumerateFiles(RepositoryPaths.LibraryDirectory, "*", SearchOption.AllDirectories)
                .Where(static path => !RepositoryPaths.IsBuildOutput(RepositoryPaths.LibraryDirectory, path) &&
                    (path.EndsWith(".editorconfig", StringComparison.Ordinal) || path.EndsWith(".globalconfig", StringComparison.Ordinal))))
            .Distinct(StringComparer.Ordinal),
    ];

    private static IEnumerable<string> AncestorDirectories()
    {
        for (var directory = new DirectoryInfo(RepositoryPaths.LibraryDirectory); directory is not null; directory = directory.Parent)
        {
            yield return directory.FullName;
            if (string.Equals(directory.FullName, RepositoryPaths.Root, StringComparison.Ordinal))
            {
                yield break;
            }
        }
    }

    [GeneratedRegex(@"#\s*pragma\s+warning\s+disable")]
    private static partial Regex PragmaDisable();
}
