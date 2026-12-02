using System.Collections.Immutable;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Compilation;
using Grimoire.GameRules.Snapshots;
using Grimoire.GameRules.Tests.Compilation.Goldens;
using Grimoire.GameRules.Tests.Compilation.Seed;
using Grimoire.GameRules.Tests.Compilation.Verified;

namespace Grimoire.GameRules.Tests.Compilation;

/// <summary>A manifest's header fields that the checks read.</summary>
internal sealed record ManifestHeader(string Format, string ParserVersion, string GrammarDigest, SupportManifestSource Source, long Cards, long Rows);

/// <summary>One face row's fields that the diff and the writer guard read, with the row's canonical line.</summary>
internal sealed record ManifestRow(string OracleId, string Name, long Face, string InputDigest, string? RecordsDigest, string Outcome, string Tier, string? TreeDigest, string Line);

/// <summary>A manifest as lines, with its header and rows parsed.</summary>
internal sealed record ParsedManifest(ManifestHeader Header, ImmutableArray<ManifestRow> Rows, ImmutableArray<string> Lines)
{
    /// <summary>The file bytes: each line, then a newline.</summary>
    public byte[] Bytes => Encoding.UTF8.GetBytes(string.Concat(Lines.Select(static line => line + "\n")));
}

/// <summary>
/// Builds the support manifests of design Decision 8 (<c>rules-support-manifest-v2</c>): one
/// canonical JSON header line, then one row per face of every card, ordered by Oracle ID and face.
/// The seed manifest holds every Commander-legal Oracle card of the committed seed; the fixture
/// manifest holds the 48 walk-fixture cards. Each is derived from committed files alone, by the same
/// compiler, engine template cases, goldens, generated scenarios, and Verified cases the tests run.
/// </summary>
internal static class SupportManifestBuilder
{
    public const string Format = SupportManifest.Format;
    public const string WriteVariable = "GRIMOIRE_SUPPORT_MANIFEST_WRITE";
    public const string RegenerateCommand =
        "GRIMOIRE_SUPPORT_MANIFEST_WRITE=1 dotnet test --project tests/Grimoire.GameRules.Tests -c Release --filter-class Grimoire.GameRules.Tests.Compilation.SupportManifestTests --show-live-output on --output detailed";

    private const int ListedRowsPerKind = 50;
    private const int ListedBlockers = 20;

    private static readonly ImmutableArray<string> Outcomes = ["complete", "partial", "failed"];
    private static readonly ImmutableArray<string> Tiers = [SupportTiers.Covered, SupportTiers.NotSupported, SupportTiers.Verified];

    /// <summary>The seed manifest, beside the committed seed.</summary>
    public static string SeedManifestPath => Path.Combine(CatalogSeedReader.SeedDirectory, "rules_support_manifest.jsonl");

    /// <summary>The fixture manifest, beside the walk fixture's cards.</summary>
    public static string FixtureManifestPath => Path.Combine(WalkFixtureFacts.FixtureDirectory, "rules_support_manifest.jsonl");

    /// <summary>The browser playtest fixture manifest, alone in the browser playtest servers' seed directory (design Decision 18).</summary>
    public static string BrowserFixtureManifestPath => Path.Combine(BrowserFixtureFacts.FixtureDirectory, "rules_support_manifest.jsonl");

    /// <summary>The walk fixture's card file, which the fixture manifest's source pins.</summary>
    public static string FixtureCardsPath => Path.Combine(WalkFixtureFacts.FixtureDirectory, "cards.json");

