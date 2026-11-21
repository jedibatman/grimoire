using Grimoire.Server.Features.Catalog.Internal.Persistence;
using Npgsql;
using NpgsqlTypes;

namespace Grimoire.Server.Features.Catalog.Internal.Ingestion;

/// <summary>The counts a completed import records.</summary>
internal sealed record CatalogImportCounts(
    int PrintCount,
    int OracleCount,
    int StandardFamilyPrintCount,
    int SetCount,
    int SkippedCount,
    string? WarningSummary);

/// <summary>
/// The <c>catalog_imports</c> writes of the import lifecycle (Phoenix
/// <c>started_import_attrs/5</c>, <c>skipped_import_attrs/5</c>, the completion and failure
/// changesets, and <c>latest_successful_import/2</c>). Every timestamp is a whole UTC second
/// (<see cref="CatalogAuditClock"/>), every write sets <c>updated_at</c>, an insert sets
/// <c>inserted_at</c> to the same instant, and <c>target_job_id</c> links the running job.
/// </summary>
internal static class CatalogImportAudits
{
    private const string LatestSql = """
        SELECT source_kind, selection, download_uri, source_updated_at, size,
               sets_source_uri, sets_updated_at, sets_digest
        FROM public.catalog_imports
        WHERE game = 'mtg' AND provider = 'scryfall' AND dataset_type = 'default_cards'
          AND status = 'completed' AND (@source_kind::text IS NULL OR source_kind = @source_kind)
        ORDER BY finished_at DESC, inserted_at DESC, id DESC
        LIMIT 1
        """;

