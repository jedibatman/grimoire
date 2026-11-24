using System.Globalization;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Decks.Contracts;
using Grimoire.Server.Features.Decks.Internal.Construction;
using Grimoire.Server.Features.Decks.Internal.Import.Parsing;
using Grimoire.Server.Features.Decks.Internal.Import.Preview;
using Grimoire.Server.Features.Decks.Internal.Reporting;
using Grimoire.Server.Http;

namespace Grimoire.Server.Features.Decks.Internal.Http;

// The browser wire shapes of /app-api/decks/**. Decks has no public API, so every member is
// camelCase (the web serializer's default) and every enumerated value is its lowercase
// snake_case token. Import issue detail keys are data tokens and stay as the service wrote
// them. USD amounts are decimal strings that keep their scale, as collection writes them.

/// <summary>The owner's decks.</summary>
internal sealed record DeckListResponse(IReadOnlyList<DeckSummaryResponse> Decks);

/// <summary>One deck in the owner's list.</summary>
internal sealed record DeckSummaryResponse(
    Guid Id,
    string Name,
    string Format,
    DateTimeOffset InsertedAt,
    DateTimeOffset UpdatedAt)
{
    public static DeckSummaryResponse From(DeckSummary summary) =>
        new(summary.Id, summary.Name, summary.Format, summary.InsertedAt, summary.UpdatedAt);
}

/// <summary>
/// One owned deck as the browser works on it: <c>{deck, deckFingerprint, catalogState,
/// entries, commanders, report}</c>.
/// </summary>
internal sealed record DeckWorkspaceResponse(
    DeckResponse Deck,
    string DeckFingerprint,
    DeckCatalogStateToken CatalogState,
    IReadOnlyList<DeckEntryResponse> Entries,
    IReadOnlyList<DeckCommanderResponse> Commanders,
    DeckReportResponse? Report)
{
    public static DeckWorkspaceResponse From(DeckWorkspace workspace) => new(
        DeckResponse.From(workspace.Deck),
        workspace.DeckFingerprint,
        DeckWireTokens.CatalogStateOf(workspace.CatalogState),
        [.. workspace.Entries.Select(DeckEntryResponse.From)],
        [.. workspace.Commanders.Select(DeckCommanderResponse.From)],
        workspace.Report is { } report ? DeckReportResponse.From(report) : null);
}

/// <summary>A deck's metadata.</summary>
internal sealed record DeckResponse(
    Guid Id,
    string Name,
    string Format,
    string? Notes,
    DateTimeOffset InsertedAt,
    DateTimeOffset UpdatedAt)
{
    public static DeckResponse From(DeckWorkspaceDeck deck) =>
        new(deck.Id, deck.Name, deck.Format, deck.Notes, deck.InsertedAt, deck.UpdatedAt);
}

/// <summary>One entry with its card presentation, or a null card when the catalog read no longer holds it.</summary>
internal sealed record DeckEntryResponse(
    Guid Id,
    DeckEntrySectionToken Section,
    Guid OracleCardId,
    Guid? CatalogPrintId,
    int Quantity,
    DeckCardResponse? Card)
{
    public static DeckEntryResponse From(DeckWorkspaceEntry entry) => new(
        entry.Id,
        DeckWireTokens.EntrySection(entry.Section),
        entry.OracleCardId,
        entry.CatalogPrintId,
        entry.Quantity,
        entry.Card is { } card ? DeckCardResponse.From(card) : null);
}

/// <summary>One commander designation with its card presentation.</summary>
internal sealed record DeckCommanderResponse(
    Guid Id,
    int Position,
    DeckCommanderRoleToken Role,
    Guid DesignationId,
    Guid OracleCardId,
    Guid? CatalogPrintId,
    DeckCardResponse? Card)
{
    public static DeckCommanderResponse From(DeckWorkspaceCommander commander) => new(
        commander.Id,
        commander.Position,
        DeckWireTokens.CommanderRole(commander.Role),
        commander.DesignationId,
        commander.OracleCardId,
        commander.CatalogPrintId,
        commander.Card is { } card ? DeckCardResponse.From(card) : null);
}

