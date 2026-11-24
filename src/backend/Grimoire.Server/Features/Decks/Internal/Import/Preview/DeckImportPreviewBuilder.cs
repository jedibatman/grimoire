using System.Collections.Immutable;
using System.Data.Common;
using System.Numerics;
using System.Security.Cryptography;
using System.Text.Json;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Decks.Internal.Construction;
using Grimoire.Server.Features.Decks.Internal.Import.Parsing;

namespace Grimoire.Server.Features.Decks.Internal.Import.Preview;

/// <summary>One grouped entry an import writes: its key, summed quantity, and first contributing line.</summary>
internal sealed record DeckImportEntryWrite(
    DeckSection Section,
    Guid OracleCardId,
    Guid? CatalogPrintId,
    BigInteger Quantity,
    int FirstLineNumber);

/// <summary>One commander an import designates: the first resolved commander row of its Oracle card.</summary>
internal sealed record DeckImportCommanderWrite(Guid OracleCardId, Guid? CatalogPrintId, string Role);

/// <summary>A preview and the grouped writes an apply of it makes.</summary>
internal sealed record DeckImportPlan(
    DeckImportPreview Preview,
    IReadOnlyList<DeckImportEntryWrite> Entries,
    IReadOnlyList<DeckImportCommanderWrite> Commanders)
{
    /// <summary>Every Oracle card the import writes.</summary>
    public IEnumerable<Guid> OracleCardIds =>
        Entries.Select(static entry => entry.OracleCardId).Concat(Commanders.Select(static commander => commander.OracleCardId));

    /// <summary>Every exact print the import writes.</summary>
    public IEnumerable<Guid> PrintIds =>
        Entries.Select(static entry => entry.CatalogPrintId)
            .Concat(Commanders.Select(static commander => commander.CatalogPrintId))
            .OfType<Guid>();
}

/// <summary>The codes and messages of the issues preview assembly adds to the parser's.</summary>
internal static class DeckImportPreviewIssues
{
    public const string EmptyImport = "empty_import";
    public const string CatalogNotSynced = "catalog_not_synced";
    public const string UnresolvedCard = "unresolved_card";
    public const string AmbiguousCard = "ambiguous_card";
    public const string QuantityTooLarge = "quantity_too_large";
    public const string CommanderEntryDuplicate = "commander_entry_duplicate";
    public const string CommanderImportNotSupported = "commander_import_not_supported";

    public const string EmptyImportMessage = "Paste or upload at least one deck-list card row.";
    public const string CatalogNotSyncedMessage =
        "The local MTG catalog must be synced before deck imports can be resolved.";
    public const string UnresolvedByHintMessage = "No local catalog card matched the imported name and print hint.";
    public const string UnresolvedByNameMessage = "No local catalog card matched the imported card name.";
    public const string AmbiguousByHintMessage = "Multiple local catalog cards matched the imported print hint.";
    public const string AmbiguousByNameMessage = "Multiple local catalog cards matched the imported card name.";
    public const string QuantityTooLargeMessage = "Quantity must be at most 2,147,483,647.";
    public const string CommanderEntryDuplicateMessage = "A card cannot be imported as both a commander and a deck entry.";
    public const string CommanderImportNotSupportedMessage = "Commander headers can only be imported into Commander decks.";

    public const string OracleCardIdsDetail = "oracle_card_ids";
    public const string FormatDetail = "format";

    /// <summary>The message of a row-warning issue, by the parser's warning token.</summary>
    public static string WarningMessage(string warning) => warning switch
    {
        DeckImportParserTokens.SetWithoutCollectorWarning =>
            "Set code was ignored because no collector number was provided.",
        DeckImportParserTokens.CompanionAsSideboardWarning =>
            "Companion header was imported as sideboard because companion rules are not modeled here.",
        DeckCatalogResolutionWarnings.MultiplePrintsSameOracle =>
            "Multiple local prints matched; the Oracle-card concept was imported.",
        _ => "Import line was accepted with a warning."
    };
}

/// <summary>
/// Builds an import preview: parse, resolve on the caller's transaction, then assemble the
/// issues, the grouped writes, the mutation summary, and the preview fingerprint against the
/// deck's current content. It never writes.
/// </summary>
internal sealed class DeckImportPreviewBuilder(ICatalogImportResolver resolver)
{
    private const string FingerprintVersion = "grimoire-deck-import-preview-v1";

