using System.Buffers;
using System.Data;
using System.Data.Common;
using Grimoire.Server.Features.Collection.Internal.Persistence;
using Grimoire.Server.Infrastructure.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Grimoire.Server.Features.Collection.Internal.Portability;

/// <summary>
/// Where an export is written: the response the pipeline starts with the format's headers, writes
/// and flushes, or aborts after a failure once the headers are sent.
/// </summary>
internal interface ICollectionExportResponse
{
    Stream Body { get; }

    /// <summary>Sends the status and headers; nothing is sent before this.</summary>
    Task StartAsync(string mediaType, string fileName, CancellationToken cancellationToken);

    /// <summary>Ends the response without completing it, so the client sees a failed download.</summary>
    void Abort();
}

/// <summary>Export and summary for every export format (design Decisions 11 and 14).</summary>
internal interface ICollectionExportPipeline
{
    /// <summary>
    /// Streams <paramref name="ownerId"/>'s collection in <paramref name="provider"/>'s format
    /// to <paramref name="response"/>. A failure before the headers propagates; a failure after
    /// them aborts the response and logs <c>1751</c>.
    /// </summary>
    Task ExportAsync(
        ICollectionExportProvider provider,
        Guid ownerId,
        string transport,
        ICollectionExportResponse response,
        CancellationToken cancellationToken);

    Task<CollectionExportSummary> SummarizeAsync(ICollectionExportProvider provider, Guid ownerId, CancellationToken cancellationToken);
}

/// <summary>
/// The export pipeline (design Decision 11). It reads in one read-only <c>REPEATABLE READ</c>
/// transaction; <c>exported_at</c> is the clock at the transaction's start, truncated to whole
/// seconds. It sends the headers, then writes the provider's header, items, and trailer,
/// flushing every <see cref="ICollectionExportProvider.ItemsPerFlush"/> items and at the end.
/// Each flush has a 60-second timeout over the request's abort token. Any failure after the
/// headers rolls the transaction back, returns the connection to the pool, aborts the
/// response, and logs <c>1751</c> with reason <c>write_timeout</c>, <c>client_disconnected</c>,
/// or <c>database</c>; a whole file logs <c>1750</c>. The owner's export counts as running in
/// <see cref="CollectionExportActivity"/> from before the transaction begins until the method
/// returns, however it ends (Decision 21).
/// </summary>
internal sealed class CollectionExportPipeline(
    IDbContextFactory<CollectionDbContext> contexts,
    CollectionExportActivity activity,
    TimeProvider time,
    ILogger<CollectionExportPipeline> logger) : ICollectionExportPipeline
{
    /// <summary>How long one flush to the response may take before the export aborts.</summary>
    public static readonly TimeSpan FlushTimeout = TimeSpan.FromSeconds(60);

    private const string DatabaseReason = "database";
    private const string WriteTimeoutReason = "write_timeout";
    private const string ClientDisconnectedReason = "client_disconnected";

    public async Task ExportAsync(
        ICollectionExportProvider provider,
        Guid ownerId,
        string transport,
        ICollectionExportResponse response,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(response);

        // Registered before the snapshot is taken, so a change the snapshot does not hold is
        // answered while the export counts as running; released on every way out.
        using var running = activity.Begin(ownerId);
        var started = time.GetTimestamp();
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await BeginSnapshotAsync(context, cancellationToken);
        var exportedAt = WholeSeconds(time.GetUtcNow().UtcDateTime);
        await response.StartAsync(provider.MediaType, provider.FileName(exportedAt), cancellationToken);

        var flushedCopies = 0;
        var timedOut = false;
        try
        {
            await using var reader = await provider.OpenAsync(
                new CollectionExportInput(ownerId, exportedAt),
                context,
                transaction.GetDbTransaction(),
                cancellationToken);
            var buffer = new ArrayBufferWriter<byte>();
            reader.WriteHeader(buffer);
            var items = 0;
            while (await reader.WriteNextAsync(buffer, cancellationToken))
            {
                if (++items % provider.ItemsPerFlush == 0)
                {
                    await FlushAsync(response.Body, buffer);
                    flushedCopies = reader.CopiesWritten;
                }
            }

            reader.WriteTrailer(buffer);
            await FlushAsync(response.Body, buffer);
            flushedCopies = reader.CopiesWritten;
            DiagnosticEvents.CollectionExported(
                logger,
                provider.FormatId,
                transport,
                reader.CopiesWritten,
                reader.CopiesLeftOut,
                time.GetElapsedTime(started).TotalMilliseconds);
        }
        catch (Exception exception)
        {
            // The read transaction rolls back and the connection returns to the pool as the
            // reader, transaction, and context are disposed on the way out.
            var reason = cancellationToken.IsCancellationRequested
                ? ClientDisconnectedReason
                : exception switch
                {
                    OperationCanceledException when timedOut => WriteTimeoutReason,
                    OperationCanceledException or IOException => ClientDisconnectedReason,
                    _ => DatabaseReason
                };
            response.Abort();
            DiagnosticEvents.CollectionExportAborted(
                logger,
                provider.FormatId,
                transport,
                reason,
                flushedCopies,
                time.GetElapsedTime(started).TotalMilliseconds);

            // A failure that is neither the database's nor the client's is a defect: the
            // response is already aborted, and the host logs the exception.
            if (exception is not (DbException or IOException or OperationCanceledException))
            {
                throw;
            }
        }

        // Writes and flushes the buffered bytes within the flush timeout, marking a flush that
        // ran out of time so the catch can tell it from a client abort.
        async Task FlushAsync(Stream body, ArrayBufferWriter<byte> buffer)
        {
            using var timeout = new CancellationTokenSource(FlushTimeout, time);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token, cancellationToken);
            try
            {
                await body.WriteAsync(buffer.WrittenMemory, linked.Token);
                await body.FlushAsync(linked.Token);
            }
            catch (OperationCanceledException) when (timeout.IsCancellationRequested)
            {
                timedOut = true;
                throw;
            }

            buffer.Clear();
        }
    }

    public async Task<CollectionExportSummary> SummarizeAsync(
        ICollectionExportProvider provider,
        Guid ownerId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(provider);

        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await BeginSnapshotAsync(context, cancellationToken);
        return await provider.SummarizeAsync(ownerId, context, transaction.GetDbTransaction(), cancellationToken);
    }

    private static async Task<IDbContextTransaction> BeginSnapshotAsync(CollectionDbContext context, CancellationToken cancellationToken)
    {
        var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        try
        {
            await context.Database.ExecuteSqlRawAsync("SET TRANSACTION READ ONLY", cancellationToken);
            return transaction;
        }
        catch
        {
            await transaction.DisposeAsync();
            throw;
        }
    }

    private static DateTime WholeSeconds(DateTime utc) =>
        new(utc.Ticks - (utc.Ticks % TimeSpan.TicksPerSecond), DateTimeKind.Utc);
}