/// <summary>A card as the workspace shows it.</summary>
internal sealed record DeckCardResponse(
    string Name,
    string? Layout,
    string? ManaCost,
    string? TypeLine,
    decimal? ManaValue,
    IReadOnlyList<string>? ColorIdentity,
    IReadOnlyList<DeckCardFaceResponse> Faces,
    DeckPrintResponse? DisplayPrint)
{
    public static DeckCardResponse From(DeckWorkspaceCard card) => new(
        card.Name,
        card.Layout,
        card.ManaCost,
        card.TypeLine,
        card.ManaValue,
        card.ColorIdentity,
        [.. card.Faces.Select(static face => new DeckCardFaceResponse(face.Name, face.ManaCost, face.TypeLine))],
        card.DisplayPrint is { } print ? DeckPrintResponse.From(print) : null);
}

/// <summary>One face of a multi-face card.</summary>
internal sealed record DeckCardFaceResponse(string? Name, string? ManaCost, string? TypeLine);

/// <summary>A print as a deck shows it, with its USD price anchor.</summary>
internal sealed record DeckPrintResponse(
    Guid Id,
    Guid OracleCardId,
    string SetCode,
    string SetName,
    string CollectorNumber,
    string? Rarity,
    string? IconSvgUri,
    string? ImageUri,
    [property: JsonConverter(typeof(DecimalStringJsonConverter))] decimal? PriceUsd)
{
    public static DeckPrintResponse From(DeckCatalogPrint print) => new(
        print.Id,
        print.OracleCardId,
        print.SetCode,
        print.SetName,
        print.CollectorNumber,
        print.Rarity,
        print.IconSvgUri,
        print.ImageUri,
        print.PriceUsd);
}

/// <summary>
/// The ownership, value, and composition report. While ownership is unknown, exactly the
/// ownership members are null.
/// </summary>
internal sealed record DeckReportResponse(
    IReadOnlyList<DeckEntryReportResponse> Entries,
    long TotalRequiredQuantity,
    long? TotalOwnedQuantity,
    long? TotalMissingQuantity,
    [property: JsonConverter(typeof(DecimalStringJsonConverter))] decimal? CurrentValueUsd,
    [property: JsonConverter(typeof(DecimalStringJsonConverter))] decimal? MissingValueUsd,
    long? OwnedQuantityWithoutPrice,
    long? MissingQuantityWithoutPrice,
    int PriceAnchorUnavailableEntryCount,
    IReadOnlyList<DeckCurveBucketResponse> CurveBuckets,
    long CurveUnavailableQuantity,
    IReadOnlyList<DeckColorTotalResponse> ColorTotals,
    long ColorUnavailableQuantity,
    DeckLegalitySummaryResponse Legality)
{
    public static DeckReportResponse From(DeckReport report) => new(
        [.. report.Entries.Select(DeckEntryReportResponse.From)],
        report.TotalRequiredQuantity,
        report.TotalOwnedQuantity,
        report.TotalMissingQuantity,
        report.CurrentValueUsd,
        report.MissingValueUsd,
        report.OwnedQuantityWithoutPrice,
        report.MissingQuantityWithoutPrice,
        report.PriceAnchorUnavailableEntryCount,
        [.. report.CurveBuckets.Select(static bucket => new DeckCurveBucketResponse(bucket.Label, bucket.Quantity))],
        report.CurveUnavailableQuantity,
        [.. report.ColorTotals.Select(static color => new DeckColorTotalResponse(color.Symbol, color.Label, color.Quantity))],
        report.ColorUnavailableQuantity,
        new DeckLegalitySummaryResponse(
            report.Legality.Format,
            report.Legality.Label,
            [.. report.Legality.Statuses.Select(static row => new DeckLegalityRowResponse(row.Status, row.Label, row.Quantity))]));
}