    /// <summary>The lowercase hex SHA-256 of a file's bytes, as the seed manifest pins files.</summary>
    public static string FileSha256(string path) => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));

    /// <summary>The committed seed's source: its card file and its seed manifest.</summary>
    public static SupportManifestSource SeedSource => new()
    {
        Kind = SupportManifestSource.Seed,
        CardsSha256 = FileSha256(CatalogSeedReader.CardsPath),
        ManifestSha256 = FileSha256(CatalogSeedReader.ManifestPath),
    };

    /// <summary>The walk fixture's source: its card file.</summary>
    public static SupportManifestSource FixtureSource => new() { Kind = SupportManifestSource.Fixture, CardsSha256 = FileSha256(FixtureCardsPath) };

    /// <summary>The browser fixture's source: the three catalog fixture files, concatenated in load order.</summary>
    public static SupportManifestSource BrowserFixtureSource => new() { Kind = SupportManifestSource.Fixture, CardsSha256 = BrowserFixtureFacts.CardsSha256 };

    /// <summary>Regenerates the seed manifest from the committed seed under the starter grammar.</summary>
    public static Generation FromCommittedSeed() => Build(CatalogSeedReader.CommittedCommanderLegalCards, SeedSource, UntestedTemplates);

    /// <summary>Regenerates the fixture manifest from the walk fixture's cards, mapped through <see cref="WalkFixtureFacts"/>.</summary>
    public static Generation FromWalkFixture() => Build(WalkFixtureFacts.Cards, FixtureSource, UntestedTemplates);

    /// <summary>Regenerates the browser fixture manifest from the catalog rows of the browser playtest servers' fixture files.</summary>
    public static Generation FromBrowserFixture() => Build(BrowserFixtureFacts.Cards, BrowserFixtureSource, UntestedTemplates);

    private static ImmutableArray<string> UntestedTemplates => EngineTemplateCases.UntestedTemplates(OracleGrammar.Starter, OracleGoldenTests.GoldensPass);

    /// <summary>A regenerated manifest and the per-card results its summary reads.</summary>
    internal sealed record Generation(ParsedManifest Manifest, ImmutableArray<(CatalogCardFacts Facts, CompiledCard Compiled, SupportTier Tier)> Cards);

    /// <summary>
    /// Builds the manifest for the given cards, source, and untested templates. A covered card with a
    /// Verified case of its name in <paramref name="verifiedCases"/> (the registry when null) is
    /// <c>verified</c> when the case passes with matching pins, and stays <c>covered</c> with
    /// <c>verified_pin_mismatch</c> when its pins differ.
    /// </summary>
    public static Generation Build(
        ImmutableArray<CatalogCardFacts> cards,
        SupportManifestSource source,
        ImmutableArray<string> untestedTemplates,
        IReadOnlyDictionary<string, VerifiedCase>? verifiedCases = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        var cases = verifiedCases ?? VerifiedRegistry.Cases;
        var ordered = cards.OrderBy(static card => card.OracleCardId, StringComparer.Ordinal).ToImmutableArray();
        var results = ImmutableArray.CreateBuilder<(CatalogCardFacts, CompiledCard, SupportTier)>();
        var rows = new List<string>();
        foreach (var facts in ordered)
        {
            var compiled = OracleCompiler.Compile(facts);
            var scenario = compiled.Outcome == CompilationOutcome.Complete ? GeneratedScenario.Evaluate(compiled.Capability!) : (GeneratedScenarioResult?)null;
            var tier = SupportTiers.Evaluate(compiled, untestedTemplates, scenario);
            if (tier.Tier == SupportTiers.Covered && cases.TryGetValue(facts.Name, out var verifiedCase))
            {
                tier = SupportTiers.Evaluate(compiled, untestedTemplates, scenario, VerifiedRegistry.Evaluate(verifiedCase, compiled));
            }

            results.Add((facts, compiled, tier));
            var inputDigest = OracleCompilationInput.Of(facts).Digest;
            var stored = OracleCompiler.StoredFaces(facts);
            for (var face = 0; face < stored.Length; face++)
            {
                rows.Add(Line(RulesValue.Map(
                [
                    ("oracleId", facts.OracleCardId),
                    ("name", facts.Name),
                    ("inputDigest", inputDigest),
                    ("recordsDigest", compiled.RecordsDigest),
                    ("outcome", OracleCompiler.NameOf(compiled.Outcome)),
                    ("tier", tier.Tier),
                    ("tierReasons", RulesValue.List(tier.Reasons.Select(TierReason))),
                    ("face", (long)face),
                    ("textDigest", OracleCompiler.TextDigest(stored[face].Text)),
                    ("reasons", RulesValue.List(compiled.Reasons.Where(reason => reason.Face == face).Select(Reason))),
                    ("treeDigest", face < compiled.Faces.Length ? compiled.Faces[face].TreeDigest : null),
                ])));
            }
        }

        var cardResults = results.ToImmutable();
        var header = Line(RulesValue.Map(
        [
            ("format", Format),
            ("parserVersion", OracleGrammar.ParserVersion),
            ("grammarDigest", OracleGrammar.Starter.Digest),
            ("source", Source(source)),
            ("cards", (long)ordered.Length),
            ("rows", (long)rows.Count),
            ("counts", RulesValue.Map(
            [
                ("outcome", Counts(Outcomes, cardResults.Select(static card => OracleCompiler.NameOf(card.Item2.Outcome)))),
                ("tier", Counts(Tiers, cardResults.Select(static card => card.Item3.Tier))),
            ])),
        ]));
        return new Generation(Parse([header, .. rows]), cardResults);
    }

    /// <summary>Parses manifest text, one canonical JSON value per line.</summary>
    public static ParsedManifest Parse(string text) => Parse([.. text.Split('\n').Where(static line => line.Length > 0)]);

    public static ParsedManifest Parse(ImmutableArray<string> lines)
    {
        using var header = JsonDocument.Parse(lines[0]);
        var root = header.RootElement;
        var source = root.GetProperty("source");
        return new ParsedManifest(
            new ManifestHeader(
                Text(root, "format")!,
                Text(root, "parserVersion")!,
                Text(root, "grammarDigest")!,
                new SupportManifestSource { Kind = Text(source, "kind")!, CardsSha256 = Text(source, "cardsSha256")!, ManifestSha256 = Text(source, "manifestSha256") },
                root.GetProperty("cards").GetInt64(),
                root.GetProperty("rows").GetInt64()),
            [.. lines.Skip(1).Select(ParseRow)],
            lines);
    }

    /// <summary>The source-mismatch message, or null when the header pins the given source files.</summary>
    public static string? SourceMismatch(ManifestHeader header, SupportManifestSource source)
    {
        ArgumentNullException.ThrowIfNull(header);
        ArgumentNullException.ThrowIfNull(source);
        return header.Source == source
            ? null
            : "Source mismatch: the support manifest pins the " + Describe(header.Source) + ", but the committed source is the " + Describe(source) +
              ". Its card file was replaced without regenerating the manifest. Regenerate it with: " + RegenerateCommand;

        static string Describe(SupportManifestSource source) =>
            source.Kind + " cards " + source.CardsSha256 + (source.ManifestSha256 is { } manifest ? " and seed manifest " + manifest : "");
    }

    /// <summary>The version-mismatch message, or null when the header holds the current parser version and grammar digest.</summary>
    public static string? VersionMismatch(ManifestHeader header, string parserVersion, string grammarDigest) =>
        header.ParserVersion == parserVersion && header.GrammarDigest == grammarDigest
            ? null
            : "Version mismatch: the support manifest was built by " + header.ParserVersion + " with grammar " + header.GrammarDigest +
              ", but the compiler is " + parserVersion + " with grammar " + grammarDigest + ". Regenerate it with: " + RegenerateCommand;

    /// <summary>
    /// The writer guard of design Decision 9: with the parser version and grammar digest unchanged, a
    /// row whose input digest is unchanged must keep its outcome and tree digest. Returns each violation.
    /// </summary>
    public static ImmutableArray<string> GuardViolations(ParsedManifest committed, ParsedManifest generated)
    {
        if (committed.Header.ParserVersion != generated.Header.ParserVersion || committed.Header.GrammarDigest != generated.Header.GrammarDigest)
        {
            return [];
        }

        var before = committed.Rows.ToDictionary(static row => (row.OracleId, row.Face));
        return
        [
            .. generated.Rows
                .Where(row => before.TryGetValue((row.OracleId, row.Face), out var old) && old.InputDigest == row.InputDigest && (old.Outcome != row.Outcome || old.TreeDigest != row.TreeDigest))
                .Select(static row => row.OracleId + " face " + row.Face.ToString(CultureInfo.InvariantCulture) + " (" + row.Name + ") changed its outcome or tree with an unchanged input"),
        ];
    }

    /// <summary>
    /// Null when the committed file's bytes equal the regeneration's; otherwise the changed rows by
    /// kind, or, when the rows agree, a note that the bytes differ outside them.
    /// </summary>
    public static string? FileDifferences(byte[] committedFile, ParsedManifest generated)
    {
        ArgumentNullException.ThrowIfNull(committedFile);
        ArgumentNullException.ThrowIfNull(generated);
        if (committedFile.AsSpan().SequenceEqual(generated.Bytes))
        {
            return null;
        }

        try
        {
            return Differences(Parse(Encoding.UTF8.GetString(committedFile)), generated)
                ?? "The committed manifest's bytes differ from the regeneration outside its lines (line endings, blank lines, or the final newline).";
        }
        catch (Exception exception) when (exception is JsonException or ArgumentException or InvalidOperationException or KeyNotFoundException or IndexOutOfRangeException)
        {
            return "The committed manifest does not parse (" + exception.Message + "); check out or delete the file, then regenerate it.";
        }
    }

    /// <summary>
    /// Writes the regeneration to <paramref name="path"/> after the writer guard of design Decision 9,
    /// and returns what changed. Throws, leaving the file as it was, when the guard refuses. A
    /// committed file of another format is replaced without the guard, since its rows cannot be
    /// compared with the current format's.
    /// </summary>
    public static string Write(string path, ParsedManifest generated)
    {
        ArgumentNullException.ThrowIfNull(generated);
        var differences = "new manifest";
        if (File.Exists(path) && CommittedFormat(path) is { } format && format != Format)
        {
            differences = "format changed from " + format + " to " + Format;
        }
        else if (File.Exists(path))
        {
            var committedFile = File.ReadAllBytes(path);
            ParsedManifest committed;
            try
            {
                committed = Parse(Encoding.UTF8.GetString(committedFile));
            }
            catch (Exception exception) when (exception is JsonException or ArgumentException or InvalidOperationException or KeyNotFoundException or IndexOutOfRangeException)
            {
                throw new InvalidOperationException("The committed support manifest does not parse, so the writer guard cannot run; check out or delete the file, then regenerate it.", exception);
            }

            var violations = GuardViolations(committed, generated);
            if (!violations.IsEmpty)
            {
                throw new InvalidOperationException(
                    "Refusing to write the support manifest: compile output changed without a parser version or grammar change.\n" + string.Join('\n', violations.Take(ListedRowsPerKind)));
            }

            differences = FileDifferences(committedFile, generated) ?? "no changes";
        }

        File.WriteAllBytes(path, generated.Bytes);
        return "wrote the support manifest\n" + differences;
    }

    /// <summary>
    /// The changed rows by kind (tier gained, tier lost, outcome changed, tree changed, other change,
    /// added, removed), with up to 50 of each, or null when the bytes match. A tier is gained or lost
    /// when it moves between <c>not_supported</c> and either supported tier, <c>covered</c> or <c>verified</c>.
    /// </summary>
    public static string? Differences(ParsedManifest committed, ParsedManifest generated)
    {
        if (committed.Bytes.AsSpan().SequenceEqual(generated.Bytes))
        {
            return null;
        }

        var kinds = new SortedDictionary<string, List<string>>(StringComparer.Ordinal);
        void Add(string kind, ManifestRow row) =>
            (kinds.TryGetValue(kind, out var list) ? list : kinds[kind] = []).Add(row.OracleId + " face " + row.Face.ToString(CultureInfo.InvariantCulture) + " " + row.Name);

        var before = committed.Rows.ToDictionary(static row => (row.OracleId, row.Face));
        var after = generated.Rows.ToDictionary(static row => (row.OracleId, row.Face));
        foreach (var row in generated.Rows)
        {
            if (!before.TryGetValue((row.OracleId, row.Face), out var old))
            {
                Add("added", row);
                continue;
            }

            if (old.Line == row.Line)
            {
                continue;
            }

            var classified = false;
            if (!Supported(old.Tier) && Supported(row.Tier))
            {
                Add("tier gained", row);
                classified = true;
            }

            if (Supported(old.Tier) && !Supported(row.Tier))
            {
                Add("tier lost", row);
                classified = true;
            }

            if (old.Outcome != row.Outcome)
            {
                Add("outcome changed", row);
                classified = true;
            }

            if (old.TreeDigest != row.TreeDigest)
            {
                Add("tree changed", row);
                classified = true;
            }

            if (!classified)
            {
                Add("other change", row);
            }
        }

        foreach (var row in committed.Rows.Where(row => !after.ContainsKey((row.OracleId, row.Face))))
        {
            Add("removed", row);
        }

        var text = new StringBuilder("The support manifest differs from its regeneration. Review the changes and regenerate it with: ").Append(RegenerateCommand).Append('\n');
        if (committed.Lines[0] != generated.Lines[0])
        {
            text.Append("header changed\n");
        }

        foreach (var (kind, rows) in kinds)
        {
            text.Append(kind).Append(": ").Append(rows.Count.ToString(CultureInfo.InvariantCulture)).Append('\n');
            foreach (var row in rows.Take(ListedRowsPerKind))
            {
                text.Append("  ").Append(row).Append('\n');
            }
        }

        return text.ToString();
    }

    /// <summary>The counts by outcome and tier, and the reason codes, productions, and capabilities that block the most cards.</summary>
    public static string Summary(Generation generation)
    {
        var cards = generation.Cards;
        var text = new StringBuilder();
        text.Append("cards ").Append(cards.Length.ToString(CultureInfo.InvariantCulture))
            .Append(", rows ").Append(generation.Manifest.Rows.Length.ToString(CultureInfo.InvariantCulture)).Append('\n');
        Section("outcome", cards.Select(static card => OracleCompiler.NameOf(card.Compiled.Outcome)), int.MaxValue);
        Section("tier", cards.Select(static card => card.Tier.Tier), int.MaxValue);
        Section("tier reason", cards.SelectMany(static card => card.Tier.Reasons.Select(static reason => reason.Detail is null ? reason.Code : reason.Code + " " + reason.Detail).Distinct(StringComparer.Ordinal)), int.MaxValue);
        Section("blocking reason code", cards.SelectMany(static card => card.Compiled.Reasons.Select(static reason => reason.Code).Distinct(StringComparer.Ordinal)), ListedBlockers);
        Section(
            "blocking production",
            cards.SelectMany(static card => card.Compiled.Faces.SelectMany(static face => face.Nodes).Where(static node => !node.Lowerable).Select(static node => node.Rule).Distinct(StringComparer.Ordinal)),
            ListedBlockers);
        Section(
            "blocking capability",
            cards.SelectMany(static card => card.Compiled.Reasons.Select(static reason => reason.Capability).OfType<string>().Distinct(StringComparer.Ordinal)),
            ListedBlockers);
        Section(
            "blocking characteristic",
            cards.SelectMany(static card => card.Compiled.Reasons.Where(static reason => reason.Code == CompilationReasons.CharacteristicNotModeled).Select(static reason => reason.Detail!).Distinct(StringComparer.Ordinal)),
            ListedBlockers);
        return text.ToString();

        void Section(string title, IEnumerable<string> values, int limit)
        {
            foreach (var group in values.GroupBy(static value => value, StringComparer.Ordinal)
                .OrderByDescending(static group => group.Count()).ThenBy(static group => group.Key, StringComparer.Ordinal).Take(limit))
            {
                text.Append(title).Append(' ').Append(group.Key).Append(": ").Append(group.Count().ToString(CultureInfo.InvariantCulture)).Append(" cards\n");
            }
        }
    }

    /// <summary>The format the committed file's first line names, or null when it names none.</summary>
    private static string? CommittedFormat(string path)
    {
        try
        {
            using var header = JsonDocument.Parse(File.ReadLines(path).FirstOrDefault() ?? "");
            return header.RootElement.ValueKind == JsonValueKind.Object ? Text(header.RootElement, "format") : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string Line(RulesValue value) => Encoding.UTF8.GetString(CanonicalWriter.Write(value));

    private static bool Supported(string tier) => tier is SupportTiers.Covered or SupportTiers.Verified;

    private static RulesMap Source(SupportManifestSource source) => RulesValue.Map(
        source.ManifestSha256 is { } manifest
            ? [("kind", source.Kind), ("cardsSha256", source.CardsSha256), ("manifestSha256", manifest)]
            : [("kind", source.Kind), ("cardsSha256", source.CardsSha256)]);

    private static RulesMap Counts(ImmutableArray<string> keys, IEnumerable<string> values)
    {
        var tally = values.GroupBy(static value => value, StringComparer.Ordinal).ToDictionary(static group => group.Key, static group => (long)group.Count(), StringComparer.Ordinal);
        return RulesValue.Map(keys.Select(key => (key, (RulesValue)(tally.TryGetValue(key, out var count) ? count : 0L))));
    }

    private static RulesValue TierReason(SupportTierReason reason) => RulesValue.Map(
        reason.Detail is null ? [("code", reason.Code)] : [("code", reason.Code), ("detail", reason.Detail)]);

    private static RulesValue Reason(CompilationReason reason)
    {
        var entries = new List<(string, RulesValue)> { ("code", reason.Code) };
        if (reason.Span is { } span)
        {
            entries.Add(("start", (long)span.Start));
            entries.Add(("end", (long)span.End));
        }

        if (reason.Capability is { } capability)
        {
            entries.Add(("capability", capability));
        }

        if (reason.Detail is { } detail)
        {
            entries.Add(("detail", detail));
        }

        return RulesValue.Map(entries);
    }

    private static ManifestRow ParseRow(string line)
    {
        using var document = JsonDocument.Parse(line);
        var row = document.RootElement;
        return new ManifestRow(
            Text(row, "oracleId")!,
            Text(row, "name")!,
            row.GetProperty("face").GetInt64(),
            Text(row, "inputDigest")!,
            Text(row, "recordsDigest"),
            Text(row, "outcome")!,
            Text(row, "tier")!,
            Text(row, "treeDigest"),
            line);
    }

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
