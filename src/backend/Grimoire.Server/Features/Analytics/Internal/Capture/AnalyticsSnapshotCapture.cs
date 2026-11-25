using System.Data;
using System.Data.Common;
using Grimoire.Server.Features.Analytics.Internal.Persistence;
using Grimoire.Server.Features.Analytics.Internal.Rules;
using Grimoire.Server.Features.Collection.Contracts;
using Grimoire.Server.Features.Operations.Contracts;
using Grimoire.Server.Infrastructure.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using NpgsqlTypes;

namespace Grimoire.Server.Features.Analytics.Internal.Capture;

/// <summary>
/// The one capture behind every capture path. The header is one
/// <c>INSERT … ON CONFLICT … DO UPDATE … RETURNING</c>, so the row keeps its identifier and
/// insertion time and <c>xmax = 0</c> tells an insert from a refresh. The positions are
/// deleted and rewritten with binary <c>COPY</c>, so any collection size fits in one
/// statement. Timestamps are the capture time truncated to whole seconds, written as UTC
/// wall-clock values; decimals keep the scale the collection valuation produced.
/// </summary>
internal sealed class AnalyticsSnapshotCapture(
    IAnalyticsStateProbe probe,
    IDbContextFactory<AnalyticsDbContext> contexts,
    ICollectionReader reader,
    IAnalyticsCaptureFaults faults,
    TimeProvider time,
    ILogger<AnalyticsSnapshotCapture> logger) : IAnalyticsSnapshotCapture
{
    /// <summary>A capture's own time bound, on top of the caller's token.</summary>
    public static readonly TimeSpan TimeBound = TimeSpan.FromSeconds(30);

    /// <summary>The error type a capture reports when the collection reader answered unavailable.</summary>
    private const string CollectionUnavailableErrorType = "CollectionUnavailable";

    private const string UpsertHeaderSql = """
        INSERT INTO public.collection_value_snapshots
            (id, snapshot_date, capture_source, total_value_usd, total_copies, unique_cards, priced_groups,
             missing_finish_groups, missing_price_groups, user_id, inserted_at, updated_at)
        VALUES
            (@id, @snapshot_date, @capture_source, @total_value_usd, @total_copies, @unique_cards, @priced_groups,
             @missing_finish_groups, @missing_price_groups, @user_id, @captured_at, @captured_at)
        ON CONFLICT (user_id, snapshot_date) DO UPDATE SET
            capture_source = excluded.capture_source,
            total_value_usd = excluded.total_value_usd,
            total_copies = excluded.total_copies,
            unique_cards = excluded.unique_cards,
            priced_groups = excluded.priced_groups,
            missing_finish_groups = excluded.missing_finish_groups,
            missing_price_groups = excluded.missing_price_groups,
            updated_at = excluded.updated_at
        RETURNING id, (xmax = 0) AS inserted
        """;

    private const string DeletePositionsSql =
        "DELETE FROM public.collection_value_snapshot_positions WHERE snapshot_id = @snapshot_id";

    private const string CopyPositionsSql = """
        COPY public.collection_value_snapshot_positions
            (id, position_key, game, name, set_code, collector_number, catalog_print_id, finish, condition,
             notes, copy_count, valuation_status, unit_price_usd, estimated_value_usd, snapshot_id, inserted_at)
        FROM STDIN (FORMAT BINARY)
        """;

    private static readonly HashSet<string> WritableSources = new(StringComparer.Ordinal)
    {
        AnalyticsCaptureSources.CollectionCreate,
        AnalyticsCaptureSources.CollectionUpdate,
        AnalyticsCaptureSources.CollectionDelete,
        AnalyticsCaptureSources.AnalyticsPage
    };

    /// <summary>Whether <paramref name="source"/> is a source a capture may write.</summary>
    public static bool IsWritableSource(string? source) => source is not null && WritableSources.Contains(source);

    public async Task<AnalyticsSnapshotCaptureOutcome> CaptureAsync(
        Guid ownerId,
        string source,
        Func<DbTransaction, CancellationToken, Task>? completeJob,
        CancellationToken cancellationToken)
    {
        if (ownerId == Guid.Empty)
        {
            throw new ArgumentException("A capture names its owner.", nameof(ownerId));
        }

        if (!IsWritableSource(source))
        {
            throw new ArgumentException("A capture writes only a known capture source other than system.", nameof(source));
        }

        var started = time.GetTimestamp();
        var snapshotDate = DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);
        using var timeout = new CancellationTokenSource(TimeBound, time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        var token = linked.Token;

        AnalyticsStateResult state;
        try
        {
            state = await probe.ObserveAsync(token);
        }
        catch (OperationCanceledException exception) when (token.IsCancellationRequested)
        {
            return Failed(source, AnalyticsCaptureStages.Cancelled, snapshotDate, 0, exception.GetType().Name, started);
        }

        if (!state.IsAvailable)
        {
            return new AnalyticsSnapshotCaptureOutcome(
                AnalyticsSnapshotCaptureStatus.Unavailable,
                snapshotDate,
                0,
                AnalyticsCaptureStages.AnalyticsUnavailable,
                state.State);
        }

        // Opening the context, connection, and transaction is part of taking the owner lock.
        var stage = AnalyticsCaptureStages.Lock;
        var groupCount = 0;
        bool inserted;
        try
        {
            await using var context = await contexts.CreateDbContextAsync(token);
            context.Database.AutoSavepointsEnabled = false;
            await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, token);
            await AnalyticsLocks.AcquireOwnerAsync(context, ownerId, token);
            await faults.AtAsync(AnalyticsCaptureFaultPoint.AfterLock, ownerId, token);

            // Only now, with the lock held: a capture that takes the lock later never reads an
            // older collection than one that took it earlier.
            stage = AnalyticsCaptureStages.Read;
            if (await reader.ReadAsync(ownerId, token) is not CollectionReadResult.Available available)
            {
                await transaction.RollbackAsync(token);
                return Failed(
                    source,
                    AnalyticsCaptureStages.CollectionUnavailable,
                    snapshotDate,
                    0,
                    CollectionUnavailableErrorType,
                    started);
            }

            groupCount = available.Groups.Count;
            await faults.AtAsync(AnalyticsCaptureFaultPoint.AfterRead, ownerId, token);

            stage = AnalyticsCaptureStages.Write;
            var assembly = AnalyticsCaptureAssemblyProductRule.Assemble(available.Groups);
            var positions = AnalyticsCapturePositions.MergeByKey(assembly.Positions);
            var capturedAt = WholeSeconds(time.GetUtcNow());
            var connection = (NpgsqlConnection)context.Database.GetDbConnection();
            var npgsqlTransaction = (NpgsqlTransaction)transaction.GetDbTransaction();

            Guid snapshotId;
            (snapshotId, inserted) = await UpsertHeaderAsync(
                connection,
                npgsqlTransaction,
                ownerId,
                snapshotDate,
                source,
                assembly.Header,
                capturedAt,
                token);
            await faults.AtAsync(AnalyticsCaptureFaultPoint.AfterHeaderUpsert, ownerId, token);

            await ReplacePositionsAsync(connection, npgsqlTransaction, snapshotId, positions, capturedAt, token);
            await faults.AtAsync(AnalyticsCaptureFaultPoint.AfterPositions, ownerId, token);

            if (completeJob is not null)
            {
                await completeJob(npgsqlTransaction, token);
            }

            await faults.AtAsync(AnalyticsCaptureFaultPoint.BeforeCommit, ownerId, token);
            await transaction.CommitAsync(token);
        }
        catch (JobAttemptLostException)
        {
            // The transaction was disposed, and so rolled back, before this handler runs.
            throw;
        }
        catch (Exception exception) when (token.IsCancellationRequested && exception is not OutOfMemoryException)
        {
            return Failed(source, AnalyticsCaptureStages.Cancelled, snapshotDate, groupCount, exception.GetType().Name, started);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return Failed(source, stage, snapshotDate, groupCount, exception.GetType().Name, started);
        }

        var elapsedMs = time.GetElapsedTime(started).TotalMilliseconds;
        if (inserted)
        {
            DiagnosticEvents.AnalyticsSnapshotCaptured(logger, source, snapshotDate, groupCount, elapsedMs);
        }
        else
        {
            DiagnosticEvents.AnalyticsSnapshotDeduplicated(logger, source, snapshotDate, groupCount, elapsedMs);
        }

        return new AnalyticsSnapshotCaptureOutcome(
            inserted ? AnalyticsSnapshotCaptureStatus.Captured : AnalyticsSnapshotCaptureStatus.Deduplicated,
            snapshotDate,
            groupCount,
            null,
            null);
    }

    private AnalyticsSnapshotCaptureOutcome Failed(
        string source,
        string stage,
        DateOnly snapshotDate,
        int groupCount,
        string errorType,
        long started)
    {
        DiagnosticEvents.AnalyticsSnapshotCaptureFailed(
            logger,
            source,
            stage,
            snapshotDate,
            groupCount,
            errorType,
            time.GetElapsedTime(started).TotalMilliseconds);
        return new AnalyticsSnapshotCaptureOutcome(AnalyticsSnapshotCaptureStatus.Failed, snapshotDate, groupCount, stage, null);
    }

    private static async Task<(Guid Id, bool Inserted)> UpsertHeaderAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid ownerId,
        DateOnly snapshotDate,
        string source,
        AnalyticsSnapshotHeaderValues header,
        DateTime capturedAt,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(UpsertHeaderSql, connection, transaction);
        command.Parameters.Add(new NpgsqlParameter("id", NpgsqlDbType.Uuid) { Value = Guid.NewGuid() });
        command.Parameters.Add(new NpgsqlParameter("snapshot_date", NpgsqlDbType.Date) { Value = snapshotDate });
        command.Parameters.Add(new NpgsqlParameter("capture_source", NpgsqlDbType.Varchar) { Value = source });
        command.Parameters.Add(new NpgsqlParameter("total_value_usd", NpgsqlDbType.Numeric) { Value = header.TotalValueUsd });
        command.Parameters.Add(new NpgsqlParameter("total_copies", NpgsqlDbType.Integer) { Value = header.TotalCopies });
        command.Parameters.Add(new NpgsqlParameter("unique_cards", NpgsqlDbType.Integer) { Value = header.UniqueCards });
        command.Parameters.Add(new NpgsqlParameter("priced_groups", NpgsqlDbType.Integer) { Value = header.PricedGroups });
        command.Parameters.Add(new NpgsqlParameter("missing_finish_groups", NpgsqlDbType.Integer) { Value = header.MissingFinishGroups });
        command.Parameters.Add(new NpgsqlParameter("missing_price_groups", NpgsqlDbType.Integer) { Value = header.MissingPriceGroups });
        command.Parameters.Add(new NpgsqlParameter("user_id", NpgsqlDbType.Uuid) { Value = ownerId });
        command.Parameters.Add(new NpgsqlParameter("captured_at", NpgsqlDbType.Timestamp) { Value = capturedAt });

        await using var result = await command.ExecuteReaderAsync(cancellationToken);
        if (!await result.ReadAsync(cancellationToken))
        {
            throw new InvalidOperationException("The snapshot header upsert returned no row.");
        }

        return (result.GetGuid(0), result.GetBoolean(1));
    }

    private static async Task ReplacePositionsAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid snapshotId,
        IReadOnlyList<AnalyticsPositionValues> positions,
        DateTime capturedAt,
        CancellationToken cancellationToken)
    {
        await using (var delete = new NpgsqlCommand(DeletePositionsSql, connection, transaction))
        {
            delete.Parameters.Add(new NpgsqlParameter("snapshot_id", NpgsqlDbType.Uuid) { Value = snapshotId });
            await delete.ExecuteNonQueryAsync(cancellationToken);
        }

        if (positions.Count == 0)
        {
            return;
        }

        await using var importer = await connection.BeginBinaryImportAsync(CopyPositionsSql, cancellationToken);
        foreach (var position in positions)
        {
            await importer.StartRowAsync(cancellationToken);
            await importer.WriteAsync(Guid.NewGuid(), NpgsqlDbType.Uuid, cancellationToken);
            await importer.WriteAsync(position.PositionKey, NpgsqlDbType.Varchar, cancellationToken);
            await importer.WriteAsync(position.Game, NpgsqlDbType.Varchar, cancellationToken);
            await importer.WriteAsync(position.Name, NpgsqlDbType.Varchar, cancellationToken);
            await WriteTextAsync(importer, position.SetCode, cancellationToken);
            await WriteTextAsync(importer, position.CollectorNumber, cancellationToken);
            await WriteValueAsync(importer, position.CatalogPrintId, NpgsqlDbType.Uuid, cancellationToken);
            await importer.WriteAsync(position.Finish, NpgsqlDbType.Varchar, cancellationToken);
            await importer.WriteAsync(position.Condition, NpgsqlDbType.Varchar, cancellationToken);
            await WriteTextAsync(importer, position.Notes, cancellationToken);
            await importer.WriteAsync(position.CopyCount, NpgsqlDbType.Integer, cancellationToken);
            await importer.WriteAsync(position.ValuationStatus, NpgsqlDbType.Varchar, cancellationToken);
            await WriteValueAsync(importer, position.UnitPriceUsd, NpgsqlDbType.Numeric, cancellationToken);
            await WriteValueAsync(importer, position.EstimatedValueUsd, NpgsqlDbType.Numeric, cancellationToken);
            await importer.WriteAsync(snapshotId, NpgsqlDbType.Uuid, cancellationToken);
            await importer.WriteAsync(capturedAt, NpgsqlDbType.Timestamp, cancellationToken);
        }

        await importer.CompleteAsync(cancellationToken);
    }

    private static Task WriteTextAsync(NpgsqlBinaryImporter importer, string? value, CancellationToken cancellationToken) =>
        value is null
            ? importer.WriteNullAsync(cancellationToken)
            : importer.WriteAsync(value, NpgsqlDbType.Varchar, cancellationToken);

    private static Task WriteValueAsync<T>(
        NpgsqlBinaryImporter importer,
        T? value,
        NpgsqlDbType type,
        CancellationToken cancellationToken)
        where T : struct =>
        value is { } present
            ? importer.WriteAsync(present, type, cancellationToken)
            : importer.WriteNullAsync(cancellationToken);

    /// <summary>The instant as a UTC wall-clock value, truncated to whole seconds.</summary>
    private static DateTime WholeSeconds(DateTimeOffset instant)
    {
        var utc = instant.UtcDateTime;
        return new DateTime(utc.Ticks - (utc.Ticks % TimeSpan.TicksPerSecond), DateTimeKind.Unspecified);
    }
}