/// <summary>One entry's report row; <see cref="EntryId"/> names the workspace entry it reports.</summary>
internal sealed record DeckEntryReportResponse(
    Guid EntryId,
    Guid? DisplayPrintId,
    int RequiredQuantity,
    int? OwnedQuantity,
    int? MissingQuantity,
    [property: JsonConverter(typeof(DecimalStringJsonConverter))] decimal? UnitPriceUsd,
    [property: JsonConverter(typeof(DecimalStringJsonConverter))] decimal? OwnedValueUsd,
    [property: JsonConverter(typeof(DecimalStringJsonConverter))] decimal? MissingValueUsd,
    long? ManaValue,
    string? CurveBucket,
    IReadOnlyList<string> ColorIdentity,
    string FormatLegalityStatus,
    string FormatLegalityLabel)
{
    public static DeckEntryReportResponse From(DeckEntryReport entry) => new(
        entry.Entry.Id,
        entry.DisplayPrintId,
        entry.RequiredQuantity,
        entry.OwnedQuantity,
        entry.MissingQuantity,
        entry.UnitPriceUsd,
        entry.OwnedValueUsd,
        entry.MissingValueUsd,
        entry.ManaValue,
        entry.CurveBucket,
        entry.ColorIdentity,
        entry.FormatLegalityStatus,
        entry.FormatLegalityLabel);
}

internal sealed record DeckCurveBucketResponse(string Label, long Quantity);

internal sealed record DeckColorTotalResponse(string Symbol, string Label, long Quantity);

internal sealed record DeckLegalitySummaryResponse(string Format, string Label, IReadOnlyList<DeckLegalityRowResponse> Statuses);

internal sealed record DeckLegalityRowResponse(string Status, string Label, long Quantity);

/// <summary>A non-mutating import preview, which the browser holds until it applies or discards it.</summary>
internal sealed record DeckImportPreviewResponse(
    DeckImportModeToken Mode,
    string? SourceText,
    string SourceHash,
    string DeckFingerprint,
    string PreviewFingerprint,
    IReadOnlyList<DeckImportPreviewRowResponse> Rows,
    IReadOnlyList<DeckImportIssueResponse> Issues,
    DeckImportMutationSummaryResponse MutationSummary,
    bool Complete)
{
    public static DeckImportPreviewResponse From(DeckImportPreview preview) => new(
        DeckWireTokens.Mode(preview.Mode),
        preview.SourceText,
        preview.SourceHash,
        preview.DeckFingerprint,
        preview.PreviewFingerprint,
        [.. preview.Rows.Select(DeckImportPreviewRowResponse.From)],
        [.. preview.Issues.Select(DeckImportIssueResponse.From)],
        DeckImportMutationSummaryResponse.From(preview.MutationSummary),
        preview.Complete);
}

/// <summary>
/// One parsed row with its resolution. <see cref="Quantity"/> is the unbounded parsed value,
/// written as a JSON integer with its exact digits.
/// </summary>
internal sealed record DeckImportPreviewRowResponse(
    int LineNumber,
    string RawLine,
    DeckSectionToken Section,
    [property: JsonConverter(typeof(ExactIntegerJsonConverter))] BigInteger Quantity,
    string Name,
    string? SetCode,
    string? CollectorNumber,
    string? Role,
    DeckImportRowStatusToken Status,
    DeckImportOracleCardResponse? OracleCard,
    Guid? CatalogPrintId,
    IReadOnlyList<DeckImportOracleCardResponse> Candidates,
    IReadOnlyList<string> Warnings)
{
    public static DeckImportPreviewRowResponse From(DeckImportPreviewRow row) => new(
        row.LineNumber,
        row.RawLine,
        DeckWireTokens.Section(row.Section),
        row.Quantity,
        row.Name,
        row.SetCode,
        row.CollectorNumber,
        row.Role,
        DeckWireTokens.RowStatus(row.Status),
        row.OracleCard is { } card ? new DeckImportOracleCardResponse(card.Id, card.Name) : null,
        row.CatalogPrintId,
        [.. row.Candidates.Select(static candidate => new DeckImportOracleCardResponse(candidate.Id, candidate.Name))],
        row.Warnings);
}

