namespace Grimoire.Server.Features.Catalog.Internal.Persistence;

// Mappings of every column of the six target-owned catalog tables in
// CatalogShape.v3.json. A payload is the raw jsonb text. Phoenix timestamps are
// timestamp(0) without time zone, so they map to DateTime values of kind Unspecified
// that hold UTC wall-clock time. The target never writes oban_job_id or snapshot_job_id.

internal sealed class CatalogImportRow
{
    public Guid Id { get; set; }

    public string Game { get; set; } = string.Empty;

    public string Provider { get; set; } = string.Empty;

    public string DatasetType { get; set; } = string.Empty;

    public string? DownloadUri { get; set; }

    public DateTime? SourceUpdatedAt { get; set; }

    public long? Size { get; set; }

    public string Status { get; set; } = string.Empty;

    public int? CardCount { get; set; }

    public string? ErrorSummary { get; set; }

    public DateTime StartedAt { get; set; }

    public DateTime? FinishedAt { get; set; }

    public DateTime InsertedAt { get; set; }

    public DateTime UpdatedAt { get; set; }

    public string SourceKind { get; set; } = string.Empty;

    public int SkippedCount { get; set; }

    public string? WarningSummary { get; set; }

    public int? OracleCount { get; set; }

    public int? PrintCount { get; set; }

    public int? StandardFamilyPrintCount { get; set; }

    public int? SetCount { get; set; }

    public string? SetsSourceUri { get; set; }

    public DateTime? SetsUpdatedAt { get; set; }

    public string? SetsDigest { get; set; }

    public long? ObanJobId { get; set; }

    public string? Selection { get; set; }

    public long? TargetJobId { get; set; }
}

internal sealed class CatalogSetRow
{
    public string Code { get; set; } = string.Empty;

    public Guid ScryfallId { get; set; }

    public string Name { get; set; } = string.Empty;

    public string? SetType { get; set; }

    public DateOnly? ReleasedAt { get; set; }

    public string? ParentSetCode { get; set; }

    public string? IconSvgUri { get; set; }

    public string? SearchUri { get; set; }

    public int? CardCount { get; set; }

    public bool Digital { get; set; }

    public string? StandardReleaseRootCode { get; set; }

    public bool IsMainlineStandardRelease { get; set; }

    public bool IsStandardReleaseMember { get; set; }

    public Guid? CatalogImportId { get; set; }

    public DateTime InsertedAt { get; set; }

    public DateTime UpdatedAt { get; set; }
}

internal sealed class CatalogOracleCardRow
{
    public Guid Id { get; set; }

    public string Game { get; set; } = string.Empty;

    public string Provider { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string[] FaceNames { get; set; } = [];

    public string SearchText { get; set; } = string.Empty;

    public Guid? FeaturedPrintId { get; set; }

    public int PrintCount { get; set; }

    public int StandardFamilyPrintCount { get; set; }

    public string Payload { get; set; } = string.Empty;

    public Guid? CatalogImportId { get; set; }

    public DateTime InsertedAt { get; set; }

    public DateTime UpdatedAt { get; set; }
}

internal sealed class CatalogPrintRow
{
    public Guid Id { get; set; }

    public Guid OracleCardId { get; set; }

    public string Game { get; set; } = string.Empty;

    public string Provider { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string[] FaceNames { get; set; } = [];

    public string SetCode { get; set; } = string.Empty;

    public string SetName { get; set; } = string.Empty;

    public string CollectorNumber { get; set; } = string.Empty;

    public DateOnly? ReleasedAt { get; set; }

    public string? SetType { get; set; }

    public string? Layout { get; set; }

    public string? Rarity { get; set; }

    public string? ScryfallUri { get; set; }

    public string? ImageUri { get; set; }

    public string SearchText { get; set; } = string.Empty;

    public bool IsStandardFamilyPrint { get; set; }

    public string Payload { get; set; } = string.Empty;

    public Guid? CatalogImportId { get; set; }

    public DateTime InsertedAt { get; set; }

    public DateTime UpdatedAt { get; set; }

    public string? ParentSetCode { get; set; }

    public string? IconSvgUri { get; set; }

    public string? StandardReleaseRootCode { get; set; }

    public bool IsVariation { get; set; }

    public Guid? VariationOfPrintId { get; set; }

    public Guid? VariationRootPrintId { get; set; }

    public decimal? PriceUsd { get; set; }

    public decimal? PriceUsdFoil { get; set; }

    public decimal? PriceUsdEtched { get; set; }

    public decimal? PriceEur { get; set; }

    public decimal? PriceEurFoil { get; set; }

    public decimal? PriceTix { get; set; }

    public bool IsNonfoilAvailable { get; set; }

    public bool IsFoilAvailable { get; set; }

    public bool IsEtchedAvailable { get; set; }
}

internal sealed class CatalogPricingRefreshRow
{
    public Guid Id { get; set; }

    public string Game { get; set; } = string.Empty;

    public string Provider { get; set; } = string.Empty;

    public string DatasetType { get; set; } = string.Empty;

    public string? DownloadUri { get; set; }

    public DateTime? SourceUpdatedAt { get; set; }

    public long? Size { get; set; }

    public string Status { get; set; } = string.Empty;

    public int? MatchedPrintCount { get; set; }

    public int? UpdatedPrintCount { get; set; }

    public int? MissingPrintCount { get; set; }

    public string? ErrorSummary { get; set; }

    public long? ObanJobId { get; set; }

    public DateTime StartedAt { get; set; }

    public DateTime? FinishedAt { get; set; }

    public DateTime InsertedAt { get; set; }

    public DateTime UpdatedAt { get; set; }

    public long? TargetJobId { get; set; }
}

internal sealed class CatalogRefreshSignalEvaluationRow
{
    public Guid Id { get; set; }

    public string Decision { get; set; } = string.Empty;

    public string[] SignalKeys { get; set; } = [];

    public string ReasonSummary { get; set; } = string.Empty;

    public string? ErrorSummary { get; set; }

    public DateTime? ObservedBulkUpdatedAt { get; set; }

    public long? ObservedBulkSize { get; set; }

    public DateTime? ObservedSetsUpdatedAt { get; set; }

    public string[] ObservedSetCodes { get; set; } = [];

    public long? SnapshotJobId { get; set; }

    public DateTime EvaluatedAt { get; set; }

    public DateTime InsertedAt { get; set; }

    public DateTime UpdatedAt { get; set; }

    public long? TargetSnapshotJobId { get; set; }
}
