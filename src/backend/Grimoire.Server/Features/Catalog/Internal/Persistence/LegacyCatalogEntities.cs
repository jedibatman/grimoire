namespace Grimoire.Server.Features.Catalog.Internal.Persistence;

// Read-only mappings of the legacy catalog columns named in LegacyCatalogShape.v2.json.
// A payload is the raw jsonb text; readers parse it and never write it back.

internal sealed class LegacyCatalogImport
{
    public Guid Id { get; set; }

    public string Game { get; set; } = string.Empty;

    public string Provider { get; set; } = string.Empty;

    public string DatasetType { get; set; } = string.Empty;

    public string SourceKind { get; set; } = string.Empty;

    public string? Selection { get; set; }

    public string Status { get; set; } = string.Empty;

    public int? SetCount { get; set; }

    public DateTime? FinishedAt { get; set; }

    public DateTime InsertedAt { get; set; }
}

internal sealed class LegacyCatalogOracleCard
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
}

internal sealed class LegacyCatalogPrint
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

    public string? ParentSetCode { get; set; }

    public string? IconSvgUri { get; set; }

    public string? StandardReleaseRootCode { get; set; }

    public bool IsStandardFamilyPrint { get; set; }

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

    public string Payload { get; set; } = string.Empty;
}

internal sealed class LegacyCatalogSet
{
    public string Code { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public DateOnly? ReleasedAt { get; set; }

    public string? IconSvgUri { get; set; }
}