    private static readonly IReadOnlyDictionary<string, string> NoDetails =
        ImmutableSortedDictionary.Create<string, string>(StringComparer.Ordinal);

    public async Task<DeckImportPlan> BuildAsync(
        DeckImportMode mode,
        ReadOnlyMemory<byte> source,
        string deckFormat,
        DeckContent current,
        DbTransaction transaction,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(deckFormat);
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(transaction);

        var parse = DeckImportTextParser.Parse(source.Span);
        DeckCatalogResolutionResult? resolution = null;
        if (parse.IsValid && parse.Rows.Count > 0)
        {
            resolution = await resolver.ResolveAsync(
                [.. parse.Rows.Select(static row => new DeckCatalogImportRow(row.Name, row.SetCode, row.CollectorNumber))],
                transaction,
                cancellationToken);
        }

        return Assemble(mode, parse, resolution, deckFormat, current);
    }

    /// <summary>
    /// Assembles the preview from a parse and its resolution (null when the parse had an error
    /// or no row, so nothing was resolved).
    /// </summary>
    public static DeckImportPlan Assemble(
        DeckImportMode mode,
        DeckImportParseResult parse,
        DeckCatalogResolutionResult? resolution,
        string deckFormat,
        DeckContent current)
    {
        ArgumentNullException.ThrowIfNull(parse);
        ArgumentNullException.ThrowIfNull(deckFormat);
        ArgumentNullException.ThrowIfNull(current);

        var resolutionIssues = new List<DeckImportIssue>();
        IReadOnlyList<DeckImportPreviewRow> rows = [];
        switch (resolution)
        {
            case DeckCatalogResolutionResult.Resolved resolved:
                if (resolved.Rows.Count != parse.Rows.Count)
                {
                    throw new InvalidOperationException("The resolver answered a different number of rows than it was given.");
                }

                rows = [.. parse.Rows.Select((row, index) => Row(row, resolved.Rows[index]))];
                resolutionIssues.AddRange(parse.Rows
                    .Select((row, index) => ResolutionIssue(row, resolved.Rows[index]))
                    .OfType<DeckImportIssue>());
                break;
            case DeckCatalogResolutionResult.CatalogNotSynced:
                resolutionIssues.Add(Issue(
                    DeckImportPreviewIssues.CatalogNotSynced,
                    DeckImportPreviewIssues.CatalogNotSyncedMessage));
                break;
        }

        var entries = GroupEntries(rows);
        var commanders = UniqueCommanders(rows);

        var issues = new List<DeckImportIssue>();
        issues.AddRange(IntegrityIssues(rows, deckFormat, current));
        issues.AddRange(parse.Issues);
        issues.AddRange(parse.Rows.SelectMany(static row => row.Warnings.Select(warning => new DeckImportIssue(
            DeckImportIssueSeverity.Warning,
            warning,
            DeckImportPreviewIssues.WarningMessage(warning),
            row.LineNumber,
            row.RawLine,
            NoDetails))));
        issues.AddRange(resolutionIssues);
        issues.AddRange(QuantityIssues(mode, entries, parse.Rows, current));
        if (parse.Rows.Count == 0 && !issues.Any(static issue => issue.Severity == DeckImportIssueSeverity.Error))
        {
            issues.Insert(0, Issue(DeckImportPreviewIssues.EmptyImport, DeckImportPreviewIssues.EmptyImportMessage));
        }

        var complete = rows.Any(static row => row.Status == DeckCatalogResolutionStatus.Resolved) &&
            !issues.Any(static issue => issue.Severity == DeckImportIssueSeverity.Error);
        var summary = Summary(mode, entries, commanders, current);
        var fingerprint = PreviewFingerprint(mode, parse.SourceHash, current.Fingerprint, complete, rows, issues);
        var preview = new DeckImportPreview(
            mode,
            parse.SourceText,
            parse.SourceHash,
            current.Fingerprint,
            fingerprint,
            rows,
            issues,
            summary,
            complete);
        return new DeckImportPlan(preview, entries, commanders);
    }

    /// <summary>The issue counts by severity: (errors, warnings).</summary>
    public static (int Errors, int Warnings) Counts(DeckImportPreview preview)
    {
        ArgumentNullException.ThrowIfNull(preview);
        var errors = preview.Issues.Count(static issue => issue.Severity == DeckImportIssueSeverity.Error);
        return (errors, preview.Issues.Count - errors);
    }

