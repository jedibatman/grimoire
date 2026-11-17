using Grimoire.Server.Features.Catalog.Internal.Http;

namespace Grimoire.Server.Features.Catalog.Internal.Reading;

/// <summary>
/// The Slice 2 stand-in for the catalog read service: an empty page, no card or print,
/// and no filter options. It reads nothing. The orchestrator replaces it with the real
/// service when Slice 3 integrates.
/// </summary>
internal sealed class StubCatalogReadService : ICatalogReadService
{
    public Task<CatalogSearchResponse> SearchAsync(
        CatalogSearchRequest request,
        string displayLocale,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        return Task.FromResult(new CatalogSearchResponse(
            [],
            new CatalogSearchMeta(
                request.Page,
                CatalogSearchRequest.PageSize,
                TotalEntries: 0,
                TotalPages: 1,
                HasMore: false,
                NextPage: null,
                request.Mode)));
    }

    public Task<CatalogOracleCardDetail?> GetCardAsync(
        CatalogIdentifier cardId,
        string displayLocale,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult<CatalogOracleCardDetail?>(null);
    }

    public Task<CatalogGroupedPrints?> GetGroupedPrintsAsync(
        CatalogIdentifier cardId,
        string displayLocale,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult<CatalogGroupedPrints?>(null);
    }

    public Task<CatalogIndividualPrint?> GetPrintAsync(
        CatalogIdentifier printId,
        string displayLocale,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult<CatalogIndividualPrint?>(null);
    }

    public Task<CatalogFilterOptions> GetFilterOptionsAsync(
        string displayLocale,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(new CatalogFilterOptions([], [], []));
    }
}
