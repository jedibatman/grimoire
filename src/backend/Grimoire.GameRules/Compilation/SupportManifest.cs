using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Snapshots;

namespace Grimoire.GameRules.Compilation;

/// <summary>Whether parsed manifest lines gave a manifest this library can assess against.</summary>
public enum SupportManifestAvailability
{
    /// <summary>The lines are a well-formed manifest of the current format, parser version, and grammar digest; written <c>available</c>.</summary>
    Available,

    /// <summary>A line is not well formed, or the format is not the current one; written <c>manifest_malformed</c>.</summary>
    ManifestMalformed,

    /// <summary>The header names another parser version or grammar digest; written <c>manifest_version_mismatch</c>.</summary>
    ManifestVersionMismatch,
}

/// <summary>The files a manifest was built from: its kind, <c>seed</c> or <c>fixture</c>, and their SHA-256 digests.</summary>
public sealed record SupportManifestSource
{
    public const string Seed = "seed";
    public const string Fixture = "fixture";

    /// <summary><see cref="Seed"/> or <see cref="Fixture"/>.</summary>
    public required string Kind { get; init; }

    /// <summary>The lowercase hex SHA-256 of the source's card file.</summary>
    public required string CardsSha256 { get; init; }

    /// <summary>The lowercase hex SHA-256 of the seed's manifest; null for a fixture source.</summary>
    public string? ManifestSha256 { get; init; }
}

/// <summary>A manifest's header line.</summary>
public sealed record SupportManifestHeader
{
    public required string Format { get; init; }

    public required string ParserVersion { get; init; }

    public required string GrammarDigest { get; init; }

    /// <summary>The files the manifest was built from; null for a manifest built from rows in memory.</summary>
    public SupportManifestSource? Source { get; init; }

    /// <summary>The number of cards.</summary>
    public long Cards { get; init; }

    /// <summary>The number of rows: one per face of every card.</summary>
    public long Rows { get; init; }

    /// <summary>The number of cards with each outcome, <c>complete</c>, <c>failed</c>, and <c>partial</c>.</summary>
    public ImmutableSortedDictionary<string, long> OutcomeCounts
    {
        get;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            field = SortedKeyed.Ordinal(value);
        }
    } = SortedKeyed.Empty<long>();

    /// <summary>The number of cards with each tier, <c>covered</c>, <c>not_supported</c>, and <c>verified</c>.</summary>
    public ImmutableSortedDictionary<string, long> TierCounts
    {
        get;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            field = SortedKeyed.Ordinal(value);
        }
    } = SortedKeyed.Empty<long>();
}

/// <summary>One face of a manifest card: its index, its text digest, its tree digest, null without a tree, and its recorded reasons.</summary>
public sealed record SupportManifestFace
{
    public required int Index { get; init; }

    /// <summary>The canonical hash of the face's stored Oracle text under the caller tag <c>oracle-text</c>.</summary>
    public required string TextDigest { get; init; }

    /// <summary>The canonical hash of the face's tree under the caller tag <c>oracle-tree</c>, or null without a tree.</summary>
    public string? TreeDigest { get; init; }

    /// <summary>The reasons the manifest records on this face, in file order; read only, never compared by an assessment.</summary>
    public ImmutableArray<SupportManifestFaceReason> Reasons { get; init; } = [];

    /// <summary>Faces are equal when their fields and their reasons, in order, are equal.</summary>
    public bool Equals(SupportManifestFace? other) =>
        other is not null && Index == other.Index && TextDigest == other.TextDigest && TreeDigest == other.TreeDigest &&
        Reasons.IsDefault == other.Reasons.IsDefault && (Reasons.IsDefault || Reasons.SequenceEqual(other.Reasons));

    /// <summary>
    /// Hashes only the index and reason count, which equal faces share. String hashes are randomized
    /// per process, so the library's purity rules keep them out.
    /// </summary>
    public override int GetHashCode() => unchecked((Index * 397) ^ (Reasons.IsDefault ? -1 : Reasons.Length));
}

/// <summary>
/// One card's manifest row: the card-level fields its face rows repeat, and its faces in index order.
/// </summary>
public sealed record SupportManifestRow
{
    public required string OracleId { get; init; }