    private static DeckImportPreviewRow Row(DeckImportParsedRow row, DeckCatalogRowResolution resolution) => new(
        row.LineNumber,
        row.RawLine,
        row.Section,
        row.Quantity,
        row.Name,
        row.SetCode,
        row.CollectorNumber,
        row.Role,
        resolution.Status,
        resolution.Status == DeckCatalogResolutionStatus.Resolved ? resolution.OracleCard : null,
        resolution.Status == DeckCatalogResolutionStatus.Resolved ? resolution.CatalogPrintId : null,
        resolution.Status == DeckCatalogResolutionStatus.Ambiguous ? resolution.Candidates : [],
        [.. row.Warnings, .. resolution.Warnings]);

    private static DeckImportIssue? ResolutionIssue(DeckImportParsedRow row, DeckCatalogRowResolution resolution) =>
        resolution.Status switch
        {
            DeckCatalogResolutionStatus.Unresolved => new DeckImportIssue(
                DeckImportIssueSeverity.Error,
                DeckImportPreviewIssues.UnresolvedCard,
                resolution.MatchedByPrintHint
                    ? DeckImportPreviewIssues.UnresolvedByHintMessage
                    : DeckImportPreviewIssues.UnresolvedByNameMessage,
                row.LineNumber,
                row.RawLine,
                NoDetails),
            DeckCatalogResolutionStatus.Ambiguous => new DeckImportIssue(
                DeckImportIssueSeverity.Error,
                DeckImportPreviewIssues.AmbiguousCard,
                resolution.MatchedByPrintHint
                    ? DeckImportPreviewIssues.AmbiguousByHintMessage
                    : DeckImportPreviewIssues.AmbiguousByNameMessage,
                row.LineNumber,
                row.RawLine,
                NoDetails),
            _ => null
        };

    private static bool IsResolvedEntry(DeckImportPreviewRow row) =>
        row.Status == DeckCatalogResolutionStatus.Resolved && row.Section != DeckSection.Commander && row.OracleCard is not null;

    private static bool IsResolvedCommander(DeckImportPreviewRow row) =>
        row.Status == DeckCatalogResolutionStatus.Resolved && row.Section == DeckSection.Commander && row.OracleCard is not null;

    /// <summary>
    /// Resolved entry rows grouped by (section, Oracle card, exact print) with summed
    /// quantities, in section token, Oracle card, and print order.
    /// </summary>
    private static List<DeckImportEntryWrite> GroupEntries(IReadOnlyList<DeckImportPreviewRow> rows) =>
        [.. rows
            .Where(IsResolvedEntry)
            .GroupBy(static row => (row.Section, Oracle: row.OracleCard!.Id, Print: row.CatalogPrintId))
            .Select(static group => new DeckImportEntryWrite(
                group.Key.Section,
                group.Key.Oracle,
                group.Key.Print,
                group.Aggregate(BigInteger.Zero, static (sum, row) => sum + row.Quantity),
                group.Min(static row => row.LineNumber)))
            .OrderBy(static entry => DeckConstructionTokens.ToToken(entry.Section), StringComparer.Ordinal)
            .ThenBy(static entry => DeckContentFingerprint.Key(entry.OracleCardId), StringComparer.Ordinal)
            .ThenBy(static entry => entry.CatalogPrintId is { } print ? DeckContentFingerprint.Key(print) : string.Empty, StringComparer.Ordinal)];

    /// <summary>One commander per Oracle card, from its first resolved commander row, in line order.</summary>
    private static List<DeckImportCommanderWrite> UniqueCommanders(IReadOnlyList<DeckImportPreviewRow> rows) =>
        [.. rows
            .Where(IsResolvedCommander)
            .DistinctBy(static row => row.OracleCard!.Id)
            .Select(static row => new DeckImportCommanderWrite(
                row.OracleCard!.Id,
                row.CatalogPrintId,
                row.Role ?? DeckConstructionTokens.DefaultCommanderRole))];

