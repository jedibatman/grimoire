using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.Http;

namespace Grimoire.Server.Features.Catalog.Internal.Reading;

/// <summary>
/// The one catalog read service both transports call (design Decision 6). The endpoints
/// check scope, readiness, and the bound input first, so every call here runs against a
/// ready catalog with validated input. Each operation takes the bound request, the
/// resolved display locale (<see cref="DisplayLocales"/>), and the request's cancellation.
/// </summary>
internal interface ICatalogReadService
{
    /// <summary>One page of browse or search results.</summary>
    Task<CatalogSearchResponse> SearchAsync(
        CatalogSearchRequest request,
        string displayLocale,
        CancellationToken cancellationToken);

    /// <returns>The Oracle-card detail, or <c>null</c> when no such card exists.</returns>
    Task<CatalogOracleCardDetail?> GetCardAsync(
        CatalogIdentifier cardId,
        string displayLocale,
        CancellationToken cancellationToken);

    /// <returns>The card's grouped prints, or <c>null</c> when no such card exists.</returns>
    Task<CatalogGroupedPrints?> GetGroupedPrintsAsync(
        CatalogIdentifier cardId,
        string displayLocale,
        CancellationToken cancellationToken);

    /// <returns>The individual print, or <c>null</c> when no such print exists.</returns>
    Task<CatalogIndividualPrint?> GetPrintAsync(
        CatalogIdentifier printId,
        string displayLocale,
        CancellationToken cancellationToken);

    /// <summary>The browser filter options. Nothing in them is localized yet.</summary>
    Task<CatalogFilterOptions> GetFilterOptionsAsync(
        string displayLocale,
        CancellationToken cancellationToken);
}

/// <summary>
/// Thrown by a read that finds the catalog unusable after the readiness check passed,
/// for example a <c>42501</c> permission failure on the legacy connection. Both
/// transports answer it with the catalog-unavailable outcome, never an unexpected error.
/// </summary>
/// <param name="State">The state to report; never <see cref="CatalogState.Available"/>.</param>
/// <param name="Reason">A fixed reason token; never a data value or SQL text.</param>
internal sealed class CatalogReadUnavailableException(CatalogState state, string reason, Exception? innerException = null)
    : Exception("The catalog became unavailable during a read.", innerException)
{
    public CatalogState State { get; } = state == CatalogState.Available
        ? throw new ArgumentOutOfRangeException(nameof(state), state, "An unavailable read cannot report the available state.")
        : state;

    public string Reason { get; } = string.IsNullOrWhiteSpace(reason)
        ? throw new ArgumentException("A reason token is required.", nameof(reason))
        : reason;
}
