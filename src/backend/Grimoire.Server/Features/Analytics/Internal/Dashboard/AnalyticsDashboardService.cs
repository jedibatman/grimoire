using System.Data;
using System.Globalization;
using Grimoire.Server.Features.Analytics.Internal.Capture;
using Grimoire.Server.Features.Analytics.Internal.Http;
using Grimoire.Server.Features.Analytics.Internal.Http.Dashboard;
using Grimoire.Server.Features.Analytics.Internal.Persistence;
using Grimoire.Server.Features.Analytics.Internal.Rules;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Infrastructure.Diagnostics;
using Microsoft.EntityFrameworkCore;

namespace Grimoire.Server.Features.Analytics.Internal.Dashboard;

/// <summary>
/// One dashboard load: the response, or the <c>analyticsState</c> token of the
/// analytics-unavailable answer. Exactly one is present.
/// </summary>
internal sealed record AnalyticsDashboardLoad(
    AnalyticsDashboardResponse? Response,
    AnalyticsUnavailableStateToken? Unavailable)
{
    public static AnalyticsDashboardLoad Loaded(AnalyticsDashboardResponse response) => new(response, null);

    public static AnalyticsDashboardLoad Refused(AnalyticsUnavailableStateToken token) => new(null, token);
}

/// <summary>
/// The dashboard read model over one owner's persisted snapshots. A load:
/// <list type="number">
/// <item>consults the analytics gate and answers <c>absent</c> or <c>incompatible</c> without
/// a read when it is closed;</item>
/// <item>when the owner's latest snapshot is not dated the current UTC date (none, an earlier
/// date, or a later one), captures the current date's snapshot with source
/// <c>analytics_page</c> and reports that capture's own outcome (<c>captured</c> or
/// <c>deduplicated</c>), answering <c>collection-unavailable</c> or <c>capture-failed</c> when
/// it fails; otherwise it writes nothing and reports <c>present</c>. A capture the caller's
/// cancellation ended propagates that cancellation instead;</item>
/// <item>in one read-only <c>REPEATABLE READ</c> transaction, reads the 30 most recent headers
/// and the priced positions of the latest snapshot and the newest one dated before it, so
/// every header matches its positions even beside a concurrent capture, then applies the
/// history, movement, and concentration rules;</item>
/// <item>reads the catalog pricing freshness, and reports prices changed since capture only
/// when a refresh completed (not skipped) after the latest snapshot's update time, without
/// capturing again.</item>
/// </list>
/// Every read is scoped to the owner, which the caller takes from the current user only.
/// Raw decimals keep their stored scale; every display value uses the given display locale.
/// </summary>
internal sealed class AnalyticsDashboardService(
    IAnalyticsStateProbe gate,
    IAnalyticsSnapshotCapture capture,
    IDbContextFactory<AnalyticsDbContext> contexts,
    ICatalogPricingFreshness pricing,
    ICatalogDisplayFormatting formatting,
    TimeProvider time,
    ILogger<AnalyticsDashboardService> logger)
{
    private const string ReadStage = "read";

    public async Task<AnalyticsDashboardLoad> LoadAsync(Guid ownerId, string displayLocale, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(displayLocale);
        var started = time.GetTimestamp();

        var state = await gate.ObserveAsync(cancellationToken);
        if (!state.IsAvailable)
        {
            return Refuse(GateToken(state.State), started);
        }

        var today = DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);
        var latestDate = await ReadAsync(
            context => context.Snapshots
                .Where(snapshot => snapshot.UserId == ownerId)
                .MaxAsync(static snapshot => (DateOnly?)snapshot.SnapshotDate, cancellationToken),
            started,
            cancellationToken);

        AnalyticsSnapshotStatusToken status;
        if (latestDate == today)
        {
            status = AnalyticsSnapshotStatusToken.Present;
        }
        else
        {
            var outcome = await capture.CaptureAsync(ownerId, AnalyticsCaptureSources.AnalyticsPage, null, cancellationToken);
            switch (outcome.Status)
            {
                case AnalyticsSnapshotCaptureStatus.Captured:
                    status = AnalyticsSnapshotStatusToken.Captured;
                    break;
                case AnalyticsSnapshotCaptureStatus.Deduplicated:
                    status = AnalyticsSnapshotStatusToken.Deduplicated;
                    break;
                case AnalyticsSnapshotCaptureStatus.Unavailable:
                    return Refuse(GateToken(outcome.UnavailableState ?? AnalyticsState.Incompatible), started);
                default:
                    // The capture answers its own time bound and the caller's cancellation
                    // with one stage; only the caller's is a cancelled request, not a failure.
                    cancellationToken.ThrowIfCancellationRequested();
                    return Refuse(
                        outcome.FailureStage == AnalyticsCaptureStages.CollectionUnavailable
                            ? AnalyticsUnavailableStateToken.CollectionUnavailable
                            : AnalyticsUnavailableStateToken.CaptureFailed,
                        started);
            }
        }

        var snapshots = await ReadAsync(context => ReadSnapshotsAsync(context, ownerId, cancellationToken), started, cancellationToken);
        var freshness = await GuardAsync(() => pricing.GetAsync(cancellationToken), started, cancellationToken);

        var response = Present(status, snapshots, freshness, today, displayLocale);
        DiagnosticEvents.AnalyticsDashboardLoaded(logger, Token(status), response.History.Count, Elapsed(started));
        return AnalyticsDashboardLoad.Loaded(response);
    }

    /// <summary>
    /// The history window, oldest first, and the priced positions of its latest snapshot and
    /// the newest snapshot dated before it, read in one read-only <c>REPEATABLE READ</c>
    /// transaction: both statements see one database state, so a capture committing between
    /// them cannot pair an earlier header's total with its replaced positions.
    /// </summary>
    private static async Task<DashboardSnapshots> ReadSnapshotsAsync(
        AnalyticsDbContext context,
        Guid ownerId,
        CancellationToken cancellationToken)
    {
        await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        await context.Database.ExecuteSqlRawAsync("SET TRANSACTION READ ONLY", cancellationToken);

        var rows = await context.Snapshots
            .Where(snapshot => snapshot.UserId == ownerId)
            .OrderByDescending(static snapshot => snapshot.SnapshotDate)
            .ThenByDescending(static snapshot => snapshot.UpdatedAt)
            .ThenByDescending(static snapshot => snapshot.Id)
            .Take(AnalyticsHistoryProductRule.HistoryLimit)
            .ToListAsync(cancellationToken);

        var history = AnalyticsHistoryProductRule.Window(rows.Select(Header));
        if (history.Count == 0)
        {
            // A successful capture or a present snapshot precedes this read, so only a
            // concurrent removal of the owner leaves nothing.
            throw new InvalidOperationException("The owner has no snapshot after the load.");
        }

        var latest = history[^1];
        var prior = AnalyticsHistoryProductRule.Prior(history, latest);
        Guid[] snapshotIds = prior is null ? [latest.Id] : [latest.Id, prior.Id];
        var positions = await context.SnapshotPositions
            .Where(position => snapshotIds.Contains(position.SnapshotId)
                && position.ValuationStatus == AnalyticsValuationStatuses.Priced
                && position.EstimatedValueUsd != null)
            .ToListAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new DashboardSnapshots(
            history,
            latest,
            prior,
            PositionsOf(positions, latest.Id),
            prior is null ? [] : PositionsOf(positions, prior.Id));
    }

    /// <summary>
    /// One snapshot's priced positions in the dashboard's position order: estimated value
    /// descending, then position key in ordinal order. Every position here has an estimate,
    /// so the order of absent estimates does not arise.
    /// </summary>
    private static AnalyticsPositionValues[] PositionsOf(IEnumerable<SnapshotPositionRow> rows, Guid snapshotId) =>
    [
        .. rows
            .Where(row => row.SnapshotId == snapshotId)
            .OrderByDescending(static row => row.EstimatedValueUsd)
            .ThenBy(static row => row.PositionKey, StringComparer.Ordinal)
            .Select(static row => new AnalyticsPositionValues(
                row.PositionKey,
                row.Game,
                row.Name,
                row.SetCode,
                row.CollectorNumber,
                row.CatalogPrintId,
                row.Finish,
                row.Condition,
                row.Notes,
                row.CopyCount,
                row.ValuationStatus,
                row.UnitPriceUsd,
                row.EstimatedValueUsd))
    ];

    private AnalyticsDashboardResponse Present(
        AnalyticsSnapshotStatusToken status,
        DashboardSnapshots snapshots,
        CatalogPricingFreshnessSnapshot freshness,
        DateOnly today,
        string displayLocale)
    {
        var history = snapshots.History.Select(header => Snapshot(header, displayLocale)).ToArray();
        var comparisonWindowReady = snapshots.Prior is not null;

        IReadOnlyList<AnalyticsDashboardMovement> movers = [];
        IReadOnlyList<AnalyticsDashboardMovement> losers = [];
        if (snapshots.Prior is { } prior)
        {
            movers = Movement(snapshots, prior, AnalyticsMovementDirection.Movers, displayLocale);
            losers = Movement(snapshots, prior, AnalyticsMovementDirection.Losers, displayLocale);
        }

        var concentration = AnalyticsConcentrationProductRule
            .Select(snapshots.LatestPositions, snapshots.Latest.Values.TotalValueUsd)
            .Select(row => new AnalyticsDashboardConcentration(
                row.Position.PositionKey,
                row.Position.Name,
                row.Position.SetCode,
                row.Position.CollectorNumber,
                row.Position.Finish,
                row.Position.Condition,
                Raw(row.Position.EstimatedValueUsd!.Value),
                Usd(row.Position.EstimatedValueUsd.Value, displayLocale),
                row.ShareOfTotal.ToString(),
                AnalyticsPercentProductRule.Format(row.ShareOfTotal)))
            .ToArray();

        var capturedAt = snapshots.Latest.UpdatedAt;
        var valuation = new AnalyticsDashboardValuation(
            capturedAt,
            snapshots.Latest.SnapshotDate,
            snapshots.Latest.SnapshotDate == today,
            new AnalyticsDashboardPricing(
                freshness.Status,
                freshness.RefreshedAt,
                formatting.FormatDateTime(freshness.RefreshedAt, displayLocale)),
            freshness.CompletedAt is { } completedAt && completedAt > capturedAt);

        return new AnalyticsDashboardResponse(
            status,
            history,
            history[^1],
            comparisonWindowReady,
            movers,
            losers,
            concentration,
            valuation);
    }

    private AnalyticsDashboardMovement[] Movement(
        DashboardSnapshots snapshots,
        AnalyticsSnapshotHeader prior,
        AnalyticsMovementDirection direction,
        string displayLocale)
    {
        var queried = AnalyticsMovementProductRule.Query(
            snapshots.LatestPositions,
            snapshots.PriorPositions,
            prior.SnapshotDate,
            direction);
        return
        [
            .. AnalyticsMovementProductRule.Shown(queried, direction).Select(row => new AnalyticsDashboardMovement(
                row.Position.PositionKey,
                row.Position.Name,
                row.Position.SetCode,
                row.Position.CollectorNumber,
                row.Position.Finish,
                row.Position.Condition,
                Raw(row.CurrentValueUsd),
                Usd(row.CurrentValueUsd, displayLocale),
                Raw(row.DeltaValueUsd),
                AnalyticsDeltaDisplayProductRule.Format(row.DeltaValueUsd, value => Usd(value, displayLocale)),
                prior.SnapshotDate,
                formatting.FormatDate(prior.SnapshotDate, displayLocale)!))
        ];
    }

    private AnalyticsDashboardSnapshot Snapshot(AnalyticsSnapshotHeader header, string displayLocale) =>
        new(
            header.SnapshotDate,
            formatting.FormatDate(header.SnapshotDate, displayLocale)!,
            Raw(header.Values.TotalValueUsd),
            Usd(header.Values.TotalValueUsd, displayLocale),
            header.Values.TotalCopies,
            header.Values.UniqueCards,
            header.Values.PricedGroups,
            header.Values.MissingFinishGroups,
            header.Values.MissingPriceGroups);

    private static AnalyticsSnapshotHeader Header(SnapshotRow row) =>
        new(
            row.Id,
            row.SnapshotDate,
            new DateTimeOffset(DateTime.SpecifyKind(row.UpdatedAt, DateTimeKind.Utc)),
            new AnalyticsSnapshotHeaderValues(
                row.TotalValueUsd,
                row.TotalCopies,
                row.UniqueCards,
                row.PricedGroups,
                row.MissingFinishGroups,
                row.MissingPriceGroups),
            row.CaptureSource);

    /// <summary>Runs one analytics read on a fresh context, as <see cref="GuardAsync"/>.</summary>
    private Task<T> ReadAsync<T>(
        Func<AnalyticsDbContext, Task<T>> read,
        long started,
        CancellationToken cancellationToken) =>
        GuardAsync(
            async () =>
            {
                await using var context = await contexts.CreateDbContextAsync(cancellationToken);
                return await read(context);
            },
            started,
            cancellationToken);

    /// <summary>
    /// Runs one read. A failure other than the caller's cancellation logs the <c>read</c>
    /// stage and is rethrown, so the request answers the platform's unexpected-failure
    /// Problem.
    /// </summary>
    private async Task<T> GuardAsync<T>(Func<Task<T>> read, long started, CancellationToken cancellationToken)
    {
        try
        {
            return await read();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            DiagnosticEvents.AnalyticsDashboardLoadFailed(logger, ReadStage, Elapsed(started));
            throw;
        }
    }

    private AnalyticsDashboardLoad Refuse(AnalyticsUnavailableStateToken token, long started)
    {
        DiagnosticEvents.AnalyticsDashboardLoadFailed(logger, Token(token), Elapsed(started));
        return AnalyticsDashboardLoad.Refused(token);
    }

    private double Elapsed(long started) => time.GetElapsedTime(started).TotalMilliseconds;

    private string Usd(decimal value, string displayLocale) =>
        formatting.FormatCurrency(value, DisplayCurrencies.Usd, displayLocale)!;

    /// <summary>Invariant plain notation with the value's own scale.</summary>
    private static string Raw(decimal value) => value.ToString(CultureInfo.InvariantCulture);

    private static AnalyticsUnavailableStateToken GateToken(AnalyticsState state) =>
        state == AnalyticsState.Absent ? AnalyticsUnavailableStateToken.Absent : AnalyticsUnavailableStateToken.Incompatible;

    private static string Token(AnalyticsSnapshotStatusToken status) => status switch
    {
        AnalyticsSnapshotStatusToken.Captured => "captured",
        AnalyticsSnapshotStatusToken.Deduplicated => "deduplicated",
        _ => "present"
    };

    private static string Token(AnalyticsUnavailableStateToken token) => token switch
    {
        AnalyticsUnavailableStateToken.Absent => "absent",
        AnalyticsUnavailableStateToken.Incompatible => "incompatible",
        AnalyticsUnavailableStateToken.CollectionUnavailable => "collection-unavailable",
        _ => "capture-failed"
    };

    private sealed record DashboardSnapshots(
        IReadOnlyList<AnalyticsSnapshotHeader> History,
        AnalyticsSnapshotHeader Latest,
        AnalyticsSnapshotHeader? Prior,
        IReadOnlyList<AnalyticsPositionValues> LatestPositions,
        IReadOnlyList<AnalyticsPositionValues> PriorPositions);
}