    public required string Name { get; init; }

    /// <summary>The canonical hash of every catalog fact the compiler reads, under the caller tag <c>oracle-input</c>; never compared by an assessment.</summary>
    public required string InputDigest { get; init; }

    /// <summary>The canonical hash of the card's printed mana costs and lowered records under the caller tag <c>oracle-records</c>; null unless Complete.</summary>
    public string? RecordsDigest { get; init; }

    /// <summary><c>complete</c>, <c>partial</c>, or <c>failed</c>.</summary>
    public required string Outcome { get; init; }

    /// <summary><c>not_supported</c>, <c>covered</c>, or <c>verified</c>.</summary>
    public required string Tier { get; init; }

    /// <summary>The tier reasons, from <see cref="SupportTierReasons"/>.</summary>
    public ImmutableArray<SupportTierReason> TierReasons { get; init; } = [];

    /// <summary>The card's faces in index order.</summary>
    public ImmutableArray<SupportManifestFace> Faces { get; init; } = [];
}

/// <summary>The result of parsing manifest lines: the availability, the manifest, and the header when one was read.</summary>
public sealed record SupportManifestParse
{
    internal SupportManifestParse(SupportManifestAvailability availability, SupportManifest manifest, SupportManifestHeader? header)
    {
        Availability = availability;
        Manifest = manifest;
        Header = header;
    }

    public SupportManifestAvailability Availability { get; }

    /// <summary>The parsed manifest when <see cref="Availability"/> is available, and <see cref="SupportManifest.Unavailable"/> otherwise.</summary>
    public SupportManifest Manifest { get; }

    /// <summary>The header when the first line is a well-formed header of the current format, including one of another version.</summary>
    public SupportManifestHeader? Header { get; }
}

/// <summary>
/// The support manifest of design Decisions 8 and 9: per Oracle ID, the facts a card's live compile
/// must still agree with and the tier its evidence earned. The library does no I/O: a caller reads the
/// file and passes its lines to <see cref="Parse"/>, or holds <see cref="Unavailable"/> when it has none.
/// </summary>
public sealed class SupportManifest
{
    /// <summary>The current manifest format.</summary>
    public const string Format = "rules-support-manifest-v2";

    private static readonly ImmutableArray<string> Outcomes =
        [OracleCompiler.NameOf(CompilationOutcome.Complete), OracleCompiler.NameOf(CompilationOutcome.Failed), OracleCompiler.NameOf(CompilationOutcome.Partial)];

    private static readonly string Complete = OracleCompiler.NameOf(CompilationOutcome.Complete);
    private static readonly ImmutableArray<string> Tiers = [SupportTiers.Covered, SupportTiers.NotSupported, SupportTiers.Verified];
    private const int DigestLength = 64;

    private SupportManifest(SupportManifestHeader? header, ImmutableSortedDictionary<string, SupportManifestRow> rows)
    {
        Header = header;
        Rows = rows;
    }

    /// <summary>The manifest a caller holds when it has none; every assessment against it is <c>unavailable</c>.</summary>
    public static SupportManifest Unavailable { get; } = new(null, SortedKeyed.Empty<SupportManifestRow>());

    /// <summary>Whether this manifest can assess cards; false only for <see cref="Unavailable"/>.</summary>
    public bool IsAvailable => Header is not null;

    /// <summary>The header; null for <see cref="Unavailable"/>.</summary>
    public SupportManifestHeader? Header { get; }

    /// <summary>The card rows by Oracle ID, in ordinal order.</summary>
    public ImmutableSortedDictionary<string, SupportManifestRow> Rows { get; }