/// <summary>An Oracle card a row resolved to, or one candidate of an ambiguous row.</summary>
internal sealed record DeckImportOracleCardResponse(Guid Id, string Name);

/// <summary>
/// One import issue. <see cref="Details"/> keys are snake_case data tokens, written as-is,
/// and each value is a string (<c>oracle_card_ids</c> is one comma-joined string).
/// </summary>
internal sealed record DeckImportIssueResponse(
    DeckImportIssueSeverityToken Severity,
    string Code,
    string Message,
    int? LineNumber,
    string? RawLine,
    IReadOnlyDictionary<string, string> Details)
{
    public static DeckImportIssueResponse From(DeckImportIssue issue) => new(
        DeckWireTokens.Severity(issue.Severity),
        issue.Code,
        issue.Message,
        issue.LineNumber,
        issue.RawLine,
        new SortedDictionary<string, string>(issue.Details.ToDictionary(), StringComparer.Ordinal));
}

/// <summary>What an apply of the preview's mode would change, or did change.</summary>
internal sealed record DeckImportMutationSummaryResponse(
    int EntriesToInsert,
    int EntriesToUpdate,
    int EntriesToDelete,
    int CommandersToInsert,
    int CommandersToDelete,
    IReadOnlyList<DeckSectionToken> TouchedSections)
{
    public static DeckImportMutationSummaryResponse From(DeckImportMutationSummary summary) => new(
        summary.EntriesToInsert,
        summary.EntriesToUpdate,
        summary.EntriesToDelete,
        summary.CommandersToInsert,
        summary.CommandersToDelete,
        [.. summary.TouchedSections.Select(DeckWireTokens.Section)]);
}

/// <summary>An applied import: the workspace read after the commit and the rebuilt preview's summary.</summary>
internal sealed record DeckImportApplyResponse(
    DeckWorkspaceResponse Workspace,
    DeckImportMutationSummaryResponse MutationSummary);

// Request bodies, for the application document only. The endpoints read every body by hand
// (DeckRequestBodies), so these never bind.

/// <summary><c>POST /app-api/decks</c>.</summary>
internal sealed record DeckCreateRequestBody(string Name, string? Format, string? Notes, string? ImportText);

/// <summary><c>PATCH /app-api/decks/{id}</c>: a null or absent member keeps its stored value; blank notes clear them.</summary>
internal sealed record DeckMetadataRequestBody(string? Name, string? Format, string? Notes);

/// <summary><c>PUT /app-api/decks/{id}/entries</c>.</summary>
internal sealed record DeckEntryPutRequestBody(
    DeckEntrySectionToken Section,
    Guid OracleCardId,
    Guid? CatalogPrintId,
    int Quantity);

/// <summary><c>PATCH /app-api/decks/{id}/entries/{entryId}</c>: zero removes the entry.</summary>
internal sealed record DeckEntryQuantityRequestBody(int Quantity);

/// <summary><c>POST /app-api/decks/{id}/commanders</c>.</summary>
internal sealed record DeckCommanderRequestBody(Guid OracleCardId, Guid? CatalogPrintId, DeckCommanderRoleToken? Role);

/// <summary><c>POST /app-api/decks/{id}/import/preview</c>.</summary>
internal sealed record DeckImportPreviewRequestBody(DeckImportModeToken Mode, string Text);