    /// <summary>
    /// <c>commander_entry_duplicate</c> (imported and current entries against imported and
    /// current commanders, in every mode) and then <c>commander_import_not_supported</c>.
    /// </summary>
    private static IEnumerable<DeckImportIssue> IntegrityIssues(
        IReadOnlyList<DeckImportPreviewRow> rows,
        string deckFormat,
        DeckContent current)
    {
        var entryCards = rows.Where(IsResolvedEntry).Select(static row => row.OracleCard!.Id)
            .Concat(current.Entries.Select(static entry => entry.OracleCardId))
            .ToHashSet();
        var commanderCards = rows.Where(IsResolvedCommander).Select(static row => row.OracleCard!.Id)
            .Concat(current.Commanders.Select(static commander => commander.OracleCardId))
            .ToHashSet();
        entryCards.IntersectWith(commanderCards);
        if (entryCards.Count > 0)
        {
            var ids = string.Join(
                ",",
                entryCards.Select(DeckContentFingerprint.Key).Order(StringComparer.Ordinal));
            yield return new DeckImportIssue(
                DeckImportIssueSeverity.Error,
                DeckImportPreviewIssues.CommanderEntryDuplicate,
                DeckImportPreviewIssues.CommanderEntryDuplicateMessage,
                null,
                null,
                Details(DeckImportPreviewIssues.OracleCardIdsDetail, ids));
        }

        if (!string.Equals(deckFormat, DeckConstructionTokens.DefaultFormat, StringComparison.Ordinal) &&
            rows.Any(static row => row.Section == DeckSection.Commander))
        {
            yield return new DeckImportIssue(
                DeckImportIssueSeverity.Error,
                DeckImportPreviewIssues.CommanderImportNotSupported,
                DeckImportPreviewIssues.CommanderImportNotSupportedMessage,
                null,
                null,
                Details(DeckImportPreviewIssues.FormatDetail, deckFormat));
        }
    }

    /// <summary>
    /// One <c>quantity_too_large</c> per grouped entry key whose row quantity, grouped
    /// quantity, or (in <c>merge_add</c>) sum with the existing entry exceeds the column, on
    /// the key's first contributing line. Commander rows are ignored.
    /// </summary>
    private static IEnumerable<DeckImportIssue> QuantityIssues(
        DeckImportMode mode,
        IReadOnlyList<DeckImportEntryWrite> entries,
        IReadOnlyList<DeckImportParsedRow> parsedRows,
        DeckContent current)
    {
        BigInteger maximum = int.MaxValue;
        var existing = mode == DeckImportMode.MergeAdd
            ? ExistingQuantities(current)
            : new Dictionary<(string Section, Guid Oracle, Guid? Print), BigInteger>();
        foreach (var entry in entries.OrderBy(static entry => entry.FirstLineNumber))
        {
            var total = entry.Quantity + existing.GetValueOrDefault(Key(entry), BigInteger.Zero);
            if (total <= maximum)
            {
                continue;
            }

            var line = parsedRows.First(row => row.LineNumber == entry.FirstLineNumber);
            yield return new DeckImportIssue(
                DeckImportIssueSeverity.Error,
                DeckImportPreviewIssues.QuantityTooLarge,
                DeckImportPreviewIssues.QuantityTooLargeMessage,
                line.LineNumber,
                line.RawLine,
                NoDetails);
        }
    }

    private static DeckImportMutationSummary Summary(
        DeckImportMode mode,
        List<DeckImportEntryWrite> entries,
        List<DeckImportCommanderWrite> commanders,
        DeckContent current)
    {
        IReadOnlyList<DeckSection> touched =
        [
            .. entries.Select(static entry => entry.Section)
                .Concat(commanders.Count > 0 ? [DeckSection.Commander] : [])
                .Distinct()
                .OrderBy(DeckConstructionTokens.ToToken, StringComparer.Ordinal)
        ];
        switch (mode)
        {
            case DeckImportMode.MergeAdd:
                {
                    var existing = ExistingQuantities(current);
                    var designated = current.Commanders.Select(static commander => commander.OracleCardId).ToHashSet();
                    var updates = entries.Count(entry => existing.ContainsKey(Key(entry)));
                    return new DeckImportMutationSummary(
                        entries.Count - updates,
                        updates,
                        0,
                        commanders.Count(commander => !designated.Contains(commander.OracleCardId)),
                        0,
                        touched);
                }

            case DeckImportMode.ReplaceTouchedSections:
                {
                    var sections = entries.Select(static entry => DeckConstructionTokens.ToToken(entry.Section)).ToHashSet(StringComparer.Ordinal);
                    return new DeckImportMutationSummary(
                        entries.Count,
                        0,
                        current.Entries.Count(entry => sections.Contains(entry.Section)),
                        commanders.Count,
                        commanders.Count > 0 ? current.Commanders.Count : 0,
                        touched);
                }

            case DeckImportMode.ReplaceAll:
                return new DeckImportMutationSummary(
                    entries.Count,
                    0,
                    current.Entries.Count,
                    commanders.Count,
                    current.Commanders.Count,
                    touched);
            default:
                throw new ArgumentOutOfRangeException(nameof(mode), mode, null);
        }
    }

