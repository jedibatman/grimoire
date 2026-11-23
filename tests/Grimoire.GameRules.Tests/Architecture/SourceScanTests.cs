using System.Collections.Immutable;
using System.Text.RegularExpressions;

namespace Grimoire.GameRules.Tests.Architecture;

/// <summary>
/// Source scans that metadata cannot see: case-insensitive regular expressions in the library
/// (an enum flag compiles to a constant) and banned vocabulary in the library, its tests, and
/// the reference-boundary test.
/// </summary>
public sealed partial class SourceScanTests
{
    private static readonly string VocabularyFile = Path.Combine(RepositoryPaths.TestDirectory, "Architecture", "BannedVocabulary.txt");

    private static readonly ImmutableSortedSet<string> BannedWords = ImmutableSortedSet.CreateRange(
        StringComparer.OrdinalIgnoreCase,
        File.ReadAllLines(VocabularyFile).Select(static line => line.Trim()).Where(static line => line.Length > 0));

    /// <summary>Text files in scope that are scanned whole, without the lexer.</summary>
    private static readonly string[] TextExtensions = [".csproj", ".props", ".globalconfig", ".txt", ".slnx"];

    [Fact]
    public void LibraryUsesNoCaseInsensitiveRegex()
    {
        var files = RepositoryPaths.SourceFiles(RepositoryPaths.LibraryDirectory).ToArray();
        Assert.NotEmpty(files);
        Assert.Empty(files.SelectMany(CaseInsensitiveRegex));
    }

    [Fact]
    public void RegexScanReportsExactlyTheProbeLines()
    {
        var probe = Path.Combine(RepositoryPaths.SourceProbes, "CaseInsensitiveRegex.cs.probe");

        Assert.Equal(
            [
                "tests/Grimoire.GameRules.Tests/SourceProbes/CaseInsensitiveRegex.cs.probe:8",
                "tests/Grimoire.GameRules.Tests/SourceProbes/CaseInsensitiveRegex.cs.probe:11",
            ],
            CaseInsensitiveRegex(probe));
    }

    [Fact]
    public void ScopeUsesNoBannedVocabulary()
    {
        Assert.NotEmpty(BannedWords);
        var files = ScopeFiles().ToArray();
        Assert.Contains(files, static file => file.EndsWith("GameRulesReferenceBoundaryTests.cs", StringComparison.Ordinal));
        Assert.Contains(files, static file => file.EndsWith("PublicSurface.txt", StringComparison.Ordinal));
        Assert.DoesNotContain(VocabularyFile, files);

        var findings = files.SelectMany(BannedVocabulary).ToArray();
        Assert.True(findings.Length == 0, string.Join("\n", findings));
    }

    [Fact]
    public void VocabularyScanReportsExactlyTheProbeWords()
    {
        var probe = Path.Combine(RepositoryPaths.SourceProbes, "Vocabulary.cs.probe");
        var file = "tests/Grimoire.GameRules.Tests/SourceProbes/Vocabulary.cs.probe";

        Assert.Equal(
            [
                $"{file}:1 comment Legacy",
                $"{file}:5 identifier Phoenix",
                $"{file}:9 identifier atoms",
                $"{file}:9 identifier atoms",
                $"{file}:19 comment parity",
            ],
            BannedVocabulary(probe));
    }

    /// <summary>Lines of one file that use <c>RegexOptions.IgnoreCase</c> or an inline <c>(?i</c> option.</summary>
    internal static string[] CaseInsensitiveRegex(string path) =>
    [
        .. File.ReadAllLines(path)
            .Select((line, index) => (Line: line, Number: index + 1))
            .Where(static entry => CaseInsensitivePattern().IsMatch(entry.Line))
            .Select(entry => $"{RepositoryPaths.Relative(path)}:{entry.Number}"),
    ];

    /// <summary>
    /// Banned words in one file's identifiers and comments, string and character literals
    /// excluded. A plain text file is read whole.
    /// </summary>
    internal static string[] BannedVocabulary(string path)
    {
        var text = File.ReadAllText(path);
        var tokens = path.EndsWith(".cs", StringComparison.Ordinal) || path.EndsWith(".cs.probe", StringComparison.Ordinal)
            ? SourceLexer.Tokens(text)
            : [.. text.Split('\n').Select(static (line, index) => new SourceToken(SourceTokenKind.Comment, line, index + 1))];

        return
        [
            .. tokens.SelectMany(token => Words().Matches(token.Text)
                .Select(static match => match.Value)
                .Where(BannedWords.Contains)
                .Select(word => $"{RepositoryPaths.Relative(path)}:{token.Line} {Describe(token.Kind)} {word}")),
        ];
    }

    private static string Describe(SourceTokenKind kind) => kind == SourceTokenKind.Identifier ? "identifier" : "comment";

    /// <summary>The library, its tests, and the reference-boundary test and probes; probes and the word list excluded.</summary>
    private static IEnumerable<string> ScopeFiles()
    {
        IEnumerable<string> Under(string directory) =>
            Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)
                .Where(path => !RepositoryPaths.IsBuildOutput(directory, path) &&
                    (path.EndsWith(".cs", StringComparison.Ordinal) ||
                     TextExtensions.Any(extension => path.EndsWith(extension, StringComparison.Ordinal))));

        return Under(RepositoryPaths.LibraryDirectory)
            .Concat(Under(RepositoryPaths.TestDirectory)
                .Where(static path => !path.StartsWith(RepositoryPaths.SourceProbes + Path.DirectorySeparatorChar, StringComparison.Ordinal)))
            .Append(Path.Combine(RepositoryPaths.ServerTestDirectory, "GameRulesReferenceBoundaryTests.cs"))
            .Concat(Under(Path.Combine(RepositoryPaths.ServerTestDirectory, "GameRulesReferenceProbes")))
            .Where(static path => !string.Equals(path, VocabularyFile, StringComparison.Ordinal))
            .Order(StringComparer.Ordinal);
    }

    [GeneratedRegex(@"RegexOptions\s*\.\s*IgnoreCase|\(\?[imnsx]*i")]
    private static partial Regex CaseInsensitivePattern();

    /// <summary>Words split at non-letters and at case boundaries: <c>ABCWord</c> gives <c>ABC</c> and <c>Word</c>.</summary>
    [GeneratedRegex("[A-Z]+(?![a-z])|[A-Z]?[a-z]+")]
    private static partial Regex Words();
}
