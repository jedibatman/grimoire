using System.Text.Json;
using Grimoire.Server.Features.Catalog.Internal.Ingestion;
using Grimoire.Server.Features.Catalog.Internal.Persistence;
using Grimoire.Server.Features.Catalog.Internal.Scryfall;
using Grimoire.Server.Infrastructure.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;
using NpgsqlTypes;

namespace Grimoire.Server.Features.Catalog.Internal.Pricing;

/// <summary>A pricing refresh request: Phoenix <c>refresh_mtg_pricing/1</c> options.</summary>
/// <param name="Force">Refresh even when the remote source matches the latest successful refresh.</param>
/// <param name="FromFile">A server-local card file, confined again before it is read.</param>
/// <param name="JobId">The job this refresh runs for, recorded as <c>target_job_id</c>.</param>
internal sealed record CatalogPricingRefreshRequest(bool Force = false, string? FromFile = null, long? JobId = null);

/// <summary>
/// A pricing refresh recorded a <c>failed</c> audit (<see cref="Audit"/>); the job attempt
/// fails with this message, as Phoenix's worker returned <c>{:error, reason}</c>.
/// </summary>
internal sealed class CatalogPricingRefreshException : Exception
{
    public CatalogPricingRefreshException()
    {
    }

    public CatalogPricingRefreshException(string message)
        : base(message)
    {
    }

    public CatalogPricingRefreshException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public CatalogPricingRefreshException(CatalogPricingRefreshRow audit, Exception innerException)
        : base(audit?.ErrorSummary ?? innerException?.Message, innerException)
    {
        Audit = audit;
    }

    public CatalogPricingRefreshRow? Audit { get; }
}