    /// <summary>The current entries' quantities by (section token, Oracle card, exact print).</summary>
    public static Dictionary<(string Section, Guid Oracle, Guid? Print), BigInteger> ExistingQuantities(DeckContent current)
    {
        ArgumentNullException.ThrowIfNull(current);
        return current.Entries.ToDictionary(
            static entry => (entry.Section, entry.OracleCardId, entry.CatalogPrintId),
            static entry => (BigInteger)entry.Quantity);
    }

    public static (string Section, Guid Oracle, Guid? Print) Key(DeckImportEntryWrite entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return (DeckConstructionTokens.ToToken(entry.Section), entry.OracleCardId, entry.CatalogPrintId);
    }

    /// <summary>
    /// The lowercase SHA-256 hex of a canonical UTF-8 JSON text of the mode, source hash, deck
    /// fingerprint, completeness, the rows' (line, section, quantity as decimal digits, name,
    /// status, Oracle card, print), and the issues' (severity, code, line, message).
    /// </summary>
    private static string PreviewFingerprint(
        DeckImportMode mode,
        string sourceHash,
        string deckFingerprint,
        bool complete,
        IReadOnlyList<DeckImportPreviewRow> rows,
        IReadOnlyList<DeckImportIssue> issues)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartArray();
            writer.WriteStringValue(FingerprintVersion);
            writer.WriteStringValue(DeckImportModeTokens.ToToken(mode));
            writer.WriteStringValue(sourceHash);
            writer.WriteStringValue(deckFingerprint);
            writer.WriteBooleanValue(complete);
            writer.WriteStartArray();
            foreach (var row in rows)
            {
                writer.WriteStartArray();
                writer.WriteNumberValue(row.LineNumber);
                writer.WriteStringValue(DeckConstructionTokens.ToToken(row.Section));
                writer.WriteStringValue(row.Quantity.ToString(System.Globalization.CultureInfo.InvariantCulture));
                writer.WriteStringValue(row.Name);
                writer.WriteStringValue(StatusToken(row.Status));
                WriteId(writer, row.OracleCard?.Id);
                WriteId(writer, row.CatalogPrintId);
                writer.WriteEndArray();
            }

            writer.WriteEndArray();
            writer.WriteStartArray();
            foreach (var issue in issues)
            {
                writer.WriteStartArray();
                writer.WriteStringValue(issue.Severity == DeckImportIssueSeverity.Error ? "error" : "warning");
                writer.WriteStringValue(issue.Code);
                if (issue.LineNumber is { } line)
                {
                    writer.WriteNumberValue(line);
                }
                else
                {
                    writer.WriteNullValue();
                }

                writer.WriteStringValue(issue.Message);
                writer.WriteEndArray();
            }

            writer.WriteEndArray();
            writer.WriteEndArray();
        }

        return Convert.ToHexStringLower(SHA256.HashData(buffer.ToArray()));
    }

    private static string StatusToken(DeckCatalogResolutionStatus status) => status switch
    {
        DeckCatalogResolutionStatus.Resolved => "resolved",
        DeckCatalogResolutionStatus.Unresolved => "unresolved",
        DeckCatalogResolutionStatus.Ambiguous => "ambiguous",
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, null)
    };

    private static void WriteId(Utf8JsonWriter writer, Guid? id)
    {
        if (id is { } value)
        {
            writer.WriteStringValue(DeckContentFingerprint.Key(value));
        }
        else
        {
            writer.WriteNullValue();
        }
    }

    private static DeckImportIssue Issue(string code, string message) =>
        new(DeckImportIssueSeverity.Error, code, message, null, null, NoDetails);

    private static ImmutableSortedDictionary<string, string> Details(string key, string value) =>
        ImmutableSortedDictionary.Create<string, string>(StringComparer.Ordinal).Add(key, value);
}
