using System.Text;
using System.Text.Json;
using Grimoire.Server.Features.Catalog.Internal.Rules;
using Grimoire.Server.Features.Collection.Internal.Import;
using Grimoire.Server.Features.Collection.Internal.Rules;

namespace Grimoire.Server.IntegrationTests.Collection.Import;

/// <summary>
/// The text rules a client not built on .NET applies to a ManaBox file, checked against what
/// the web's own calls do on this host: <see cref="StringComparison.OrdinalIgnoreCase"/> and
/// <see cref="string.Trim()"/>. No database.
/// </summary>
public sealed class ManaBoxTextRulesTests(ITestOutputHelper output)
{
    /// <summary>U+017F, whose upper case is <c>S</c> on an ICU host but which no ordinal compare folds.</summary>
    private const int LongS = 0x017F;

    /// <summary>
    /// U+019B, whose upper case, U+A7DC, came with Unicode 16: the table has it and an ICU host
    /// with older data, such as CI's Ubuntu, does not. Only that direction is tolerated.
    /// </summary>
    private const int LambdaWithStroke = 0x019B;

    /// <summary>The first code point where this host's Unicode data may differ from the table's.</summary>
    private const int HostSkewStart = 0x0250;

    /// <summary>The 25 code points a client trims from a field.</summary>
    private static readonly char[] TrimSet =
    [
        '\u0009', '\u000A', '\u000B', '\u000C', '\u000D', '\u0020', '\u0085', '\u00A0',
        '\u1680', '\u2000', '\u2001', '\u2002', '\u2003', '\u2004', '\u2005', '\u2006',
        '\u2007', '\u2008', '\u2009', '\u200A', '\u2028', '\u2029', '\u202F', '\u205F',
        '\u3000'
    ];

    /// <summary>
    /// Folding each scalar to its simple upper case in the shared case table, U+017F to itself,
    /// tells the same scalars apart as the web's ordinal ignore-case compare.
    /// </summary>
    [Fact]
    public void TheTablesSimpleUpperCaseFoldsAsOrdinalIgnoreCaseDoes()
    {
        var simpleUpper = SimpleUpperCase();
        List<string> failures = [], tolerated = [];
        for (var codePoint = 0; codePoint <= 0x10FFFF; codePoint++)
        {
            if (!Rune.IsValid(codePoint))
            {
                continue;
            }

            var scalar = new Rune(codePoint);
            var fold = codePoint == LongS ? scalar : new Rune(simpleUpper.GetValueOrDefault(codePoint, codePoint));
            var hostUpper = Rune.ToUpperInvariant(scalar);
            var agrees = fold != scalar
                ? EqualsIgnoringCase(scalar, fold)
                : hostUpper == scalar || !EqualsIgnoringCase(scalar, hostUpper);
            if (!agrees)
            {
                (IsHostSkew(codePoint, onlyTableFolds: fold != scalar && hostUpper == scalar) ? tolerated : failures).Add($"U+{codePoint:X4}");
            }
        }

        output.WriteLine($"Tolerated as host skew: {tolerated.Count} {string.Join(' ', tolerated)}");
        Assert.Empty(failures);
    }

    [Theory]
    [InlineData(0x019B, true, true)]
    [InlineData(0x019B, false, false)]
    [InlineData(0x0180, true, false)]
    [InlineData(0x024F, true, false)]
    [InlineData(0x0250, false, true)]
    public void OnlyKnownHostSkewIsTolerated(int codePoint, bool onlyTableFolds, bool tolerated)
    {
        Assert.Equal(tolerated, IsHostSkew(codePoint, onlyTableFolds));
    }

    [Fact]
    public void ALongSDoesNotMatchAnS()
    {
        Assert.False(string.Equals("\u017Fet code", "Set code", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Over every UTF-16 code unit the parser admits, the web's field trim (whose set is
    /// <see cref="char.IsWhiteSpace(char)"/>) is the 25-point trim set.
    /// </summary>
    [Fact]
    public void TheFieldTrimIsTheTrimSetOverEveryAdmittedCharacter()
    {
        var units = Enumerable.Range(0, 0x10000).Select(static unit => (char)unit).ToList();

        Assert.False(IsAdmitted('\u001F'));
        Assert.Equal(
            units.Where(static unit => TrimSet.Contains(unit) && IsAdmitted(unit)),
            units.Where(static unit => char.IsWhiteSpace(unit) && IsAdmitted(unit)));
    }

    [Fact]
    public void TheCatalogAndTheBackupTrimTheSameSet()
    {
        var units = Enumerable.Range(0, 0x10000).Select(static unit => (char)unit).ToList();

        Assert.Equal(TrimSet, units.Where(static unit => UnicodeWhitespace.Trim(unit.ToString()).Length == 0));
        Assert.Equal(TrimSet, units.Where(static unit => CollectionNormalizationProductRule.Trim(unit.ToString()).Length == 0));
    }

    /// <summary>Whether a difference comes from this host's Unicode data, not from a wrong rule.</summary>
    private static bool IsHostSkew(int codePoint, bool onlyTableFolds) =>
        codePoint >= HostSkewStart || (codePoint == LambdaWithStroke && onlyTableFolds);

    private static bool EqualsIgnoringCase(Rune left, Rune right) =>
        string.Equals(left.ToString(), right.ToString(), StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether a file may hold the code unit. A surrogate is admitted as half of a pair.</summary>
    private static bool IsAdmitted(char unit) =>
        char.IsSurrogate(unit)
        || CollectionImportParser.Parse(Encoding.UTF8.GetBytes($"a{unit}")).FileProblem?.Code != CollectionImportIssues.InvalidEncoding;

    /// <summary>The shared case table's <c>upper.simple</c> by code point; a scalar it lacks maps to itself.</summary>
    private static Dictionary<int, int> SimpleUpperCase()
    {
        using var table = JsonDocument.Parse(ManaBoxContractFixtures.Bytes("../../text/case-v1.json"));
        return table.RootElement.GetProperty("upper").EnumerateArray().ToDictionary(
            static entry => entry.GetProperty("cp").GetInt32(),
            static entry => entry.GetProperty("simple").GetInt32());
    }
}
