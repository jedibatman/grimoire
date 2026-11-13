namespace Grimoire.Server.Features.Catalog.Internal.Persistence;

internal sealed class LegacyCatalogImport
{
    public Guid Id { get; set; }

    public string Game { get; set; } = string.Empty;

    public string Provider { get; set; } = string.Empty;

    public string DatasetType { get; set; } = string.Empty;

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
}

internal sealed class LegacyCatalogPrint
{
    public Guid Id { get; set; }

    public Guid OracleCardId { get; set; }

    public string SetCode { get; set; } = string.Empty;

    public string SetName { get; set; } = string.Empty;

    public string CollectorNumber { get; set; } = string.Empty;

    public DateOnly? ReleasedAt { get; set; }

    public string? ImageUri { get; set; }

    public string? ScryfallUri { get; set; }
}
