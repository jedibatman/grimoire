using System.Data;
using System.Data.Common;
using System.Diagnostics;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.Persistence;
using Grimoire.Server.Infrastructure.Diagnostics;
using Grimoire.Server.Infrastructure.Persistence;
using Npgsql;
using NpgsqlTypes;

namespace Grimoire.Server.Features.Catalog.Internal.Ingestion;

/// <summary>Who runs an import and how its finalize ends.</summary>
/// <param name="Route">The diagnostic route: <see cref="CatalogImportService.JobRoute"/> or <see cref="CatalogImportService.BootstrapRoute"/>.</param>
/// <param name="JobId">The running job, linked as the audit's <c>target_job_id</c>; <see langword="null"/> for bootstrap.</param>
/// <param name="CompleteJob">
/// The job's guarded completion, called on the final import transaction after the catalog
/// rows and the audit row (design Decision 6); <see langword="null"/> for bootstrap.
/// </param>
/// <param name="LockMaxWait">The longest wait for the catalog write lock; <see langword="null"/> waits as long as the token allows.</param>
internal sealed record CatalogImportRun(
    string Route,
    long? JobId = null,
    Func<DbTransaction, CancellationToken, Task>? CompleteJob = null,
    TimeSpan? LockMaxWait = null);

internal enum CatalogImportOutcome
{
    /// <summary>The catalog rows were replaced and the audit completed.</summary>
    Completed,

    /// <summary>The source was unchanged: a <c>skipped</c> audit.</summary>
    Skipped,

    /// <summary>The seed was current: no audit remains.</summary>
    NoOp
}

internal sealed record CatalogImportResult(CatalogImportOutcome Outcome, Guid? ImportId, CatalogImportCounts? Counts);

/// <summary>
/// The catalog cannot take writes now (absent, incompatible, or the gate is closed). Imports,
/// pricing refreshes, and signal evaluations all refuse through
/// <see cref="ThrowUnlessWritable"/>, so none reaches the six tables until <c>migrate</c>
/// stamps the current shape version.
/// </summary>
internal sealed class CatalogImportRefusedException : Exception
{
    /// <summary>Logs event 1563 and throws unless the catalog is <c>available</c> or <c>not_ready</c>.</summary>
    public static void ThrowUnlessWritable(ILogger logger, string route, CatalogObservation observation)
    {
        ArgumentNullException.ThrowIfNull(observation);
        if (observation.State.State is CatalogState.Available or CatalogState.NotReady)
        {
            return;
        }

        TargetDiagnosticEvents.CatalogImportRefused(logger, route, observation.State.State.ToString(), observation.State.Reason);
        throw new CatalogImportRefusedException($"The catalog cannot take writes: {observation.State.Reason}.");
    }

    public CatalogImportRefusedException()
    {
    }

    public CatalogImportRefusedException(string message)
        : base(message)
    {
    }

