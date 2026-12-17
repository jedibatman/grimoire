using System.Globalization;
using System.Text;
using System.Text.Json;
using Grimoire.Server.Features.Catalog.Contracts;

namespace Grimoire.Server.Tests.Contracts;

/// <summary>
/// The shared case table <c>src/contracts/text/case-v1.json</c>: every Unicode scalar value
/// whose full or simple lower or upper case differs from itself, as the web maps it
/// (<see cref="TextCaseMapping.Downcase"/>, <see cref="Rune.ToLowerInvariant"/>,
/// <see cref="TextCaseMapping.Upcase"/>, <see cref="Rune.ToUpperInvariant"/>). The phone
/// generates its casing from it.
/// <para>
/// The web's casing follows the host's ICU when one is loaded, and production loads none, so
/// the table is written in invariant globalization mode on the host with the SDK pinned in
/// <c>global.json</c>. To rewrite it, build first without the variable (a rebuild of the server
/// in invariant mode fails on OpenAPI drift), run the writer with <c>--no-build</c>, review the
/// diff, and commit it:
/// dotnet build tests/Grimoire.Server.Tests -c Release
/// GRIMOIRE_TEXT_CASE_WRITE=1 DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=true dotnet test --project tests/Grimoire.Server.Tests -c Release --no-build --filter-class Grimoire.Server.Tests.Contracts.TextCaseContractTests
/// </para>
/// <para>
/// The check parses the file as JSON and tolerates host skew: a scalar that both the file
/// and the host map must have exactly the file's mappings; a scalar only one side maps is
/// tolerated (and reported) at or above U+0250, and below it only for U+017F's upper case,
/// which every ICU host maps to <c>S</c>, and for U+019B's upper case when only the file maps it,
/// since Unicode 16 added U+A7DC and an older host ICU lacks it; <see cref="TextCaseMapping"/>'s
/// own overrides (U+0130's lower case, its SpecialCasing upper-case entries, and U+0131's upper
/// case) must match exactly.
/// </para>
/// </summary>
public sealed class TextCaseContractTests(ITestOutputHelper output)
{
    public const string WriteVariable = "GRIMOIRE_TEXT_CASE_WRITE";

    private const string InvariantVariable = "DOTNET_SYSTEM_GLOBALIZATION_INVARIANT";
    private const string TableName = "grimoire-text-case";
    private const string Source = "TextCaseMapping.Downcase, Rune.ToLowerInvariant, TextCaseMapping.Upcase, Rune.ToUpperInvariant";
    private const int ToleratedFrom = 0x0250;
    private const int LongS = 0x017F;

    // Unicode 16 gave U+019B an upper case, U+A7DC, which the runtime's invariant data (and so the
    // table) has and an older host ICU, such as CI's Ubuntu, lacks; only that direction is tolerated.
    private const int LambdaWithStroke = 0x019B;

    private static readonly Lazy<CaseTable> HostTable = new(CaseTable.FromHost);