    /// <summary>
    /// The latest completed import of any kind and the latest completed snapshot, as the
    /// seed and snapshot rules read them.
    /// </summary>
    public static async Task<(CatalogImportProvenance? Any, CatalogImportProvenance? Snapshot)> ReadLatestAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction? transaction,
        CancellationToken cancellationToken)
    {
        var any = await ReadLatestAsync(connection, transaction, sourceKind: null, cancellationToken);
        var snapshot = any is { SourceKind: CatalogImportConstants.SnapshotSourceKind }
            ? any
            : await ReadLatestAsync(connection, transaction, CatalogImportConstants.SnapshotSourceKind, cancellationToken);
        return (any, snapshot);
    }

    /// <summary>Inserts the <c>started</c> audit and returns its id.</summary>
    public static Task<Guid> InsertStartedAsync(
        NpgsqlConnection connection,
        CatalogImportProvenance provenance,
        DateTime startedAt,
        long? jobId,
        CancellationToken cancellationToken)
    {
        return InsertAsync(connection, null, provenance, CatalogAuditStatuses.Started, startedAt, startedAt, jobId, cancellationToken);
    }

    /// <summary>Inserts a <c>skipped</c> audit: <c>finished_at</c> is <c>started_at</c>, and every count is zero.</summary>
    public static Task<Guid> InsertSkippedAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        CatalogImportProvenance provenance,
        DateTime startedAt,
        long? jobId,
        CancellationToken cancellationToken)
    {
        return InsertAsync(connection, transaction, provenance, CatalogAuditStatuses.Skipped, startedAt, startedAt, jobId, cancellationToken);
    }

    /// <summary>Converts this run's <c>started</c> audit to <c>skipped</c>, with the fields a skipped insert writes.</summary>
    public static Task ConvertToSkippedAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid importId,
        DateTime now,
        CancellationToken cancellationToken)
    {
        return ExecuteAsync(
            connection,
            transaction,
            """
            UPDATE public.catalog_imports
            SET status = 'skipped', finished_at = started_at, set_count = 0, oracle_count = 0,
                print_count = 0, standard_family_print_count = 0, card_count = 0,
                skipped_count = 0, warning_summary = NULL, updated_at = @now
            WHERE id = @id
            """,
            command =>
            {
                command.Parameters.Add(new NpgsqlParameter("id", NpgsqlDbType.Uuid) { Value = importId });
                command.Parameters.Add(new NpgsqlParameter("now", NpgsqlDbType.Timestamp) { Value = now });
            },
            cancellationToken);
    }

    /// <summary>Deletes this run's <c>started</c> audit: a seed no-op leaves none.</summary>
    public static Task DeleteAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, Guid importId, CancellationToken cancellationToken)
    {
        return ExecuteAsync(
            connection,
            transaction,
            "DELETE FROM public.catalog_imports WHERE id = @id",
            command => command.Parameters.Add(new NpgsqlParameter("id", NpgsqlDbType.Uuid) { Value = importId }),
            cancellationToken);
    }

    /// <summary>Marks this run's audit <c>completed</c> with its counts.</summary>
    public static Task CompleteAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid importId,
        CatalogImportCounts counts,
        DateTime finishedAt,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(counts);

        return ExecuteAsync(
            connection,
            transaction,
            """
            UPDATE public.catalog_imports
            SET status = 'completed', card_count = @prints, print_count = @prints,
                oracle_count = @oracles, standard_family_print_count = @standard_family,
                set_count = @sets, skipped_count = @skipped, warning_summary = @warning,
                finished_at = @finished, updated_at = @finished
            WHERE id = @id AND status = 'started'
            """,
            command =>
            {
                command.Parameters.Add(new NpgsqlParameter("id", NpgsqlDbType.Uuid) { Value = importId });
                command.Parameters.Add(new NpgsqlParameter("prints", NpgsqlDbType.Integer) { Value = counts.PrintCount });
                command.Parameters.Add(new NpgsqlParameter("oracles", NpgsqlDbType.Integer) { Value = counts.OracleCount });
                command.Parameters.Add(new NpgsqlParameter("standard_family", NpgsqlDbType.Integer) { Value = counts.StandardFamilyPrintCount });
                command.Parameters.Add(new NpgsqlParameter("sets", NpgsqlDbType.Integer) { Value = counts.SetCount });
                command.Parameters.Add(new NpgsqlParameter("skipped", NpgsqlDbType.Integer) { Value = counts.SkippedCount });
                command.Parameters.Add(new NpgsqlParameter("warning", NpgsqlDbType.Text) { Value = (object?)counts.WarningSummary ?? DBNull.Value });
                command.Parameters.Add(new NpgsqlParameter("finished", NpgsqlDbType.Timestamp) { Value = finishedAt });
            },
            cancellationToken,
            expectOneRow: true);
    }

    /// <summary>
    /// Marks this run's audit <c>failed</c> with the bounded error summary, only while it is
    /// still <c>started</c>. It runs on its own connection under its own timeout, so a broken
    /// or cancelled import connection cannot stop it.
    /// </summary>
    public static async Task MarkFailedAsync(
        string connectionString,
        Guid importId,
        string? errorSummary,
        DateTime finishedAt)
    {
        using var timeout = new CancellationTokenSource(CatalogImportTimeouts.Audit);
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(timeout.Token);
        await ExecuteAsync(
            connection,
            null,
            """
            UPDATE public.catalog_imports
            SET status = 'failed', finished_at = @finished, error_summary = @error, updated_at = @finished
            WHERE id = @id AND status = 'started'
            """,
            command =>
            {
                command.Parameters.Add(new NpgsqlParameter("id", NpgsqlDbType.Uuid) { Value = importId });
                command.Parameters.Add(new NpgsqlParameter("error", NpgsqlDbType.Text)
                {
                    Value = (object?)CatalogAuditText.BoundErrorSummary(errorSummary) ?? DBNull.Value
                });
                command.Parameters.Add(new NpgsqlParameter("finished", NpgsqlDbType.Timestamp) { Value = finishedAt });
            },
            timeout.Token);
    }

    private static async Task<CatalogImportProvenance?> ReadLatestAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction? transaction,
        string? sourceKind,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(LatestSql, connection, transaction)
        {
            CommandTimeout = CatalogImportTimeouts.Seconds(CatalogImportTimeouts.Audit)
        };
        command.Parameters.Add(new NpgsqlParameter("source_kind", NpgsqlDbType.Text) { Value = (object?)sourceKind ?? DBNull.Value });
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        return new CatalogImportProvenance(
            reader.GetString(0),
            reader.IsDBNull(1) ? null : reader.GetString(1),
            reader.IsDBNull(2) ? null : reader.GetString(2),
            reader.IsDBNull(3) ? null : AsUtc(reader.GetDateTime(3)),
            reader.IsDBNull(4) ? null : reader.GetInt64(4),
            reader.IsDBNull(5) ? null : reader.GetString(5),
            reader.IsDBNull(6) ? null : AsUtc(reader.GetDateTime(6)),
            reader.IsDBNull(7) ? null : reader.GetString(7));
    }

    private static async Task<Guid> InsertAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction? transaction,
        CatalogImportProvenance provenance,
        string status,
        DateTime startedAt,
        DateTime insertedAt,
        long? jobId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(provenance);

        var id = Guid.NewGuid();
        var skipped = status == CatalogAuditStatuses.Skipped;
        await ExecuteAsync(
            connection,
            transaction,
            """
            INSERT INTO public.catalog_imports (
                id, game, provider, dataset_type, source_kind, selection, download_uri,
                source_updated_at, size, sets_source_uri, sets_updated_at, sets_digest, status,
                started_at, finished_at, set_count, oracle_count, print_count,
                standard_family_print_count, card_count, skipped_count, target_job_id,
                inserted_at, updated_at)
            VALUES (
                @id, 'mtg', 'scryfall', 'default_cards', @source_kind, @selection, @download_uri,
                @source_updated_at, @size, @sets_source_uri, @sets_updated_at, @sets_digest, @status,
                @started_at, @finished_at, @zero, @zero, @zero, @zero, @zero, 0, @job_id,
                @inserted_at, @inserted_at)
            """,
            command =>
            {
                var parameters = command.Parameters;
                parameters.Add(new NpgsqlParameter("id", NpgsqlDbType.Uuid) { Value = id });
                parameters.Add(new NpgsqlParameter("source_kind", NpgsqlDbType.Varchar) { Value = provenance.SourceKind });
                parameters.Add(Nullable("selection", NpgsqlDbType.Varchar, provenance.Selection));
                parameters.Add(Nullable("download_uri", NpgsqlDbType.Varchar, provenance.DownloadUri));
                parameters.Add(Nullable("source_updated_at", NpgsqlDbType.Timestamp, Seconds(provenance.SourceUpdatedAt)));
                parameters.Add(Nullable("size", NpgsqlDbType.Bigint, provenance.Size));
                parameters.Add(Nullable("sets_source_uri", NpgsqlDbType.Varchar, provenance.SetsSourceUri));
                parameters.Add(Nullable("sets_updated_at", NpgsqlDbType.Timestamp, Seconds(provenance.SetsUpdatedAt)));
                parameters.Add(Nullable("sets_digest", NpgsqlDbType.Varchar, provenance.SetsDigest));
                parameters.Add(new NpgsqlParameter("status", NpgsqlDbType.Varchar) { Value = status });
                parameters.Add(new NpgsqlParameter("started_at", NpgsqlDbType.Timestamp) { Value = startedAt });
                parameters.Add(Nullable("finished_at", NpgsqlDbType.Timestamp, skipped ? startedAt : null));
                parameters.Add(Nullable("zero", NpgsqlDbType.Integer, skipped ? 0 : null));
                parameters.Add(Nullable("job_id", NpgsqlDbType.Bigint, jobId));
                parameters.Add(new NpgsqlParameter("inserted_at", NpgsqlDbType.Timestamp) { Value = insertedAt });
            },
            cancellationToken);
        return id;
    }

    private static DateTime? Seconds(DateTimeOffset? instant) =>
        instant is { } value ? CatalogAuditClock.UtcSeconds(value) : null;

    private static DateTimeOffset AsUtc(DateTime value) =>
        new(DateTime.SpecifyKind(value, DateTimeKind.Utc));

    private static NpgsqlParameter Nullable(string name, NpgsqlDbType type, object? value) =>
        new(name, type) { Value = value ?? DBNull.Value };

    private static async Task ExecuteAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction? transaction,
        string sql,
        Action<NpgsqlCommand> bind,
        CancellationToken cancellationToken,
        bool expectOneRow = false)
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction)
        {
            CommandTimeout = CatalogImportTimeouts.Seconds(CatalogImportTimeouts.Audit)
        };
        bind(command);
        var rows = await command.ExecuteNonQueryAsync(cancellationToken);
        if (expectOneRow && rows != 1)
        {
            throw new InvalidOperationException("The import audit is no longer started.");
        }
    }
}
