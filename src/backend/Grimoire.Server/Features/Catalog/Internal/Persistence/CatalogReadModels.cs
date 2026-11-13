using Grimoire.Server.Features.Catalog.Contracts;

namespace Grimoire.Server.Features.Catalog.Internal.Persistence;

/// <summary>
/// Applies the catalog readiness rule to the legacy connection without consulting
/// the target verification record.
/// </summary>
internal interface ILegacyCatalogObservationProbe
{
    Task<CatalogStateResult> ObserveAsync(CancellationToken cancellationToken);
}

internal sealed record CatalogCardSummary(
    Guid Id,
    string Name,
    IReadOnlyList<string> FaceNames,
    Guid? FeaturedPrintId,
    string? SetCode,
    string? SetName,
    string? CollectorNumber,
    DateOnly? ReleasedAt,
    string? ImageUri);

internal sealed record CatalogFeaturedPrint(
    Guid Id,
    string SetCode,
    string SetName,
    string CollectorNumber,
    DateOnly? ReleasedAt,
    string? ImageUri,
    string? ScryfallUri);

internal sealed record CatalogCardDetail(
    Guid Id,
    string Name,
    IReadOnlyList<string> FaceNames,
    CatalogFeaturedPrint? FeaturedPrint);

internal sealed record CatalogPage(
    IReadOnlyList<CatalogCardSummary> Items,
    int Page,
    int PageSize,
    bool HasMore);

internal interface ICatalogReader
{
    Task<CatalogPage> ListAsync(
        string? query,
        int page,
        CancellationToken cancellationToken);

    Task<CatalogCardDetail?> GetDetailAsync(
        Guid id,
        CancellationToken cancellationToken);
}