    [Fact]
    public void TheCommittedTableMatchesThisHost()
    {
        var path = TablePath();
        if (Environment.GetEnvironmentVariable(WriteVariable) == "1")
        {
            var invariant = Environment.GetEnvironmentVariable(InvariantVariable);
            Assert.True(
                invariant is "true" or "1",
                $"The table is written in invariant globalization mode, as production runs: set {InvariantVariable}=true.");

            // The variable must also have taken effect: every ICU host upper-cases U+017F to S,
            // and invariant mode leaves it.
            Assert.True(
                Rune.ToUpperInvariant(new Rune(LongS)).Value == LongS,
                "Invariant globalization mode is not in effect, so the host's ICU would write the table.");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, HostTable.Value.Serialize(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }

        var result = Check(File.ReadAllText(path), HostTable.Value);

        output.WriteLine($"Tolerated one-sided entries: {result.Tolerated.Count}");
        foreach (var (table, codePoint) in result.Tolerated)
        {
            output.WriteLine($"  {table} {Hex(codePoint)}");
        }

        Assert.True(result.Failures.Count == 0, string.Join('\n', result.Failures));
    }

    [Fact]
    public void TheHostTableHoldsTheFormatsExamples()
    {
        var host = HostTable.Value;

        Assert.Equal(new CaseEntry([97], 97), host.Lower[65]);
        Assert.Equal(new CaseEntry([105, 775], 304), host.Lower[0x0130]);
        Assert.Equal(new CaseEntry([65], 65), host.Upper[97]);
        Assert.Equal(new CaseEntry([83, 83], 223), host.Upper[0x00DF]);
        Assert.Equal(new CaseEntry([73], 0x0131), host.Upper[0x0131]);
        Assert.Equal(0x0130, Assert.Single(host.LowerOverrides));
        Assert.Contains(0x0131, host.UpperOverrides);
        Assert.Contains(0xFB01, host.UpperOverrides);
    }

    [Fact]
    public void TheWrittenFormatIsDeterministic()
    {
        var table = new CaseTable(
            new SortedDictionary<int, CaseEntry> { [304] = new([105, 775], 304), [65] = new([97], 97) },
            new SortedDictionary<int, CaseEntry> { [97] = new([65], 65), [223] = new([83, 83], 223) },
            [],
            []);

        Assert.Equal(
            """
            {
              "lower": [
                { "cp": 65, "full": [97], "simple": 97 },
                { "cp": 304, "full": [105, 775], "simple": 304 }
              ],
              "source": "TextCaseMapping.Downcase, Rune.ToLowerInvariant, TextCaseMapping.Upcase, Rune.ToUpperInvariant",
              "table": "grimoire-text-case",
              "upper": [
                { "cp": 97, "full": [65], "simple": 65 },
                { "cp": 223, "full": [83, 83], "simple": 223 }
              ],
              "version": 1
            }

            """.ReplaceLineEndings("\n"),
            table.Serialize());
    }

    [Fact]
    public void TheHostsOwnTablePasses()
    {
        var result = Check(HostTable.Value.Serialize(), HostTable.Value);

        Assert.Empty(result.Failures);
        Assert.Empty(result.Tolerated);
    }

    [Fact]
    public void AWrongU0130EntryFails()
    {
        var file = HostTable.Value.With(lower: (0x0130, new CaseEntry([105], 105)));

        var result = Check(file.Serialize(), HostTable.Value);

        Assert.Contains(result.Failures, static failure => failure.StartsWith("lower U+0130", StringComparison.Ordinal));
    }

    [Fact]
    public void AFileMissingU00C0sLowerEntryFails()
    {
        var file = HostTable.Value.Without(lower: 0x00C0);

        var result = Check(file.Serialize(), HostTable.Value);

        Assert.Equal("lower U+00C0: only the host maps it", Assert.Single(result.Failures));
    }

    [Fact]
    public void AFileMissingASpecialCasingUpperEntryFails()
    {
        // Above U+0250 a one-sided scalar is tolerated, but TextCaseMapping's own overrides are not.
        var file = HostTable.Value.Without(upper: 0xFB01);

        var result = Check(file.Serialize(), HostTable.Value);

        Assert.Contains("upper U+FB01: TextCaseMapping's override differs", result.Failures);
    }

    [Fact]
    public void AFileMissingOnlyU017FsUpperEntryPassesOnAnIcuHost()
    {
        // An ICU host upper-cases U+017F to S; invariant mode leaves it, so simulate ICU's entry.
        var icuHost = HostTable.Value.With(upper: (LongS, new CaseEntry([83], 83)));
        var file = icuHost.Without(upper: LongS);

        var result = Check(file.Serialize(), icuHost);

        Assert.Empty(result.Failures);
        Assert.Equal(("upper", LongS), Assert.Single(result.Tolerated));
    }

    [Fact]
    public void ATableOnlyU019BUpperEntryPassesOnAnOlderIcuHost()
    {
        // Unicode 16 upper-cases U+019B to U+A7DC; an ICU older than that (CI's Ubuntu) does not.
        var olderHost = HostTable.Value.Without(upper: LambdaWithStroke);
        var file = olderHost.With(upper: (LambdaWithStroke, new CaseEntry([0xA7DC], 0xA7DC)));

        var result = Check(file.Serialize(), olderHost);

        Assert.Empty(result.Failures);
        Assert.Equal(("upper", LambdaWithStroke), Assert.Single(result.Tolerated));
    }

    [Fact]
    public void AHostOnlyU019BUpperEntryFails()
    {
        // The skew runs one way: a host that upper-cases U+019B when the table does not disagrees
        // with production's own data.
        var host = HostTable.Value.With(upper: (LambdaWithStroke, new CaseEntry([0xA7DC], 0xA7DC)));
        var file = host.Without(upper: LambdaWithStroke);

        var result = Check(file.Serialize(), host);

        Assert.Equal("upper U+019B: only the host maps it", Assert.Single(result.Failures));
    }

    [Fact]
    public void AnotherOneSidedEntryBelowU0250Fails()
    {
        // U+017F is tolerated only for its upper case; no host lower-cases it.
        var file = HostTable.Value.With(lower: (LongS, new CaseEntry([115], 115)));

        var result = Check(file.Serialize(), HostTable.Value);

        Assert.Equal("lower U+017F: only the file maps it", Assert.Single(result.Failures));
    }

    [Fact]
    public void AFileMissingU0A7CBsLowerEntryPasses()
    {
        // A host's ICU can map a letter above U+0250 that the table does not (a Mac's maps U+A7CE);
        // simulate that with U+A7CB, which the table maps, removed from the file.
        var newerHost = HostTable.Value.With(lower: (0xA7CB, new CaseEntry([0x0264], 0x0264)));
        var file = newerHost.Without(lower: 0xA7CB);

        var result = Check(file.Serialize(), newerHost);

        Assert.Empty(result.Failures);
        Assert.Equal(("lower", 0xA7CB), Assert.Single(result.Tolerated));
    }

    [Fact]
    public void AnEntryBothSidesMapDifferentlyFails()
    {
        var file = HostTable.Value.With(upper: (0x00E9, new CaseEntry([0x00C9], 0x00E9)));

        var result = Check(file.Serialize(), HostTable.Value);

        Assert.Equal("upper U+00E9: file [U+00C9] simple U+00E9, host [U+00C9] simple U+00C9", Assert.Single(result.Failures));
    }

    [Theory]
    [InlineData("""{ "lower": [], "source": "", "table": "another-table", "upper": [], "version": 1 }""")]
    [InlineData("""{ "lower": [], "source": "", "table": "grimoire-text-case", "upper": [], "version": 2 }""")]
    [InlineData("""{ "lower": [{ "cp": 65, "full": [97], "simple": 97 }, { "cp": 65, "full": [97], "simple": 97 }], "source": "", "table": "grimoire-text-case", "upper": [], "version": 1 }""")]
    public void AFileThatIsNotVersionOneOfTheTableFails(string file)
    {
        Assert.NotEmpty(Check(file, new CaseTable(new(), new(), [], [])).Failures);
    }

    /// <summary>What the check found: failures, and the one-sided entries it tolerated.</summary>
    private sealed record CheckResult(IReadOnlyList<string> Failures, IReadOnlyList<(string Table, int CodePoint)> Tolerated);

    private sealed record CaseEntry(int[] Full, int Simple)
    {
        public bool Equals(CaseEntry? other) => other is not null && Full.AsSpan().SequenceEqual(other.Full) && Simple == other.Simple;

        public override int GetHashCode() => HashCode.Combine(Full.Length, Simple);

        public override string ToString() => $"[{string.Join(", ", Full.Select(Hex))}] simple {Hex(Simple)}";
    }

    /// <summary>
    /// A case table: lower and upper entries by code point, and the code points where
    /// <see cref="TextCaseMapping"/> overrides the invariant rune mapping.
    /// </summary>
    private sealed record CaseTable(
        SortedDictionary<int, CaseEntry> Lower,
        SortedDictionary<int, CaseEntry> Upper,
        IReadOnlyList<int> LowerOverrides,
        IReadOnlyList<int> UpperOverrides)
    {
        /// <summary>Applies the web's four mappings to every scalar value on this host.</summary>
        public static CaseTable FromHost()
        {
            SortedDictionary<int, CaseEntry> lower = [], upper = [];
            List<int> lowerOverrides = [], upperOverrides = [];
            for (var codePoint = 0; codePoint <= 0x10FFFF; codePoint++)
            {
                if (!Rune.IsValid(codePoint))
                {
                    continue;
                }

                var rune = new Rune(codePoint);
                var text = rune.ToString();
                var lowerSimple = Rune.ToLowerInvariant(rune);
                var lowerFull = TextCaseMapping.Downcase(text);
                Add(lower, codePoint, lowerFull, lowerSimple.Value);
                if (lowerFull != lowerSimple.ToString())
                {
                    lowerOverrides.Add(codePoint);
                }

                var upperSimple = Rune.ToUpperInvariant(rune);
                var upperFull = TextCaseMapping.Upcase(text);
                Add(upper, codePoint, upperFull, upperSimple.Value);
                if (upperFull != upperSimple.ToString())
                {
                    upperOverrides.Add(codePoint);
                }
            }

            return new CaseTable(lower, upper, lowerOverrides, upperOverrides);
        }

        private static void Add(SortedDictionary<int, CaseEntry> entries, int codePoint, string full, int simple)
        {
            int[] runes = [.. full.EnumerateRunes().Select(static rune => rune.Value)];
            if (runes is not [var only] || only != codePoint || simple != codePoint)
            {
                entries[codePoint] = new CaseEntry(runes, simple);
            }
        }

        public CaseTable With((int CodePoint, CaseEntry Entry)? lower = null, (int CodePoint, CaseEntry Entry)? upper = null)
        {
            var copy = this with { Lower = new(Lower), Upper = new(Upper) };
            if (lower is { } lowerChange)
            {
                copy.Lower[lowerChange.CodePoint] = lowerChange.Entry;
            }

            if (upper is { } upperChange)
            {
                copy.Upper[upperChange.CodePoint] = upperChange.Entry;
            }

            return copy;
        }

        public CaseTable Without(int? lower = null, int? upper = null)
        {
            var copy = this with { Lower = new(Lower), Upper = new(Upper) };
            if (lower is { } lowerPoint)
            {
                copy.Lower.Remove(lowerPoint);
            }

            if (upper is { } upperPoint)
            {
                copy.Upper.Remove(upperPoint);
            }

            return copy;
        }

        /// <summary>
        /// The file's deterministic text: sorted keys, two-space indentation, one entry per
        /// line in code point order, and a final newline, so a rewrite diffs line by line.
        /// </summary>
        public string Serialize()
        {
            var builder = new StringBuilder();
            builder.Append("{\n");
            AppendEntries(builder, "lower", Lower);
            builder.Append(",\n");
            builder.Append(CultureInfo.InvariantCulture, $"  \"source\": \"{Source}\",\n");
            builder.Append(CultureInfo.InvariantCulture, $"  \"table\": \"{TableName}\",\n");
            AppendEntries(builder, "upper", Upper);
            builder.Append(",\n");
            builder.Append("  \"version\": 1\n");
            builder.Append("}\n");
            return builder.ToString();
        }

        private static void AppendEntries(StringBuilder builder, string name, SortedDictionary<int, CaseEntry> entries)
        {
            builder.Append(CultureInfo.InvariantCulture, $"  \"{name}\": [");
            var first = true;
            foreach (var (codePoint, entry) in entries)
            {
                builder.Append(first ? "\n" : ",\n");
                first = false;
                builder.Append(
                    CultureInfo.InvariantCulture,
                    $"    {{ \"cp\": {codePoint}, \"full\": [{string.Join(", ", entry.Full)}], \"simple\": {entry.Simple} }}");
            }

            builder.Append(first ? "]" : "\n  ]");
        }
    }

    /// <summary>Parses <paramref name="file"/> as JSON and compares it with <paramref name="host"/> under the tolerance rule.</summary>
    private static CheckResult Check(string file, CaseTable host)
    {
        List<string> failures = [];
        List<(string, int)> tolerated = [];
        using var document = JsonDocument.Parse(file);
        var root = document.RootElement;
        if (!root.TryGetProperty("table", out var table) || table.ValueKind != JsonValueKind.String || table.GetString() != TableName
            || !root.TryGetProperty("version", out var version) || version.ValueKind != JsonValueKind.Number || version.GetInt32() != 1)
        {
            return new CheckResult([$"The file is not {TableName} version 1."], tolerated);
        }

        foreach (var (name, hostEntries, overrides) in new[]
                 {
                     ("lower", host.Lower, host.LowerOverrides),
                     ("upper", host.Upper, host.UpperOverrides)
                 })
        {
            if (!TryParseEntries(root, name, out var fileEntries, out var problem))
            {
                failures.Add(problem);
                continue;
            }

            foreach (var codePoint in fileEntries.Keys.Union(hostEntries.Keys).Order())
            {
                var inFile = fileEntries.TryGetValue(codePoint, out var fileEntry);
                var onHost = hostEntries.TryGetValue(codePoint, out var hostEntry);
                if (inFile && onHost)
                {
                    if (!fileEntry!.Equals(hostEntry))
                    {
                        failures.Add($"{name} {Hex(codePoint)}: file {fileEntry}, host {hostEntry}");
                    }
                }
                else if (codePoint >= ToleratedFrom
                    || (name == "upper" && codePoint == LongS)
                    || (name == "upper" && codePoint == LambdaWithStroke && inFile))
                {
                    tolerated.Add((name, codePoint));
                }
                else
                {
                    failures.Add($"{name} {Hex(codePoint)}: only the {(inFile ? "file" : "host")} maps it");
                }
            }

            foreach (var codePoint in overrides)
            {
                if (!fileEntries.TryGetValue(codePoint, out var fileEntry) || !fileEntry.Equals(hostEntries[codePoint]))
                {
                    failures.Add($"{name} {Hex(codePoint)}: TextCaseMapping's override differs");
                }
            }
        }

        // An override the file maps differently is reported twice; once is enough.
        return new CheckResult([.. failures.Distinct()], tolerated);
    }

    private static bool TryParseEntries(JsonElement root, string name, out Dictionary<int, CaseEntry> entries, out string problem)
    {
        entries = [];
        problem = string.Empty;
        if (!root.TryGetProperty(name, out var array) || array.ValueKind != JsonValueKind.Array)
        {
            problem = $"The file has no \"{name}\" array.";
            return false;
        }

        foreach (var item in array.EnumerateArray())
        {
            var codePoint = item.GetProperty("cp").GetInt32();
            int[] full = [.. item.GetProperty("full").EnumerateArray().Select(static value => value.GetInt32())];
            if (!entries.TryAdd(codePoint, new CaseEntry(full, item.GetProperty("simple").GetInt32())))
            {
                problem = $"{name} {Hex(codePoint)}: the file lists it twice";
                return false;
            }
        }

        return true;
    }

    private static string Hex(int codePoint) => $"U+{codePoint.ToString("X4", CultureInfo.InvariantCulture)}";

    private static string TablePath() => Path.Combine(RepositoryRoot(), "src", "contracts", "text", "case-v1.json");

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