    /// <summary>
    /// Parses manifest lines: a header line, then one row per face ordered by Oracle ID and face index.
    /// A line that is not well formed, a format other than <see cref="Format"/>, or counts that disagree
    /// with the rows give <see cref="SupportManifestAvailability.ManifestMalformed"/>; a header naming
    /// another parser version or grammar digest gives
    /// <see cref="SupportManifestAvailability.ManifestVersionMismatch"/>. Neither throws.
    /// </summary>
    public static SupportManifestParse Parse(IEnumerable<string> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        SupportManifestHeader? header = null;
        var cards = SortedKeyed.Builder<SupportManifestRow>();
        SupportManifestRow? current = null;
        var faces = ImmutableArray.CreateBuilder<SupportManifestFace>();
        var faceRows = 0L;
        var order = ImmutableArray.CreateBuilder<string>();
        foreach (var line in lines)
        {
            if (header is null)
            {
                header = line is not null && SupportManifestJson.TryParse(line) is RulesMap headerMap ? ReadHeader(headerMap) : null;
                if (header is null)
                {
                    return Malformed(null);
                }

                if (header.ParserVersion != OracleCompilation.ParserVersion || header.GrammarDigest != OracleCompilation.GrammarDigest)
                {
                    return new SupportManifestParse(SupportManifestAvailability.ManifestVersionMismatch, Unavailable, header);
                }

                continue;
            }

            faceRows++;
            if (line is null || SupportManifestJson.TryParse(line) is not RulesMap rowMap || ReadFaceRow(rowMap) is not { } parsed)
            {
                return Malformed(header);
            }

            var (row, face) = parsed;

            if (current is not null && row.OracleId == current.OracleId)
            {
                if (!SameCardFields(current, row) || face.Index != faces.Count)
                {
                    return Malformed(header);
                }

                faces.Add(face);
                continue;
            }

            if (face.Index != 0 || cards.ContainsKey(row.OracleId))
            {
                return Malformed(header);
            }

            if (current is not null)
            {
                cards.Add(current.OracleId, current with { Faces = faces.ToImmutable() });
            }

            current = row;
            order.Add(row.OracleId);
            faces.Clear();
            faces.Add(face);
        }

        if (header is null)
        {
            return Malformed(null);
        }

        if (current is not null)
        {
            cards.Add(current.OracleId, current with { Faces = faces.ToImmutable() });
        }

        // The sorted rows' keys match the order the cards were read in only when the lines were ordered by Oracle ID.
        var rows = cards.ToImmutable();
        if (!rows.Keys.SequenceEqual(order, StringComparer.Ordinal) || rows.Values.Any(static row => RowProblem(row) is not null) ||
            header.Cards != rows.Count || header.Rows != faceRows ||
            !SameCounts(header.OutcomeCounts, Counts(Outcomes, rows.Values.Select(static row => row.Outcome))) ||
            !SameCounts(header.TierCounts, Counts(Tiers, rows.Values.Select(static row => row.Tier))))
        {
            return Malformed(header);
        }

        return new SupportManifestParse(SupportManifestAvailability.Available, new SupportManifest(header, rows), header);
    }

    /// <summary>
    /// An available manifest holding <paramref name="rows"/>, under this library's format, parser
    /// version, and grammar digest, with no source. It is for tests that use synthetic cards, with rows
    /// from <see cref="SupportManifestRows.FromCompilation"/>; production code parses the committed file.
    /// </summary>
    /// <exception cref="ArgumentException">Two rows share an Oracle ID, or a row is not well formed.</exception>
    public static SupportManifest FromRows(IEnumerable<SupportManifestRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var cards = SortedKeyed.Builder<SupportManifestRow>();
        foreach (var row in rows)
        {
            ArgumentNullException.ThrowIfNull(row, nameof(rows));
            if (RowProblem(row) is { } problem)
            {
                throw new ArgumentException("The row for " + row.OracleId + " is not well formed: " + problem + ".", nameof(rows));
            }

            if (cards.ContainsKey(row.OracleId))
            {
                throw new ArgumentException("More than one row names " + row.OracleId + ".", nameof(rows));
            }

            cards.Add(row.OracleId, row);
        }

        var built = cards.ToImmutable();
        return new SupportManifest(
            new SupportManifestHeader
            {
                Format = Format,
                ParserVersion = OracleCompilation.ParserVersion,
                GrammarDigest = OracleCompilation.GrammarDigest,
                Cards = built.Count,
                Rows = built.Values.Sum(static row => (long)row.Faces.Length),
                OutcomeCounts = Counts(Outcomes, built.Values.Select(static row => row.Outcome)),
                TierCounts = Counts(Tiers, built.Values.Select(static row => row.Tier)),
            },
            built);
    }

