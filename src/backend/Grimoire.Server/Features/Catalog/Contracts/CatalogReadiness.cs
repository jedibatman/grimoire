namespace Grimoire.Server.Features.Catalog.Contracts;

/// <summary>
/// One catalog readiness observation for other features. Every member is a fixed
/// token or flag; none carries catalog data or a connection string.
/// </summary>
/// <param name="State">Whether catalog reads may run.</param>
/// <param name="Reason">The stable reason token behind <paramref name="State"/>.</param>
/// <param name="GeneralReady">True when the latest completed import has at least one set.</param>
/// <param name="CommanderReady">True when that import is also a full catalog selection.</param>
public sealed record CatalogReadinessSnapshot(
    CatalogState State,
    string Reason,
    bool GeneralReady,
    bool CommanderReady);

/// <summary>
/// Reports catalog readiness. Catalog reads may run only when
/// <see cref="CatalogReadinessSnapshot.State"/> is <see cref="CatalogState.Available"/>.
/// </summary>
public interface ICatalogReadiness
{
    ValueTask<CatalogReadinessSnapshot> GetAsync(CancellationToken cancellationToken);
}