/// <summary>
/// The pricing refresh (design Decision 9), ported from Phoenix <c>refresh_mtg_pricing/1</c>:
/// <list type="number">
/// <item>a catalog that is not ready, or a dataset that cannot be fetched, records a
/// <c>failed</c> audit;</item>
/// <item>an unforced remote refresh whose source matches the latest <c>completed</c> or
/// <c>skipped</c> refresh records a <c>skipped</c> audit;</item>
/// <item>otherwise a <c>started</c> audit, then the source in chunks of
/// <see cref="ChunkSize"/>: each chunk loads only existing prints and updates those whose
/// prices (decimal comparison), finish flags, or merged payload keys (<c>jsonb</c> equality)
/// differ, committing per chunk, then <c>completed</c> with matched, updated, and missing
/// counts, or <c>failed</c> with a bounded error.</item>
/// </list>
/// The run holds the catalog write lock (<see cref="CatalogWriteLockLease"/>) from before it
/// counts the local prints until its last chunk, re-checking it before each chunk, so it never
/// writes while an import finalizes. A cancelled run (timeout or shutdown) writes nothing more
/// and rethrows.
/// </summary>
internal sealed class CatalogPricingRefresher(
    IDbContextFactory<CatalogDbContext> contexts,
    ICatalogObservationProbe observations,
    IScryfallSource scryfall,
    IOptions<CatalogIngestionOptions> options,
    TimeProvider time,
    ILogger<CatalogPricingRefresher> logger)
{
    /// <summary>Phoenix <c>@import_batch_size</c>.</summary>
    public const int ChunkSize = 250;

    /// <summary>The route token of a pricing refusal (event 1563).</summary>
    public const string PricingRoute = "catalog_pricing";

    public const string NotReadyMessage =
        "Catalog pricing refresh requires a completed catalog import before prices can be updated.";

    public const string NoPrintsMessage =
        "Catalog pricing refresh requires imported local prints before prices can be updated.";

    private const string UpdateChangedPrintsSql = """
        UPDATE public.catalog_prints AS p
        SET price_usd = s.price_usd,
            price_usd_foil = s.price_usd_foil,
            price_usd_etched = s.price_usd_etched,
            price_eur = s.price_eur,
            price_eur_foil = s.price_eur_foil,
            price_tix = s.price_tix,
            is_nonfoil_available = s.is_nonfoil_available,
            is_foil_available = s.is_foil_available,
            is_etched_available = s.is_etched_available,
            payload = COALESCE(p.payload, pg_catalog.jsonb_build_object()) || s.patch,
            updated_at = @now
        FROM ROWS FROM (pg_catalog.unnest(@ids), pg_catalog.unnest(@usd), pg_catalog.unnest(@usdFoil), pg_catalog.unnest(@usdEtched),
                       pg_catalog.unnest(@eur), pg_catalog.unnest(@eurFoil), pg_catalog.unnest(@tix), pg_catalog.unnest(@nonfoil),
                       pg_catalog.unnest(@foil), pg_catalog.unnest(@etched), pg_catalog.unnest(@patches))
            AS s(id, price_usd, price_usd_foil, price_usd_etched, price_eur, price_eur_foil, price_tix,
                 is_nonfoil_available, is_foil_available, is_etched_available, patch)
        WHERE p.id = s.id
          AND p.game = 'mtg'
          AND p.provider = 'scryfall'
          AND (p.price_usd IS DISTINCT FROM s.price_usd
               OR p.price_usd_foil IS DISTINCT FROM s.price_usd_foil
               OR p.price_usd_etched IS DISTINCT FROM s.price_usd_etched
               OR p.price_eur IS DISTINCT FROM s.price_eur
               OR p.price_eur_foil IS DISTINCT FROM s.price_eur_foil
               OR p.price_tix IS DISTINCT FROM s.price_tix
               OR p.is_nonfoil_available IS DISTINCT FROM s.is_nonfoil_available
               OR p.is_foil_available IS DISTINCT FROM s.is_foil_available
               OR p.is_etched_available IS DISTINCT FROM s.is_etched_available
               OR EXISTS (
                   SELECT 1
                   FROM pg_catalog.jsonb_each(s.patch) AS k(key, value)
                   WHERE p.payload -> k.key IS DISTINCT FROM k.value))
        RETURNING p.id AS "Value"
        """;

    private readonly ILogger _logger = logger;

    /// <summary>
    /// Runs one refresh and returns its <c>completed</c> or <c>skipped</c> audit, or, when a
    /// stale scan already failed the run's audit, that stored row. A catalog shape that is
    /// absent, incompatible, or unverified throws <see cref="CatalogImportRefusedException"/>
    /// with no audit. Any other outcome records a <c>failed</c> audit and throws
    /// <see cref="CatalogPricingRefreshException"/>.
    /// </summary>
    public async Task<CatalogPricingRefreshRow> RunAsync(CatalogPricingRefreshRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var timer = time.GetTimestamp();
        var startedAt = CatalogAuditClock.UtcSeconds(time);

        var observation = await observations.ObserveAsync(cancellationToken);

        // A shape that is absent, incompatible, or unverified takes no audit row either.
        CatalogImportRefusedException.ThrowUnlessWritable(_logger, PricingRoute, observation);
        if (!observation.GeneralReady)
        {
            var failure = new InvalidOperationException(NotReadyMessage);
            var audit = await InsertFailedAsync(request, null, startedAt, failure, cancellationToken);
            TargetDiagnosticEvents.CatalogPricingRefreshFailed(_logger, request.JobId, audit.Id, "not_ready", nameof(InvalidOperationException), Elapsed(timer));
            throw new CatalogPricingRefreshException(audit, failure);
        }

        PricingDataset dataset;
        try
        {
            dataset = await FetchDatasetAsync(request, cancellationToken);
        }
        catch (Exception exception) when (!IsCancellation(exception, cancellationToken))
        {
            var audit = await InsertFailedAsync(request, null, startedAt, exception, cancellationToken);
            TargetDiagnosticEvents.CatalogPricingRefreshFailed(_logger, request.JobId, audit.Id, "fetch", exception.GetType().Name, Elapsed(timer));
            throw new CatalogPricingRefreshException(audit, exception);
        }

        // As in Phoenix, an unparsable source timestamp fails here, before any audit.
        var sourceUpdatedAt = dataset.SourceUpdatedAt();

        if (request.FromFile is null && !request.Force &&
            IsCurrent(await LatestSuccessfulRefreshAsync(cancellationToken), dataset, sourceUpdatedAt))
        {
            var skipped = NewAudit(request, dataset, sourceUpdatedAt, startedAt, CatalogAuditStatuses.Skipped);
            skipped.FinishedAt = startedAt;
            await InsertAsync(skipped, cancellationToken);
            TargetDiagnosticEvents.CatalogPricingRefreshSkipped(_logger, request.JobId, skipped.Id);
            return skipped;
        }

        var started = NewAudit(request, dataset, sourceUpdatedAt, startedAt, CatalogAuditStatuses.Started);
        await InsertAsync(started, cancellationToken);
        try
        {
            var sourcePath = dataset.LocalPath
                ?? (await scryfall.EnsureBulkFileAsync(dataset.Remote!, cancellationToken)).Path;
            var counts = await RefreshPricesAsync(sourcePath, dataset.LocalPath is not null, cancellationToken);

            var finishedAt = CatalogAuditClock.UtcSeconds(time);
            await using var context = await contexts.CreateDbContextAsync(cancellationToken);
            // Only a started audit is finished here: a stale scan that already failed this
            // run's audit keeps its failed row, and the run reports that row, not a completion.
            var finished = await context.PricingRefreshes
                .Where(refresh => refresh.Id == started.Id && refresh.Status == CatalogAuditStatuses.Started)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(refresh => refresh.Status, CatalogAuditStatuses.Completed)
                        .SetProperty(refresh => refresh.MatchedPrintCount, counts.Matched)
                        .SetProperty(refresh => refresh.UpdatedPrintCount, counts.Updated)
                        .SetProperty(refresh => refresh.MissingPrintCount, counts.Missing)
                        .SetProperty(refresh => refresh.FinishedAt, finishedAt)
                        .SetProperty(refresh => refresh.UpdatedAt, finishedAt),
                    cancellationToken);
            if (finished == 0)
            {
                return await context.PricingRefreshes.AsNoTracking().SingleAsync(refresh => refresh.Id == started.Id, cancellationToken);
            }

            started.Status = CatalogAuditStatuses.Completed;
            started.MatchedPrintCount = counts.Matched;
            started.UpdatedPrintCount = counts.Updated;
            started.MissingPrintCount = counts.Missing;
            started.FinishedAt = finishedAt;
            started.UpdatedAt = finishedAt;
            TargetDiagnosticEvents.CatalogPricingRefreshCompleted(
                _logger, request.JobId, started.Id, counts.Matched, counts.Updated, counts.Missing, Elapsed(timer));
            return started;
        }
        catch (Exception exception) when (!IsCancellation(exception, cancellationToken))
        {
            var finishedAt = CatalogAuditClock.UtcSeconds(time);
            var summary = CatalogAuditText.BoundErrorSummary(exception.Message);
            await using var context = await contexts.CreateDbContextAsync(cancellationToken);
            await context.PricingRefreshes
                .Where(refresh => refresh.Id == started.Id && refresh.Status == CatalogAuditStatuses.Started)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(refresh => refresh.Status, CatalogAuditStatuses.Failed)
                        .SetProperty(refresh => refresh.ErrorSummary, summary)
                        .SetProperty(refresh => refresh.FinishedAt, finishedAt)
                        .SetProperty(refresh => refresh.UpdatedAt, finishedAt),
                    cancellationToken);

            started.Status = CatalogAuditStatuses.Failed;
            started.ErrorSummary = summary;
            started.FinishedAt = finishedAt;
            started.UpdatedAt = finishedAt;
            TargetDiagnosticEvents.CatalogPricingRefreshFailed(_logger, request.JobId, started.Id, "run", exception.GetType().Name, Elapsed(timer));
            throw new CatalogPricingRefreshException(started, exception);
        }
    }

    /// <summary>
    /// <c>refresh_pricing_dataset/1</c> under the write lock: the local print count, then
    /// each chunk's existing prints, the changed ones updated in one statement per chunk. A
    /// print id counts once toward matched and updated across the whole run, however many
    /// chunks repeat it (design Decision 10). A confined local file is confined again
    /// immediately before it opens.
    /// </summary>
    private async Task<PricingCounts> RefreshPricesAsync(string sourcePath, bool confined, CancellationToken cancellationToken)
    {
        await using var lease = await CatalogWriteLockLease.AcquireAsync(contexts, cancellationToken);
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);

        await lease.EnsureHeldAsync(cancellationToken);
        var existingPrintCount = await context.Prints
            .Where(print => print.Game == CatalogAuditValues.Game && print.Provider == CatalogAuditValues.Provider)
            .CountAsync(cancellationToken);
        if (existingPrintCount == 0)
        {
            throw new InvalidOperationException(NoPrintsMessage);
        }

        var now = CatalogAuditClock.UtcSeconds(time);
        var matched = new HashSet<Guid>();
        var updated = new HashSet<Guid>();
        var pending = new List<(Guid Id, JsonElement Element, int Index)>(ChunkSize);

        async ValueTask FlushAsync(CancellationToken token)
        {
            if (pending.Count == 0)
            {
                return;
            }

            await lease.EnsureHeldAsync(token);
            updated.UnionWith(await ApplyChunkAsync(context, pending, matched, now, token));
            pending.Clear();
        }

        await using (var stream = CatalogCardFileReader.OpenFile(confined ? ConfineFromFile(sourcePath) : sourcePath, out var format))
        {
            await CatalogCardFileReader.ReadAsync(
                stream,
                format,
                async (bytes, index, token) =>
                {
                    var element = JsonSerializer.Deserialize<JsonElement>(bytes.Span);
                    if (CatalogPricingPayload.SourceId(element, index) is { } id)
                    {
                        pending.Add((id, element, index));
                    }

                    if (pending.Count >= ChunkSize)
                    {
                        await FlushAsync(token);
                    }
                },
                cancellationToken);
        }

        await FlushAsync(cancellationToken);
        return new PricingCounts(matched.Count, updated.Count, Math.Max(existingPrintCount - matched.Count, 0));
    }

    /// <summary>
    /// One chunk: the existing prints among its ids, and one statement updating those whose
    /// pricing inputs differ, returning their ids. A repeated id keeps its last occurrence.
    /// </summary>
    private static async Task<IReadOnlyList<Guid>> ApplyChunkAsync(
        CatalogDbContext context,
        List<(Guid Id, JsonElement Element, int Index)> chunk,
        HashSet<Guid> matched,
        DateTime now,
        CancellationToken cancellationToken)
    {
        var ids = chunk.Select(static entry => entry.Id).Distinct().ToList();
        var existing = (await context.Prints
                .Where(print =>
                    print.Game == CatalogAuditValues.Game &&
                    print.Provider == CatalogAuditValues.Provider &&
                    ids.Contains(print.Id))
                .Select(print => print.Id)
                .ToListAsync(cancellationToken))
            .ToHashSet();
        if (existing.Count == 0)
        {
            return [];
        }

        var lastOccurrence = new Dictionary<Guid, (JsonElement Element, int Index)>();
        foreach (var (id, element, index) in chunk)
        {
            if (existing.Contains(id))
            {
                lastOccurrence[id] = (element, index);
            }
        }

        var rows = lastOccurrence
            .Select(static entry => (Id: entry.Key, Inputs: CatalogPricingPayload.Read(entry.Value.Element, entry.Value.Index)))
            .ToList();
        matched.UnionWith(lastOccurrence.Keys);

        return await context.Database.SqlQueryRaw<Guid>(
            UpdateChangedPrintsSql,
            [
                Parameter("now", NpgsqlDbType.Timestamp, now),
                Parameter("ids", NpgsqlDbType.Array | NpgsqlDbType.Uuid, rows.Select(static row => row.Id).ToArray()),
                Prices("usd", rows.Select(static row => row.Inputs.PriceUsd)),
                Prices("usdFoil", rows.Select(static row => row.Inputs.PriceUsdFoil)),
                Prices("usdEtched", rows.Select(static row => row.Inputs.PriceUsdEtched)),
                Prices("eur", rows.Select(static row => row.Inputs.PriceEur)),
                Prices("eurFoil", rows.Select(static row => row.Inputs.PriceEurFoil)),
                Prices("tix", rows.Select(static row => row.Inputs.PriceTix)),
                Parameter("nonfoil", NpgsqlDbType.Array | NpgsqlDbType.Boolean, rows.Select(static row => row.Inputs.IsNonfoilAvailable).ToArray()),
                Parameter("foil", NpgsqlDbType.Array | NpgsqlDbType.Boolean, rows.Select(static row => row.Inputs.IsFoilAvailable).ToArray()),
                Parameter("etched", NpgsqlDbType.Array | NpgsqlDbType.Boolean, rows.Select(static row => row.Inputs.IsEtchedAvailable).ToArray()),
                Parameter("patches", NpgsqlDbType.Array | NpgsqlDbType.Jsonb, rows.Select(static row => row.Inputs.PayloadPatch).ToArray())
            ])
            .ToListAsync(cancellationToken);
    }

    private static NpgsqlParameter Prices(string name, IEnumerable<decimal?> values)
    {
        return Parameter(name, NpgsqlDbType.Array | NpgsqlDbType.Numeric, values.ToArray());
    }

    private static NpgsqlParameter Parameter(string name, NpgsqlDbType type, object value)
    {
        return new NpgsqlParameter(name, type) { Value = value };
    }

    /// <summary>
    /// <c>sync_cards_dataset/1</c>: the live <c>default_cards</c> metadata, or the confined local
    /// file's <c>local_file_dataset!/1</c> provenance.
    /// </summary>
    private async Task<PricingDataset> FetchDatasetAsync(CatalogPricingRefreshRequest request, CancellationToken cancellationToken)
    {
        if (request.FromFile is { } requested)
        {
            var path = ConfineFromFile(requested);
            var (uri, updatedAt, size) = CatalogSourcePreparer.LocalFileProvenance(path);
            return new PricingDataset(uri, null, updatedAt, size, null, path);
        }

        var remote = await scryfall.FetchBulkDatasetAsync(CatalogAuditValues.DatasetType, cancellationToken);
        return new PricingDataset(remote.DownloadUri, remote.UpdatedAt, null, remote.Size, remote, null);
    }

    private string ConfineFromFile(string requested)
    {
        var confined = CatalogImportPathConfinement.Confine(options.Value.ImportDirectory, requested);
        return confined.CanonicalPath ?? throw new CatalogSourceRequestException("from_file", confined.Message!);
    }

    /// <summary>
    /// <c>pricing_refresh_current?/2</c>: the same download URI, source timestamp (to the
    /// second), and size as the latest successful or skipped refresh.
    /// </summary>
    private static bool IsCurrent(CatalogPricingRefreshRow? latest, PricingDataset dataset, DateTime? sourceUpdatedAt)
    {
        if (latest is null)
        {
            return false;
        }

        var sameTimestamp = latest.SourceUpdatedAt is { } stored
            ? sourceUpdatedAt == stored
            : dataset.RemoteUpdatedAt is null && dataset.LocalUpdatedAt is null;
        return string.Equals(latest.DownloadUri, dataset.DownloadUri, StringComparison.Ordinal) &&
               sameTimestamp &&
               latest.Size == dataset.Size;
    }

    /// <summary>Phoenix <c>latest_successful_pricing_refresh/1</c>.</summary>
    private async Task<CatalogPricingRefreshRow?> LatestSuccessfulRefreshAsync(CancellationToken cancellationToken)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        return await CatalogPricingAudits.LatestSuccessful(context).FirstOrDefaultAsync(cancellationToken);
    }

    private async Task<CatalogPricingRefreshRow> InsertFailedAsync(
        CatalogPricingRefreshRequest request,
        PricingDataset? dataset,
        DateTime startedAt,
        Exception failure,
        CancellationToken cancellationToken)
    {
        var audit = NewAudit(request, dataset, null, startedAt, CatalogAuditStatuses.Failed);
        audit.FinishedAt = CatalogAuditClock.UtcSeconds(time);
        audit.ErrorSummary = CatalogAuditText.BoundErrorSummary(failure.Message);
        await InsertAsync(audit, cancellationToken);
        return audit;
    }

    private CatalogPricingRefreshRow NewAudit(
        CatalogPricingRefreshRequest request,
        PricingDataset? dataset,
        DateTime? sourceUpdatedAt,
        DateTime startedAt,
        string status)
    {
        var now = CatalogAuditClock.UtcSeconds(time);
        return new CatalogPricingRefreshRow
        {
            Id = Guid.NewGuid(),
            Game = CatalogAuditValues.Game,
            Provider = CatalogAuditValues.Provider,
            DatasetType = CatalogAuditValues.DatasetType,
            DownloadUri = dataset?.DownloadUri,
            SourceUpdatedAt = sourceUpdatedAt,
            Size = dataset?.Size,
            Status = status,
            StartedAt = startedAt,
            InsertedAt = now,
            UpdatedAt = now,
            TargetJobId = request.JobId
        };
    }

    private async Task InsertAsync(CatalogPricingRefreshRow audit, CancellationToken cancellationToken)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        context.PricingRefreshes.Add(audit);
        await context.SaveChangesAsync(cancellationToken);
    }

    private double Elapsed(long timer) => time.GetElapsedTime(timer).TotalMilliseconds;

    private static bool IsCancellation(Exception exception, CancellationToken cancellationToken) =>
        exception is OperationCanceledException && cancellationToken.IsCancellationRequested;

    /// <summary>The source a refresh reads: live metadata or a confined local file.</summary>
    private sealed record PricingDataset(
        string? DownloadUri,
        string? RemoteUpdatedAt,
        DateTimeOffset? LocalUpdatedAt,
        long? Size,
        ScryfallBulkDataset? Remote,
        string? LocalPath)
    {
        /// <summary>Phoenix <c>parse_datetime/1</c> of <c>updated_at</c>, as a column value.</summary>
        public DateTime? SourceUpdatedAt()
        {
            var parsed = LocalUpdatedAt ?? ElixirDateTime.ParseTruncated(RemoteUpdatedAt);
            return parsed is { } value ? CatalogAuditClock.UtcSeconds(value) : null;
        }
    }

    private sealed record PricingCounts(int Matched, int Updated, int Missing);
}