/// <summary><c>POST /app-api/decks/{id}/import/apply</c>: the held preview's mode, source text, and fingerprints.</summary>
internal sealed record DeckImportApplyRequestBody(
    DeckImportModeToken Mode,
    string Text,
    string DeckFingerprint,
    string PreviewFingerprint);

/// <summary>The catalog state of a workspace's card read.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<DeckCatalogStateToken>))]
internal enum DeckCatalogStateToken
{
    [JsonStringEnumMemberName(CatalogStateTokens.Available)]
    Available,

    [JsonStringEnumMemberName(CatalogStateTokens.Absent)]
    Absent,

    [JsonStringEnumMemberName(CatalogStateTokens.Incompatible)]
    Incompatible
}

/// <summary>The three entry sections.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<DeckEntrySectionToken>))]
internal enum DeckEntrySectionToken
{
    [JsonStringEnumMemberName("mainboard")]
    Mainboard,

    [JsonStringEnumMemberName("sideboard")]
    Sideboard,

    [JsonStringEnumMemberName("maybeboard")]
    Maybeboard
}

/// <summary>The three entry sections and the command zone, as import rows and touched sections name them.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<DeckSectionToken>))]
internal enum DeckSectionToken
{
    [JsonStringEnumMemberName("mainboard")]
    Mainboard,

    [JsonStringEnumMemberName("sideboard")]
    Sideboard,

    [JsonStringEnumMemberName("maybeboard")]
    Maybeboard,

    [JsonStringEnumMemberName("commander")]
    Commander
}

/// <summary>The four commander roles.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<DeckCommanderRoleToken>))]
internal enum DeckCommanderRoleToken
{
    [JsonStringEnumMemberName("commander")]
    Commander,

    [JsonStringEnumMemberName("partner")]
    Partner,

    [JsonStringEnumMemberName("background")]
    Background,

    [JsonStringEnumMemberName("special")]
    Special
}

/// <summary>The three import save modes.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<DeckImportModeToken>))]
internal enum DeckImportModeToken
{
    [JsonStringEnumMemberName(DeckImportModeTokens.MergeAdd)]
    MergeAdd,

    [JsonStringEnumMemberName(DeckImportModeTokens.ReplaceTouchedSections)]
    ReplaceTouchedSections,

    [JsonStringEnumMemberName(DeckImportModeTokens.ReplaceAll)]
    ReplaceAll
}

/// <summary>How an import row resolved.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<DeckImportRowStatusToken>))]
internal enum DeckImportRowStatusToken
{
    [JsonStringEnumMemberName("resolved")]
    Resolved,

    [JsonStringEnumMemberName("unresolved")]
    Unresolved,

    [JsonStringEnumMemberName("ambiguous")]
    Ambiguous
}

/// <summary>An import issue's severity.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<DeckImportIssueSeverityToken>))]
internal enum DeckImportIssueSeverityToken
{
    [JsonStringEnumMemberName("error")]
    Error,

    [JsonStringEnumMemberName("warning")]
    Warning
}

/// <summary>The deck states that refuse every operation.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<DecksUnavailableStateToken>))]
internal enum DecksUnavailableStateToken
{
    [JsonStringEnumMemberName(DecksStateTokens.Absent)]
    Absent,

    [JsonStringEnumMemberName(DecksStateTokens.Incompatible)]
    Incompatible
}

/// <summary>Maps the services' values onto the wire tokens. An unknown stored value throws rather than guessing.</summary>
internal static class DeckWireTokens
{
    public static DeckCatalogStateToken CatalogStateOf(CatalogState state) => state switch
    {
        Catalog.Contracts.CatalogState.Available => DeckCatalogStateToken.Available,
        Catalog.Contracts.CatalogState.Absent => DeckCatalogStateToken.Absent,
        Catalog.Contracts.CatalogState.Incompatible => DeckCatalogStateToken.Incompatible,
        _ => throw new ArgumentOutOfRangeException(nameof(state), state, "A workspace's catalog state is never not-ready.")
    };

