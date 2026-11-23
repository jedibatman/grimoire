using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;

namespace Grimoire.GameRules.Snapshots;

/// <summary>
/// The provenance of the comprehensive-rules source a simulation was built against. It carries
/// version and structure counts only, never rules text.
/// </summary>
public sealed record RulesetManifest : ICanonicalRecord
{
    public required string RulesVersion { get; init; }

    public DateOnly? EffectiveDate { get; init; }

    public string? SourceKind { get; init; }

    public string? SourceUri { get; init; }

    public required string SourceSha256 { get; init; }

    public required string ParserVersion { get; init; }

    public string Status { get; init; } = "completed";

    public long RuleCount { get; init; }

    public long HeadingCount { get; init; }

    void ICanonicalRecord.WriteCanonical(CanonicalWriter writer) => writer.BeginObject()
        .Field("rulesVersion", RulesVersion)
        .Field("effectiveDate", EffectiveDate)
        .Field("sourceKind", SourceKind)
        .Field("sourceUri", SourceUri)
        .Field("sourceSha256", SourceSha256)
        .Field("parserVersion", ParserVersion)
        .Field("status", Status)
        .Field("ruleCount", RuleCount)
        .Field("headingCount", HeadingCount)
        .EndObject();
}

/// <summary>The provenance and entries of the banlist a simulation was built against.</summary>
public sealed record BanlistManifest : ICanonicalRecord
{
    public string? Id { get; init; }

    /// <summary>The source version, or the source digest when the source has no version.</summary>
    public required string Version { get; init; }

    public string? Format { get; init; }

    public string? SourceKind { get; init; }

    public string? SourceUri { get; init; }

    public string? SourceVersion { get; init; }

    public string? SourceSha256 { get; init; }

    public DateOnly? EffectiveDate { get; init; }

    public string? Status { get; init; }

    public long EntryCount { get; init; }

    public long UnresolvedEntryCount { get; init; }

    public ImmutableArray<BanlistEntryManifest> Entries { get; init; } = [];

    void ICanonicalRecord.WriteCanonical(CanonicalWriter writer) => writer.BeginObject()
        .Field("id", Id)
        .Field("version", Version)
        .Field("format", Format)
        .Field("sourceKind", SourceKind)
        .Field("sourceUri", SourceUri)
        .Field("sourceVersion", SourceVersion)
        .Field("sourceSha256", SourceSha256)
        .Field("effectiveDate", EffectiveDate)
        .Field("status", Status)
        .Field("entryCount", EntryCount)
        .Field("unresolvedEntryCount", UnresolvedEntryCount)
        .FieldRecords("entries", Entries)
        .EndObject();
}

/// <summary>One banlist entry, as resolved against the catalog.</summary>
public sealed record BanlistEntryManifest : ICanonicalRecord
{
    public string? OracleCardId { get; init; }

    public string? SourceName { get; init; }

    public string? NormalizedName { get; init; }

    public string? RestrictionKind { get; init; }

    public string? ConditionText { get; init; }

    public string? Category { get; init; }

    public string? ResolutionStatus { get; init; }

    public string? ResolutionNotes { get; init; }

    void ICanonicalRecord.WriteCanonical(CanonicalWriter writer) => writer.BeginObject()
        .Field("oracleCardId", OracleCardId)
        .Field("sourceName", SourceName)
        .Field("normalizedName", NormalizedName)
        .Field("restrictionKind", RestrictionKind)
        .Field("conditionText", ConditionText)
        .Field("category", Category)
        .Field("resolutionStatus", ResolutionStatus)
        .Field("resolutionNotes", ResolutionNotes)
        .EndObject();
}

/// <summary>The card snapshots a simulation can reference, by oracle card identifier.</summary>
public sealed record CatalogManifest : ICanonicalRecord
{
    public required string Version { get; init; }

    public ImmutableSortedDictionary<string, CatalogCardSnapshot> CardsByOracleId
    {
        get;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            field = SortedKeyed.Ordinal(value);
        }
    } = SortedKeyed.Empty<CatalogCardSnapshot>();

    void ICanonicalRecord.WriteCanonical(CanonicalWriter writer) => writer.BeginObject()
        .Field("version", Version)
        .FieldMap("cardsByOracleId", CardsByOracleId, static (inner, snapshot) => inner.WriteRecord(snapshot))
        .EndObject();
}

/// <summary>
/// A commander designation: which card is a deck's commander, and the identifier that tracks its
/// tax and damage.
/// </summary>
public sealed record DeckCommander
{
    public required string CardId { get; init; }

    public required string CommanderDesignationId { get; init; }

    public string? Name { get; init; }

    public string? Role { get; init; }

    public long? Position { get; init; }
}
