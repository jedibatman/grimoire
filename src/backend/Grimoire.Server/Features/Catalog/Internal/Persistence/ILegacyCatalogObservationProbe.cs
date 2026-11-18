using Grimoire.Server.Features.Catalog.Contracts;

namespace Grimoire.Server.Features.Catalog.Internal.Persistence;

/// <summary>
/// Applies the catalog readiness rule to the legacy connection without consulting
/// the target verification record.
/// </summary>
internal interface ILegacyCatalogObservationProbe
{
    Task<CatalogStateResult> ObserveAsync(CancellationToken cancellationToken);

    /// <summary>
    /// The same observation plus Phoenix's two readiness facts about the decisive
    /// completed import (<c>catalog_ready?</c> and <c>mtg_commander_catalog_ready?</c>).
    /// </summary>
    Task<LegacyCatalogObservation> ObserveReadinessAsync(CancellationToken cancellationToken);
}

/// <summary>
/// One legacy observation. <see cref="GeneralReady"/> and <see cref="CommanderReady"/>
/// are false whenever the required shape could not be confirmed.
/// </summary>
internal sealed record LegacyCatalogObservation(
    CatalogStateResult State,
    bool GeneralReady,
    bool CommanderReady);
