using Grimoire.Server.Features.Catalog.Internal.Ingestion;
using Grimoire.Server.Features.Catalog.Internal.Persistence;
using Grimoire.Server.Features.Catalog.Internal.Pricing;
using Microsoft.EntityFrameworkCore;

namespace Grimoire.Server.Features.Catalog.Internal.Summaries;

/// <summary>The freshness statuses (Phoenix <c>:fresh</c>, <c>:stale</c>, and <c>:missing</c>).</summary>
internal static class CatalogFreshnessStatuses
{
    public const string Fresh = "fresh";
    public const string Stale = "stale";
    public const string Missing = "missing";
}

/// <summary>
/// Phoenix <c>catalog_import_freshness/2</c> of the latest completed snapshot import: the
/// status, the window, and the import's record fields.
/// </summary>
internal sealed record CatalogSnapshotFreshness(
    string Status,
    DateTimeOffset? LastRefreshedAt,
    DateTimeOffset? StaleAt,
    long StaleAfterSeconds,
    Guid? ImportId,
    string? ImportStatus,
    string? SourceKind,
    DateTimeOffset? SourceUpdatedAt,
    DateTimeOffset? SetsUpdatedAt,
    int? OracleCount,
    int? PrintCount,
    int? SetCount,
    string? WarningSummary);

/// <summary>
/// Phoenix <c>pricing_refresh_freshness/2</c> of the latest completed or skipped pricing
/// refresh: the status, the window, and the refresh's record fields.
/// </summary>
internal sealed record CatalogPricingFreshness(
    string Status,
    Guid? RefreshId,
    string? RefreshStatus,
    DateTimeOffset? LastRefreshedAt,
    DateTimeOffset? StaleAt,
    long StaleAfterSeconds,
    DateTimeOffset? SourceUpdatedAt);

/// <summary>
/// Read-time freshness (design Decision 9), with the baseline windows: seven days over the
/// latest completed snapshot, 24 hours over the latest completed or skipped pricing refresh.
/// A record is fresh through its boundary instant and stale only after it; no record is
/// missing. The refresh instant is <c>finished_at</c>, else <c>started_at</c>, else
/// <c>inserted_at</c>, and <c>now</c> is truncated to whole seconds, as in Phoenix.
/// </summary>
internal static class CatalogFreshness
{
    public static readonly TimeSpan SnapshotStaleAfter = TimeSpan.FromDays(7);
    public static readonly TimeSpan PricingStaleAfter = TimeSpan.FromHours(24);

    public static CatalogSnapshotFreshness Snapshot(CatalogImportRow? import, DateTimeOffset now)
    {
        var lastRefreshedAt = import is { Status: CatalogAuditStatuses.Completed }
            ? Utc(import.FinishedAt ?? import.StartedAt)
            : (DateTimeOffset?)null;
        var (status, staleAt) = Classify(lastRefreshedAt, SnapshotStaleAfter, now);
        return new CatalogSnapshotFreshness(
            status,
            lastRefreshedAt,
            staleAt,
            (long)SnapshotStaleAfter.TotalSeconds,
            import?.Id,
            import?.Status,
            import?.SourceKind,
            Utc(import?.SourceUpdatedAt),
            Utc(import?.SetsUpdatedAt),
            import?.OracleCount,
            import?.PrintCount,
            import?.SetCount,
            import?.WarningSummary);
    }

    public static CatalogPricingFreshness Pricing(CatalogPricingRefreshRow? refresh, DateTimeOffset now)
    {
        var lastRefreshedAt = refresh is { Status: CatalogAuditStatuses.Completed or CatalogAuditStatuses.Skipped }
            ? Utc(refresh.FinishedAt ?? refresh.StartedAt)
            : (DateTimeOffset?)null;
        var (status, staleAt) = Classify(lastRefreshedAt, PricingStaleAfter, now);
        return new CatalogPricingFreshness(
            status,
            refresh?.Id,
            refresh?.Status,
            lastRefreshedAt,
            staleAt,
            (long)PricingStaleAfter.TotalSeconds,
            Utc(refresh?.SourceUpdatedAt));
    }

    /// <summary>A stored <c>timestamp(0)</c> value, which holds UTC, as an instant.</summary>
    public static DateTimeOffset? Utc(DateTime? value) =>
        value is { } stored ? new DateTimeOffset(DateTime.SpecifyKind(stored, DateTimeKind.Utc)) : null;

    private static (string Status, DateTimeOffset? StaleAt) Classify(DateTimeOffset? lastRefreshedAt, TimeSpan window, DateTimeOffset now)
    {
        if (lastRefreshedAt is not { } refreshed)
        {
            return (CatalogFreshnessStatuses.Missing, null);
        }

        var staleAt = refreshed + window;
        return (CatalogDateTimeText.TruncateToSeconds(now) > staleAt ? CatalogFreshnessStatuses.Stale : CatalogFreshnessStatuses.Fresh, staleAt);
    }
}

/// <summary>Reads the freshness facts and the latest pricing attempt from the audit rows.</summary>
internal sealed class CatalogFreshnessReader(IDbContextFactory<CatalogDbContext> contexts, TimeProvider time)
{
    public async Task<CatalogSnapshotFreshness> SnapshotAsync(CancellationToken cancellationToken)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        var import = await CatalogImportAuditReads.LatestSuccessful(context, CatalogAuditValues.SnapshotSourceKind)
            .FirstOrDefaultAsync(cancellationToken);
        return CatalogFreshness.Snapshot(import, time.GetUtcNow());
    }

    public async Task<CatalogPricingFreshness> PricingAsync(CancellationToken cancellationToken)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        var refresh = await CatalogPricingAudits.LatestSuccessful(context).FirstOrDefaultAsync(cancellationToken);
        return CatalogFreshness.Pricing(refresh, time.GetUtcNow());
    }

    /// <summary>Phoenix <c>latest_pricing_refresh/1</c>: the latest attempt of any status.</summary>
    public async Task<CatalogPricingRefreshRow?> LatestPricingAttemptAsync(CancellationToken cancellationToken)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        return await CatalogPricingAudits.Latest(context).FirstOrDefaultAsync(cancellationToken);
    }
}