/// <summary>The pricing audit queries Phoenix's catalog context exposes.</summary>
internal static class CatalogPricingAudits
{
    /// <summary>
    /// Phoenix <c>latest_successful_pricing_refresh/1</c>: <c>completed</c> or <c>skipped</c>,
    /// by <c>finished_at DESC</c> (NULLs first, as PostgreSQL sorts them) then
    /// <c>inserted_at DESC</c>, with the id as a deterministic tiebreaker.
    /// </summary>
    public static IQueryable<CatalogPricingRefreshRow> LatestSuccessful(CatalogDbContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        return Mtg(context)
            .Where(refresh => refresh.Status == CatalogAuditStatuses.Completed || refresh.Status == CatalogAuditStatuses.Skipped)
            .OrderByDescending(refresh => refresh.FinishedAt == null)
            .ThenByDescending(refresh => refresh.FinishedAt)
            .ThenByDescending(refresh => refresh.InsertedAt)
            .ThenByDescending(refresh => refresh.Id);
    }

    /// <summary>Phoenix <c>latest_pricing_refresh/1</c>: any status, by <c>started_at DESC</c> then <c>inserted_at DESC</c>.</summary>
    public static IQueryable<CatalogPricingRefreshRow> Latest(CatalogDbContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        return Mtg(context)
            .OrderByDescending(refresh => refresh.StartedAt)
            .ThenByDescending(refresh => refresh.InsertedAt)
            .ThenByDescending(refresh => refresh.Id);
    }

    private static IQueryable<CatalogPricingRefreshRow> Mtg(CatalogDbContext context) =>
        context.PricingRefreshes.AsNoTracking().Where(refresh =>
            refresh.Game == CatalogAuditValues.Game &&
            refresh.Provider == CatalogAuditValues.Provider &&
            refresh.DatasetType == CatalogAuditValues.DatasetType);
}