    public CatalogImportRefusedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// The database half of the import engine (migrate-catalog-ingestion-operations design
/// Decision 7), ported from Phoenix <c>sync_mtg/1</c>, <c>bootstrap_mtg/1</c>, and
/// <c>import_dataset/3</c>:
/// <list type="number">
/// <item>Prepare the source outside any transaction and apply the no-op and skip rules.</item>
/// <item>Insert the <c>started</c> audit, materialize the card file, and load the sets.</item>
/// <item>Stream the card file once, binary-copying each print into session staging.</item>
/// <item>Finalize in one READ COMMITTED transaction: take the catalog write lock, apply the
/// rules again, upsert sets, Oracle concepts, and prints, delete stale rows, complete the
/// audit, and complete the job.</item>
/// </list>
/// A set, stream, or finalize failure marks the audit <c>failed</c> with a bounded summary;
/// a download failure or a cancellation leaves it <c>started</c>, as Phoenix does.
/// </summary>
internal sealed class CatalogImportService(
    TargetPlatformConnection platform,
    CatalogSourcePreparer preparer,
    ICatalogObservationProbe probe,
    ICatalogReadinessInvalidation readiness,
    TimeProvider timeProvider,
    ILogger<CatalogImportService> logger)
{
    public const string JobRoute = "catalog_import";
    public const string BootstrapRoute = "catalog_bootstrap";

    private const string PreLock = "pre_lock";
    private const string UnderLock = "under_lock";

    public async Task<CatalogImportResult> RunAsync(CatalogSourceRequest request, CatalogImportRun run, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(run);

        await EnsureWritableAsync(run, cancellationToken);

        var startedAt = CatalogAuditClock.UtcSeconds(timeProvider);
        var source = await preparer.PrepareAsync(request, cancellationToken);

        await using var connection = new NpgsqlConnection(platform.ConnectionString);
        await connection.OpenAsync(cancellationToken);

        var decision = await DecideAsync(connection, null, source, cancellationToken);
        if (decision == CatalogImportDecision.SeedNoOp)
        {
            TargetDiagnosticEvents.CatalogImportNoOp(logger, run.Route, PreLock, run.JobId);
            return new CatalogImportResult(CatalogImportOutcome.NoOp, null, null);
        }

        if (decision == CatalogImportDecision.SkipUnchangedSource)
        {
            return await SkipAsync(connection, source, startedAt, run, cancellationToken);
        }

        if (request.IsSeed)
        {
            // bootstrap_mtg/1 stamps started_at after its no-op check.
            startedAt = CatalogAuditClock.UtcSeconds(timeProvider);
        }

        var importId = await CatalogImportAudits.InsertStartedAsync(connection, source.Provenance, startedAt, run.JobId, cancellationToken);
        TargetDiagnosticEvents.CatalogImportStarted(logger, run.Route, source.Provenance.SourceKind, importId, run.JobId);

        // A download failure leaves the started audit unfinished, as ensure_bulk_file!/1 does.
        var cardFile = await preparer.MaterializeCardFileAsync(source, cancellationToken);

        var phase = "sets";
        try
        {
            var sets = await CatalogSourcePreparer.LoadSetsAsync(source, cancellationToken);
            phase = "stream";
            await CatalogImportStaging.CreateAsync(connection, cancellationToken);
            try
            {
                var stream = await StreamAsync(connection, source, cardFile, sets, cancellationToken);
                phase = "finalize";
                return await FinalizeAsync(connection, source, importId, sets, stream, cardFile, run, cancellationToken);
            }
            finally
            {
                await DropStagingAsync(connection);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Shutdown or the attempt timeout: the audit stays started, as Phoenix leaves it.
            throw;
        }
        catch (Exception exception)
        {
            if (exception is CatalogWriteLockTimeoutException timeout)
            {
                TargetDiagnosticEvents.CatalogWriteLockWaitExpired(logger, run.Route, (timeout.MaxWait ?? TimeSpan.Zero).TotalSeconds);
            }

            TargetDiagnosticEvents.CatalogImportFailed(logger, run.Route, phase, exception.GetType().Name, importId, run.JobId);
            try
            {
                await CatalogImportAudits.MarkFailedAsync(platform.ConnectionString, importId, exception.Message, CatalogAuditClock.UtcSeconds(timeProvider));
            }
            catch (Exception markFailure) when (markFailure is NpgsqlException or OperationCanceledException or InvalidOperationException)
            {
                // The import's own failure is the one to report; the audit stays started.
                TargetDiagnosticEvents.CatalogImportFailed(logger, run.Route, "mark_failed", markFailure.GetType().Name, importId, run.JobId);
            }

            throw;
        }
    }

    /// <summary>
    /// Refuses unless the catalog shape is adopted and writable. Raw import SQL bypasses the
    /// gate-aware EF interceptor, so the import checks the gate and the shape itself.
    /// </summary>
    private async Task EnsureWritableAsync(CatalogImportRun run, CancellationToken cancellationToken) =>
        CatalogImportRefusedException.ThrowUnlessWritable(logger, run.Route, await probe.ObserveAsync(cancellationToken));

    private static async Task<CatalogImportDecision> DecideAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction? transaction,
        CatalogPreparedSource source,
        CancellationToken cancellationToken)
    {
        var (latest, latestSnapshot) = await CatalogImportAudits.ReadLatestAsync(connection, transaction, cancellationToken);
        return CatalogImportDecisionRule.Decide(new CatalogImportDecisionInput(source.Request, source.Provenance, latest, latestSnapshot));
    }

    private async Task<CatalogImportResult> SkipAsync(
        NpgsqlConnection connection,
        CatalogPreparedSource source,
        DateTime startedAt,
        CatalogImportRun run,
        CancellationToken cancellationToken)
    {
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        var importId = await CatalogImportAudits.InsertSkippedAsync(connection, transaction, source.Provenance, startedAt, run.JobId, cancellationToken);
        if (run.CompleteJob is { } complete)
        {
            await complete(transaction, cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        TargetDiagnosticEvents.CatalogImportSkipped(logger, run.Route, PreLock, importId, run.JobId);
        return new CatalogImportResult(CatalogImportOutcome.Skipped, importId, null);
    }

    private async Task<CatalogStreamResult> StreamAsync(
        NpgsqlConnection connection,
        CatalogPreparedSource source,
        string cardFile,
        CatalogResolvedSets sets,
        CancellationToken cancellationToken)
    {
        CatalogStreamResult result;
        await using (var cards = preparer.OpenCardFile(source, cardFile, out var format))
        await using (var sink = await CatalogImportStaging.BeginPrintsAsync(connection, cancellationToken))
        {
            result = await CatalogCardStreamProcessor.ProcessAsync(cards, format, sets, sink, logger, cancellationToken);
            await sink.CompleteAsync(cancellationToken);
        }

        await CatalogImportStaging.DeduplicatePrintsAsync(connection, result.DuplicateCount > 0, cancellationToken);
        return result;
    }

    private async Task<CatalogImportResult> FinalizeAsync(
        NpgsqlConnection connection,
        CatalogPreparedSource source,
        Guid importId,
        CatalogResolvedSets sets,
        CatalogStreamResult stream,
        string cardFile,
        CatalogImportRun run,
        CancellationToken cancellationToken)
    {
        var started = Stopwatch.GetTimestamp();
        var today = DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime);
        var plan = CatalogFinalizePlanner.Plan(stream.Prints, today);
        await CatalogImportStaging.WritePlanAsync(connection, stream.Prints, plan, sets, cancellationToken);

        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        var waitStarted = Stopwatch.GetTimestamp();
        if (run.LockMaxWait is { } maxWait)
        {
            await CatalogWriteLock.AcquireAsync(transaction, maxWait, cancellationToken);
        }
        else
        {
            await CatalogWriteLock.AcquireAsync(transaction, cancellationToken);
        }

        TargetDiagnosticEvents.CatalogWriteLockAcquired(logger, run.Route, Stopwatch.GetElapsedTime(waitStarted).TotalMilliseconds);

        // Another writer may have completed an import while this one streamed.
        switch (await DecideAsync(connection, transaction, source, cancellationToken))
        {
            case CatalogImportDecision.SeedNoOp:
                await CatalogImportAudits.DeleteAsync(connection, transaction, importId, cancellationToken);
                await CompleteJobAndCommitAsync(transaction, run, cancellationToken);
                TargetDiagnosticEvents.CatalogImportNoOp(logger, run.Route, UnderLock, run.JobId);
                return new CatalogImportResult(CatalogImportOutcome.NoOp, null, null);

            case CatalogImportDecision.SkipUnchangedSource:
                await CatalogImportAudits.ConvertToSkippedAsync(connection, transaction, importId, CatalogAuditClock.UtcSeconds(timeProvider), cancellationToken);
                await CompleteJobAndCommitAsync(transaction, run, cancellationToken);
                TargetDiagnosticEvents.CatalogImportSkipped(logger, run.Route, UnderLock, importId, run.JobId);
                return new CatalogImportResult(CatalogImportOutcome.Skipped, importId, null);
        }

        var now = CatalogAuditClock.UtcSeconds(timeProvider);
        await ExecuteAsync(connection, transaction, UpsertSetsSql, importId, now, cancellationToken);
        await ExecuteAsync(connection, transaction, UpsertOraclesSql, importId, now, cancellationToken);
        await ExecuteAsync(connection, transaction, UpsertPrintsSql, importId, now, cancellationToken);
        await ExecuteAsync(connection, transaction, DeleteStaleSql, importId, now, cancellationToken);

        var counts = new CatalogImportCounts(
            plan.PrintCount,
            plan.OracleCount,
            plan.StandardFamilyPrintCount,
            sets.Count,
            stream.SkippedCount,
            stream.WarningSummary);
        await CatalogImportAudits.CompleteAsync(connection, transaction, importId, counts, CatalogAuditClock.UtcSeconds(timeProvider), cancellationToken);
        await CompleteJobAndCommitAsync(transaction, run, cancellationToken);

        readiness.Invalidate();
        TargetDiagnosticEvents.CatalogImportCompleted(
            logger,
            run.Route,
            importId,
            run.JobId,
            counts.PrintCount,
            counts.OracleCount,
            counts.SetCount,
            counts.SkippedCount,
            Path.GetFileName(cardFile),
            Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        return new CatalogImportResult(CatalogImportOutcome.Completed, importId, counts);
    }

    /// <summary>Discards staging without masking the outcome; a closed session has none left.</summary>
    private async Task DropStagingAsync(NpgsqlConnection connection)
    {
        if (connection.State != ConnectionState.Open)
        {
            return;
        }

        try
        {
            await CatalogImportStaging.DropAsync(connection);
        }
        catch (Exception exception) when (exception is NpgsqlException or InvalidOperationException)
        {
            TargetDiagnosticEvents.CatalogImportFailed(logger, "catalog_import_staging", "drop", exception.GetType().Name, null, null);
        }
    }

    private static async Task CompleteJobAndCommitAsync(NpgsqlTransaction transaction, CatalogImportRun run, CancellationToken cancellationToken)
    {
        if (run.CompleteJob is { } complete)
        {
            await complete(transaction, cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    private static async Task ExecuteAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string sql,
        Guid importId,
        DateTime now,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction)
        {
            CommandTimeout = CatalogImportTimeouts.Seconds(CatalogImportTimeouts.Bulk)
        };
        command.Parameters.Add(new NpgsqlParameter("import_id", NpgsqlDbType.Uuid) { Value = importId });
        command.Parameters.Add(new NpgsqlParameter("now", NpgsqlDbType.Timestamp) { Value = now });
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    // upsert_set_rows/1: every column but code and inserted_at is replaced.
    private const string UpsertSetsSql = $"""
        INSERT INTO public.catalog_sets ({CatalogImportStaging.SetColumns}, catalog_import_id, inserted_at, updated_at)
        SELECT {CatalogImportStaging.SetColumns}, @import_id, @now, @now
        FROM {CatalogImportStaging.Sets}
        ON CONFLICT (code) DO UPDATE SET
            scryfall_id = EXCLUDED.scryfall_id,
            name = EXCLUDED.name,
            set_type = EXCLUDED.set_type,
            released_at = EXCLUDED.released_at,
            parent_set_code = EXCLUDED.parent_set_code,
            icon_svg_uri = EXCLUDED.icon_svg_uri,
            search_uri = EXCLUDED.search_uri,
            card_count = EXCLUDED.card_count,
            digital = EXCLUDED.digital,
            standard_release_root_code = EXCLUDED.standard_release_root_code,
            is_mainline_standard_release = EXCLUDED.is_mainline_standard_release,
            is_standard_release_member = EXCLUDED.is_standard_release_member,
            catalog_import_id = EXCLUDED.catalog_import_id,
            updated_at = EXCLUDED.updated_at
        """;

    // oracle_row/3 after finalize_oracle_builders/2: the name, face names, search text, and
    // payload come from the featured print. upsert_oracle_rows/1 keeps inserted_at.
    private const string UpsertOraclesSql = $"""
        INSERT INTO public.catalog_oracle_cards (
            id, game, provider, name, face_names, search_text, featured_print_id, print_count,
            standard_family_print_count, payload, catalog_import_id, inserted_at, updated_at)
        SELECT o.id, 'mtg', 'scryfall', p.name, p.face_names, p.search_text, o.featured_print_id,
               o.print_count, o.standard_family_print_count, p.payload, @import_id, @now, @now
        FROM {CatalogImportStaging.Oracles} AS o
        JOIN {CatalogImportStaging.Prints} AS p ON p.id = o.featured_print_id
        ON CONFLICT (id) DO UPDATE SET
            game = EXCLUDED.game,
            provider = EXCLUDED.provider,
            name = EXCLUDED.name,
            face_names = EXCLUDED.face_names,
            search_text = EXCLUDED.search_text,
            featured_print_id = EXCLUDED.featured_print_id,
            print_count = EXCLUDED.print_count,
            standard_family_print_count = EXCLUDED.standard_family_print_count,
            payload = EXCLUDED.payload,
            catalog_import_id = EXCLUDED.catalog_import_id,
            updated_at = EXCLUDED.updated_at
        """;

    // upsert_print_rows/1 with the normalized variation roots of
    // normalize_import_variation_roots/1; inserted_at is kept on conflict.
    private const string UpsertPrintsSql = $"""
        INSERT INTO public.catalog_prints (
            id, oracle_card_id, game, provider, name, face_names, set_code, set_name,
            collector_number, released_at, set_type, layout, rarity, price_usd, price_usd_foil,
            price_usd_etched, price_eur, price_eur_foil, price_tix, is_nonfoil_available,
            is_foil_available, is_etched_available, scryfall_uri, image_uri, search_text,
            parent_set_code, icon_svg_uri, standard_release_root_code, is_standard_family_print,
            is_variation, variation_of_print_id, variation_root_print_id, payload,
            catalog_import_id, inserted_at, updated_at)
        SELECT p.id, p.oracle_card_id, p.game, p.provider, p.name, p.face_names, p.set_code,
               p.set_name, p.collector_number, p.released_at, p.set_type, p.layout, p.rarity,
               p.price_usd, p.price_usd_foil, p.price_usd_etched, p.price_eur, p.price_eur_foil,
               p.price_tix, p.is_nonfoil_available, p.is_foil_available, p.is_etched_available,
               p.scryfall_uri, p.image_uri, p.search_text, p.parent_set_code, p.icon_svg_uri,
               p.standard_release_root_code, p.is_standard_family_print, p.is_variation,
               p.variation_of_print_id, COALESCE(r.root_id, p.variation_root_print_id), p.payload,
               @import_id, @now, @now
        FROM {CatalogImportStaging.Prints} AS p
        LEFT JOIN {CatalogImportStaging.Roots} AS r ON r.id = p.id
        ON CONFLICT (id) DO UPDATE SET
            oracle_card_id = EXCLUDED.oracle_card_id,
            game = EXCLUDED.game,
            provider = EXCLUDED.provider,
            name = EXCLUDED.name,
            face_names = EXCLUDED.face_names,
            set_code = EXCLUDED.set_code,
            set_name = EXCLUDED.set_name,
            collector_number = EXCLUDED.collector_number,
            released_at = EXCLUDED.released_at,
            set_type = EXCLUDED.set_type,
            layout = EXCLUDED.layout,
            rarity = EXCLUDED.rarity,
            price_usd = EXCLUDED.price_usd,
            price_usd_foil = EXCLUDED.price_usd_foil,
            price_usd_etched = EXCLUDED.price_usd_etched,
            price_eur = EXCLUDED.price_eur,
            price_eur_foil = EXCLUDED.price_eur_foil,
            price_tix = EXCLUDED.price_tix,
            is_nonfoil_available = EXCLUDED.is_nonfoil_available,
            is_foil_available = EXCLUDED.is_foil_available,
            is_etched_available = EXCLUDED.is_etched_available,
            scryfall_uri = EXCLUDED.scryfall_uri,
            image_uri = EXCLUDED.image_uri,
            search_text = EXCLUDED.search_text,
            parent_set_code = EXCLUDED.parent_set_code,
            icon_svg_uri = EXCLUDED.icon_svg_uri,
            standard_release_root_code = EXCLUDED.standard_release_root_code,
            is_standard_family_print = EXCLUDED.is_standard_family_print,
            is_variation = EXCLUDED.is_variation,
            variation_of_print_id = EXCLUDED.variation_of_print_id,
            variation_root_print_id = EXCLUDED.variation_root_print_id,
            payload = EXCLUDED.payload,
            catalog_import_id = EXCLUDED.catalog_import_id,
            updated_at = EXCLUDED.updated_at
        """;

    // delete_stale_catalog_rows/1: prints, then Oracle concepts, then sets.
    private const string DeleteStaleSql = """
        DELETE FROM public.catalog_prints
        WHERE game = 'mtg' AND provider = 'scryfall'
          AND (catalog_import_id IS NULL OR catalog_import_id <> @import_id);
        DELETE FROM public.catalog_oracle_cards
        WHERE game = 'mtg' AND provider = 'scryfall'
          AND (catalog_import_id IS NULL OR catalog_import_id <> @import_id);
        DELETE FROM public.catalog_sets
        WHERE catalog_import_id IS NULL OR catalog_import_id <> @import_id;
        """;
}