    /// <summary>
    /// The one support predicate (design Decision 9). It compiles the card live and returns the
    /// compiled capability with a state: <c>unavailable</c> for <see cref="Unavailable"/>;
    /// <c>not_assessed</c> when no row names the card's Oracle ID; <c>stale</c> when the live compile
    /// differs from the row in its face count, any face's text or tree digest, its outcome, or its
    /// records digest; and <c>current</c> otherwise, with the row's tier and tier reasons. The input
    /// digest is never compared: it covers facts the compiler does not read, such as legalities.
    /// </summary>
    public SupportAssessment Assess(CatalogCardFacts facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        var compiled = OracleCompiler.Compile(facts);
        var capability = compiled.Outcome == CompilationOutcome.Complete ? compiled.Capability : null;
        if (!IsAvailable)
        {
            return new SupportAssessment(SupportAssessmentState.Unavailable, null, capability);
        }

        if (!Rows.TryGetValue(facts.OracleCardId, out var row))
        {
            return new SupportAssessment(SupportAssessmentState.NotAssessed, null, capability);
        }

        return new SupportAssessment(Agrees(row, facts, compiled) ? SupportAssessmentState.Current : SupportAssessmentState.Stale, row, capability);
    }

    /// <summary>Whether the live compile agrees with the row on everything an assessment compares.</summary>
    private static bool Agrees(SupportManifestRow row, CatalogCardFacts facts, CompiledCard compiled)
    {
        var stored = OracleCompiler.StoredFaces(facts);
        if (row.Faces.Length != stored.Length || row.Outcome != OracleCompiler.NameOf(compiled.Outcome) || row.RecordsDigest != compiled.RecordsDigest)
        {
            return false;
        }

        for (var index = 0; index < stored.Length; index++)
        {
            var treeDigest = index < compiled.Faces.Length ? compiled.Faces[index].TreeDigest : null;
            if (row.Faces[index].TextDigest != OracleCompiler.TextDigest(stored[index].Text) || row.Faces[index].TreeDigest != treeDigest)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Why a row is not well formed, or null when it is.</summary>
    internal static string? RowProblem(SupportManifestRow row)
    {
        if (string.IsNullOrEmpty(row.OracleId) || row.Name is null)
        {
            return "it has no Oracle ID or name";
        }

        if (!IsDigest(row.InputDigest) || (row.RecordsDigest is not null && !IsDigest(row.RecordsDigest)))
        {
            return "a digest is not 64 lowercase hex digits";
        }

        if (!Outcomes.Contains(row.Outcome, StringComparer.Ordinal) || !Tiers.Contains(row.Tier, StringComparer.Ordinal))
        {
            return "its outcome or tier is unknown";
        }

        if ((row.Outcome == Complete) != (row.RecordsDigest is not null))
        {
            return "it has a records digest exactly when it is complete";
        }

        if (row.Tier != SupportTiers.NotSupported && row.Outcome != Complete)
        {
            return "a supported tier needs a complete outcome";
        }

        if (row.TierReasons.IsDefault || row.TierReasons.Any(static reason => reason is null || !SupportTierReasons.All.Contains(reason.Code)))
        {
            return "a tier reason is unknown";
        }

        if (row.Faces.IsDefaultOrEmpty || row.Faces.Where(static (face, index) => face is null || face.Index != index || !IsDigest(face.TextDigest) ||
                (face.TreeDigest is not null && !IsDigest(face.TreeDigest))).Any())
        {
            return "its faces are missing, out of order, or carry a malformed digest";
        }

        if (row.Faces.Any(static face => face.Reasons.IsDefault || face.Reasons.Any(static reason => !IsWellFormed(reason))))
        {
            return "a face reason is not well formed";
        }

        return null;
    }

    private static SupportManifestParse Malformed(SupportManifestHeader? header) =>
        new(SupportManifestAvailability.ManifestMalformed, Unavailable, header);

    private static SupportManifestHeader? ReadHeader(RulesMap header)
    {
        if (Text(header, "format") != Format || Text(header, "parserVersion") is not { } parserVersion ||
            Text(header, "grammarDigest") is not { } grammarDigest || !header.Entries.TryGetValue("source", out var sourceValue) ||
            sourceValue is not RulesMap source || Text(source, "kind") is not { } kind || Text(source, "cardsSha256") is not { } cardsSha256 ||
            !IsDigest(cardsSha256) || Integer(header, "cards") is not { } cards || Integer(header, "rows") is not { } rows ||
            !header.Entries.TryGetValue("counts", out var countsValue) || countsValue is not RulesMap counts ||
            CountMap(counts, "outcome") is not { } outcomeCounts || CountMap(counts, "tier") is not { } tierCounts)
        {
            return null;
        }

        var manifestSha256 = Text(source, "manifestSha256");
        var sourceWellFormed = kind switch
        {
            SupportManifestSource.Seed => manifestSha256 is not null && IsDigest(manifestSha256),
            SupportManifestSource.Fixture => !source.Entries.ContainsKey("manifestSha256"),
            _ => false,
        };
        if (!sourceWellFormed)
        {
            return null;
        }

        return new SupportManifestHeader
        {
            Format = Format,
            ParserVersion = parserVersion,
            GrammarDigest = grammarDigest,
            Source = new SupportManifestSource { Kind = kind, CardsSha256 = cardsSha256, ManifestSha256 = manifestSha256 },
            Cards = cards,
            Rows = rows,
            OutcomeCounts = outcomeCounts,
            TierCounts = tierCounts,
        };
    }

    /// <summary>One face row as a card row holding that face, and the face; null when a field is missing or malformed.</summary>
    private static (SupportManifestRow Row, SupportManifestFace Face)? ReadFaceRow(RulesMap row)
    {
        if (Text(row, "oracleId") is not { } oracleId || Text(row, "name") is not { } name || Text(row, "inputDigest") is not { } inputDigest ||
            !NullableText(row, "recordsDigest", out var recordsDigest) || Text(row, "outcome") is not { } outcome || Text(row, "tier") is not { } tier ||
            !row.Entries.TryGetValue("tierReasons", out var tierReasonsValue) || tierReasonsValue is not RulesList tierReasonList ||
            Integer(row, "face") is not { } face || face is < 0 or > int.MaxValue || Text(row, "textDigest") is not { } textDigest ||
            !row.Entries.TryGetValue("reasons", out var reasonsValue) || reasonsValue is not RulesList reasonList ||
            !NullableText(row, "treeDigest", out var treeDigest))
        {
            return null;
        }

        var faceReasons = ImmutableArray.CreateBuilder<SupportManifestFaceReason>(reasonList.Items.Length);
        foreach (var item in reasonList.Items)
        {
            if (item is not RulesMap reasonMap || ReadFaceReason(reasonMap) is not { } faceReason)
            {
                return null;
            }

            faceReasons.Add(faceReason);
        }

        var tierReasons = ImmutableArray.CreateBuilder<SupportTierReason>();
        foreach (var item in tierReasonList.Items)
        {
            if (item is not RulesMap reason || Text(reason, "code") is not { } code || !NullableTextOrAbsent(reason, "detail", out var detail))
            {
                return null;
            }

            tierReasons.Add(new SupportTierReason(code, detail));
        }

        var parsedFace = new SupportManifestFace { Index = (int)face, TextDigest = textDigest, TreeDigest = treeDigest, Reasons = faceReasons.MoveToImmutable() };
        return (
            new SupportManifestRow
            {
                OracleId = oracleId,
                Name = name,
                InputDigest = inputDigest,
                RecordsDigest = recordsDigest,
                Outcome = outcome,
                Tier = tier,
                TierReasons = tierReasons.ToImmutable(),
                Faces = [parsedFace],
            },
            parsedFace);
    }

    /// <summary>One face reason; null when its code is missing or empty, a text field holds another value, an offset is not an integer in <c>0..int.MaxValue</c>, or its span is not both ends or neither with start no greater than end.</summary>
    private static SupportManifestFaceReason? ReadFaceReason(RulesMap reason)
    {
        if (Text(reason, "code") is not { } code || !NullableTextOrAbsent(reason, "capability", out var capability) ||
            !NullableTextOrAbsent(reason, "detail", out var detail) || !Offset(reason, "start", out var start) || !Offset(reason, "end", out var end))
        {
            return null;
        }

        var parsed = new SupportManifestFaceReason { Code = code, Capability = capability, Detail = detail, Start = start, End = end };
        return IsWellFormed(parsed) ? parsed : null;
    }

    /// <summary>A face reason is well formed when its code is not empty and its span has both ends or neither, with start no greater than end.</summary>
    private static bool IsWellFormed(SupportManifestFaceReason? reason) =>
        reason is not null && !string.IsNullOrEmpty(reason.Code) && (reason.Start is null) == (reason.End is null) &&
        (reason.Start is null || (reason.Start >= 0 && reason.Start <= reason.End));

    /// <summary>An offset field that may be absent, or a non-negative integer that fits in an <see cref="int"/>.</summary>
    private static bool Offset(RulesMap map, string name, out int? offset)
    {
        offset = null;
        if (!map.Entries.TryGetValue(name, out var value))
        {
            return true;
        }

        if (value is not RulesInteger { Value: >= 0 and <= int.MaxValue } integer)
        {
            return false;
        }

        offset = (int)integer.Value;
        return true;
    }

    private static bool SameCardFields(SupportManifestRow left, SupportManifestRow right) =>
        left.OracleId == right.OracleId && left.Name == right.Name && left.InputDigest == right.InputDigest &&
        left.RecordsDigest == right.RecordsDigest && left.Outcome == right.Outcome && left.Tier == right.Tier &&
        left.TierReasons.SequenceEqual(right.TierReasons);

    private static ImmutableSortedDictionary<string, long> Counts(ImmutableArray<string> keys, IEnumerable<string> values)
    {
        var counts = SortedKeyed.Builder<long>();
        foreach (var key in keys)
        {
            counts[key] = 0;
        }

        foreach (var value in values)
        {
            counts[value] = counts.TryGetValue(value, out var count) ? count + 1 : 1;
        }

        return counts.ToImmutable();
    }

    private static bool SameCounts(ImmutableSortedDictionary<string, long> left, ImmutableSortedDictionary<string, long> right) =>
        left.Count == right.Count && left.All(entry => right.TryGetValue(entry.Key, out var count) && count == entry.Value);

    private static ImmutableSortedDictionary<string, long>? CountMap(RulesMap counts, string name)
    {
        if (!counts.Entries.TryGetValue(name, out var value) || value is not RulesMap map)
        {
            return null;
        }

        var result = SortedKeyed.Builder<long>();
        foreach (var entry in map.Entries)
        {
            if (entry.Value is not RulesInteger { Value: >= 0 } count)
            {
                return null;
            }

            result.Add(entry.Key, count.Value);
        }

        return result.ToImmutable();
    }

    private static string? Text(RulesMap map, string name) =>
        map.Entries.TryGetValue(name, out var value) && value is RulesText text ? text.Value : null;

    private static long? Integer(RulesMap map, string name) =>
        map.Entries.TryGetValue(name, out var value) && value is RulesInteger integer ? integer.Value : null;

    /// <summary>A field that must be present, holding text or null.</summary>
    private static bool NullableText(RulesMap map, string name, out string? text)
    {
        text = null;
        if (!map.Entries.TryGetValue(name, out var value))
        {
            return false;
        }

        text = (value as RulesText)?.Value;
        return value is RulesText or RulesNull;
    }

    /// <summary>A field that may be absent, null, or text.</summary>
    private static bool NullableTextOrAbsent(RulesMap map, string name, out string? text)
    {
        text = null;
        return !map.Entries.ContainsKey(name) || NullableText(map, name, out text);
    }

    private static bool IsDigest(string? value) =>
        value is { Length: DigestLength } && value.All(static character => character is >= '0' and <= '9' or >= 'a' and <= 'f');
}
