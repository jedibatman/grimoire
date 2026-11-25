using System.Data;
using System.Globalization;
using System.Text.Json.Serialization;
using Grimoire.Server.Features.Analytics.Internal.Persistence;
using Grimoire.Server.Features.Operations.Contracts;
using Grimoire.Server.Infrastructure.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Grimoire.Server.Features.Analytics.Internal.Jobs;

/// <summary>
/// The <c>analytics.snapshot_capture</c> kind: a same-day retry of a failed post-mutation
/// capture, on its own <c>analytics</c> queue so it never waits behind catalog or pricing work.
/// It gets five attempts, no administrator retry, cancel, or stale scan, and its payload is
/// redacted wherever Operations shows jobs, because its arguments and partition name the owner.
/// </summary>
internal static class AnalyticsSnapshotCaptureJobs
{
    public const string KindName = "analytics.snapshot_capture";
    public const string Queue = "analytics";

    public static JobKind Kind { get; } = new(
        KindName,
        Queue,
        ArgsVersion: 1,
        AdministratorRecovery: false,
        MaxAttempts: 5,
        RedactPayload: true);

    /// <summary>The partition, <c>{user_id}:{snapshot_date}</c>: one incomplete retry per owner and day.</summary>
    public static string UniqueKey(Guid userId, DateOnly snapshotDate) =>
        string.Create(CultureInfo.InvariantCulture, $"{userId:D}:{snapshotDate:yyyy-MM-dd}");
}

/// <summary>
/// <c>analytics.snapshot_capture</c> arguments, version 1: the owner, the UTC snapshot date
/// the failed capture resolved, and its original capture source. Every member is required
/// and any other member is malformed, so the job is cancelled.
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record AnalyticsSnapshotCaptureJobArgs(Guid UserId, DateOnly SnapshotDate, string Source);

/// <summary>
/// Enqueues the day's retry after a failed post-mutation capture, in its own short
/// <c>READ COMMITTED</c> transaction bounded to five seconds and independent of the request's
/// token, so a cancelled request still leaves its retry. A second failure the same day meets
/// the partition's incomplete job and shares it. Its own failure is only logged.
/// </summary>
internal sealed class AnalyticsSnapshotRetryEnqueuer(
    IDbContextFactory<AnalyticsDbContext> contexts,
    IJobEnqueuer jobs,
    TimeProvider time,
    ILogger<AnalyticsSnapshotRetryEnqueuer> logger)
{
    public static readonly TimeSpan TimeBound = TimeSpan.FromSeconds(5);

    public async Task EnqueueAsync(Guid userId, DateOnly snapshotDate, string source, int groupCount)
    {
        var started = time.GetTimestamp();
        try
        {
            using var timeout = new CancellationTokenSource(TimeBound, time);
            var token = timeout.Token;
            var request = new JobRequest<AnalyticsSnapshotCaptureJobArgs>(
                AnalyticsSnapshotCaptureJobs.KindName,
                new AnalyticsSnapshotCaptureJobArgs(userId, snapshotDate, source),
                AnalyticsSnapshotCaptureJobs.UniqueKey(userId, snapshotDate));

            await using var context = await contexts.CreateDbContextAsync(token);
            context.Database.AutoSavepointsEnabled = false;
            await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, token);
            using var enqueued = await jobs.EnqueueAsync(transaction.GetDbTransaction(), request, token);
            await transaction.CommitAsync(token);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            DiagnosticEvents.AnalyticsSnapshotRetryEnqueueFailed(
                logger,
                source,
                snapshotDate,
                groupCount,
                exception.GetType().Name,
                time.GetElapsedTime(started).TotalMilliseconds);
            return;
        }

        DiagnosticEvents.AnalyticsSnapshotRetryEnqueued(
            logger,
            source,
            snapshotDate,
            groupCount,
            time.GetElapsedTime(started).TotalMilliseconds);
    }
}
