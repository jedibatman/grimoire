using Grimoire.Server.Features.Catalog.Internal.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Grimoire.Server.Features.Catalog.Internal.Summaries;

/// <summary>
/// The read-only import audit queries the recurring work reads, from Phoenix's catalog
/// context. The import lifecycle writes live in <see cref="Ingestion.CatalogImportAudits"/>.
/// </summary>
internal static class CatalogImportAuditReads
{
    /// <summary>
    /// Phoenix <c>latest_successful_import/2</c>: <c>completed</c> MTG imports, optionally of
    /// one source kind, by <c>finished_at DESC</c> (NULLs first, as PostgreSQL sorts them) then
    /// <c>inserted_at DESC</c>, with the id as a deterministic tiebreaker.
    /// </summary>
    public static IQueryable<CatalogImportRow> LatestSuccessful(CatalogDbContext context, string? sourceKind = null)
    {
        ArgumentNullException.ThrowIfNull(context);

        var imports = context.Imports.AsNoTracking().Where(import =>
            import.Game == CatalogAuditValues.Game &&
            import.Provider == CatalogAuditValues.Provider &&
            import.DatasetType == CatalogAuditValues.DatasetType &&
            import.Status == CatalogAuditStatuses.Completed);
        if (sourceKind is not null)
        {
            imports = imports.Where(import => import.SourceKind == sourceKind);
        }

        return imports
            .OrderByDescending(import => import.FinishedAt == null)
            .ThenByDescending(import => import.FinishedAt)
            .ThenByDescending(import => import.InsertedAt)
            .ThenByDescending(import => import.Id);
    }
}
