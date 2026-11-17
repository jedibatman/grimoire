namespace Grimoire.Server.Features.Catalog.Internal.Persistence;

/// <summary>
/// Drops the cached catalog readiness so the next request observes the legacy catalog
/// again. Readers and the catalog endpoints call it when a read is refused after the
/// readiness check passed, for example with <c>42501</c>.
/// </summary>
internal interface ICatalogReadinessInvalidation
{
    void Invalidate();
}