    public static DeckEntrySectionToken EntrySection(DeckSection section) => section switch
    {
        DeckSection.Mainboard => DeckEntrySectionToken.Mainboard,
        DeckSection.Sideboard => DeckEntrySectionToken.Sideboard,
        DeckSection.Maybeboard => DeckEntrySectionToken.Maybeboard,
        _ => throw new ArgumentOutOfRangeException(nameof(section), section, "An entry is never in the command zone.")
    };

    public static DeckSectionToken Section(DeckSection section) => section switch
    {
        DeckSection.Mainboard => DeckSectionToken.Mainboard,
        DeckSection.Sideboard => DeckSectionToken.Sideboard,
        DeckSection.Maybeboard => DeckSectionToken.Maybeboard,
        DeckSection.Commander => DeckSectionToken.Commander,
        _ => throw new ArgumentOutOfRangeException(nameof(section), section, null)
    };

    public static DeckCommanderRoleToken CommanderRole(string role) => role switch
    {
        "commander" => DeckCommanderRoleToken.Commander,
        "partner" => DeckCommanderRoleToken.Partner,
        "background" => DeckCommanderRoleToken.Background,
        "special" => DeckCommanderRoleToken.Special,
        _ => throw new ArgumentOutOfRangeException(nameof(role), "The stored commander role is not a role token.")
    };

    public static DeckImportModeToken Mode(DeckImportMode mode) => mode switch
    {
        DeckImportMode.MergeAdd => DeckImportModeToken.MergeAdd,
        DeckImportMode.ReplaceTouchedSections => DeckImportModeToken.ReplaceTouchedSections,
        DeckImportMode.ReplaceAll => DeckImportModeToken.ReplaceAll,
        _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, null)
    };

    public static DeckImportRowStatusToken RowStatus(DeckCatalogResolutionStatus status) => status switch
    {
        DeckCatalogResolutionStatus.Resolved => DeckImportRowStatusToken.Resolved,
        DeckCatalogResolutionStatus.Unresolved => DeckImportRowStatusToken.Unresolved,
        DeckCatalogResolutionStatus.Ambiguous => DeckImportRowStatusToken.Ambiguous,
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, null)
    };

    public static DeckImportIssueSeverityToken Severity(DeckImportIssueSeverity severity) => severity switch
    {
        DeckImportIssueSeverity.Error => DeckImportIssueSeverityToken.Error,
        DeckImportIssueSeverity.Warning => DeckImportIssueSeverityToken.Warning,
        _ => throw new ArgumentOutOfRangeException(nameof(severity), severity, null)
    };

    public static DecksUnavailableStateToken UnavailableState(DecksState state) => state switch
    {
        DecksState.Absent => DecksUnavailableStateToken.Absent,
        DecksState.Incompatible => DecksUnavailableStateToken.Incompatible,
        _ => throw new ArgumentOutOfRangeException(nameof(state), state, "An available deck state refuses nothing.")
    };
}

/// <summary>
/// Writes an unbounded integer as a JSON number with its exact decimal digits, never as a
/// string or an exponent, and reads one back. The application document describes every
/// member that uses it as <c>type: integer</c> with no <c>format</c>.
/// </summary>
internal sealed class ExactIntegerJsonConverter : JsonConverter<BigInteger>
{
    public override BigInteger Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.Number ||
            !BigInteger.TryParse(
                System.Text.Encoding.UTF8.GetString(reader.HasValueSequence ? System.Buffers.BuffersExtensions.ToArray(reader.ValueSequence) : reader.ValueSpan),
                NumberStyles.AllowLeadingSign,
                CultureInfo.InvariantCulture,
                out var value))
        {
            throw new JsonException("Expected an integer.");
        }

        return value;
    }

    public override void Write(Utf8JsonWriter writer, BigInteger value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);

        writer.WriteRawValue(value.ToString(CultureInfo.InvariantCulture), skipInputValidation: true);
    }
}
