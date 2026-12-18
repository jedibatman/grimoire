using Grimoire.Server.Features.Collection.Internal.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;

namespace Grimoire.Server.Features.Collection.Internal.Backup;

/// <summary>
/// The backup's statements on <c>public.cards</c>, each run through
/// <see cref="CollectionDbContext"/>, so its gate-aware interceptor sees each: the owner's copy
/// read, and the apply's set-based delete, update, and insert in batches of
/// <see cref="BatchSize"/>. Every read, update, and delete is filtered on
/// <c>user_id = @owner</c>, and every insert writes <c>@owner</c>; whether another owner holds
/// an id is learned only from the insert's conflict.
/// </summary>
internal static class CollectionBackupStore
{
    public const int BatchSize = 1_000;

    /// <summary>
    /// The backup restore's update: each listed copy of the owner takes the backup's values,
    /// timestamps included, exactly. This is the one named exception to the exact add undo
    /// invariant that every update of the cards table sets <c>updated_at</c> through
    /// <see cref="CollectionSql.UpdatedAtExpression"/> (design Decision 5): last-writer-wins only
    /// converges if the receiver keeps the winner's <c>updated_at</c>. Nothing else runs it.
    /// </summary>
    public const string UpdateCopiesSql = $"""
        UPDATE public.cards AS c
        SET game = copy.game,
            name = copy.name,
            set_code = copy.set_code,
            collector_number = copy.collector_number,
            quantity = 1,
            finish = copy.finish,
            condition = copy.condition,
            notes = copy.notes,
            catalog_print_id = copy.catalog_print_id,
            inserted_at = copy.inserted_at,
            updated_at = copy.updated_at
        FROM {CopyRows}
        WHERE c.id = copy.id AND c.user_id = @owner
        """;

    /// <summary>
    /// The restore's insert: each listed copy under its candidate id for the owner, exactly as
    /// the backup holds it. An id any copy already holds is skipped, not an error; the statement
    /// answers the ids it inserted, and the caller retries the rest under their next candidate.
    /// </summary>
    private const string InsertCopiesSql = $"""
        INSERT INTO public.cards (
            id, game, name, set_code, collector_number, quantity, finish, condition, notes,
            catalog_print_id, user_id, inserted_at, updated_at)
        SELECT copy.id, copy.game, copy.name, copy.set_code, copy.collector_number, 1, copy.finish, copy.condition,
               copy.notes, copy.catalog_print_id, @owner, copy.inserted_at, copy.updated_at
        FROM {CopyRows}
        ON CONFLICT (id) DO NOTHING
        RETURNING id AS "Value"
        """;

    /// <summary>The listed copies as rows, one array parameter per member.</summary>
    private const string CopyRows = """
        ROWS FROM (
                pg_catalog.unnest(@ids), pg_catalog.unnest(@games), pg_catalog.unnest(@names),
                pg_catalog.unnest(@set_codes), pg_catalog.unnest(@collector_numbers), pg_catalog.unnest(@print_ids),
                pg_catalog.unnest(@finishes), pg_catalog.unnest(@conditions), pg_catalog.unnest(@notes),
                pg_catalog.unnest(@inserted_at), pg_catalog.unnest(@updated_at))
            AS copy(id, game, name, set_code, collector_number, catalog_print_id, finish, condition, notes,
                    inserted_at, updated_at)
        """;

    private const string OwnerCopiesSql = """
        SELECT id, game, name, set_code, collector_number, quantity, condition, notes, user_id, inserted_at, updated_at,
               catalog_print_id, finish
        FROM public.cards
        WHERE user_id = @owner
        ORDER BY id
        """;

    private const string OwnerCopyCountSql = """
        SELECT pg_catalog.count(*)::integer AS "Value"
        FROM public.cards
        WHERE user_id = @owner
        """;

    /// <summary>
    /// The owner's copies in id order (PostgreSQL's <c>uuid</c> order, the format's id order),
    /// streamed through a data reader on the context's connection and transaction. Values come
    /// back exactly as stored; timestamps are UTC.
    /// </summary>
    public static async IAsyncEnumerable<CollectionBackupCopy> ReadOwnerCopiesAsync(
        CollectionDbContext context,
        Guid ownerId,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        var rows = context.Cards
            .FromSqlRaw(OwnerCopiesSql, CollectionSql.Owner(ownerId))
            .AsNoTracking()
            .AsAsyncEnumerable()
            .WithCancellation(cancellationToken);
        await foreach (var row in rows)
        {
            yield return new CollectionBackupCopy(
                row.Id,
                row.Game,
                row.Name,
                row.SetCode,
                row.CollectorNumber,
                row.CatalogPrintId,
                row.Finish,
                row.Condition,
                row.Notes,
                DateTime.SpecifyKind(row.InsertedAt, DateTimeKind.Utc),
                DateTime.SpecifyKind(row.UpdatedAt, DateTimeKind.Utc));
        }
    }

    /// <summary>How many copies the owner has.</summary>
    public static async Task<int> CountOwnerCopiesAsync(CollectionDbContext context, Guid ownerId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        var counts = await context.Database
            .SqlQueryRaw<int>(OwnerCopyCountSql, CollectionSql.Owner(ownerId))
            .ToListAsync(cancellationToken);
        return counts.Single();
    }

    /// <summary>Deletes the owner's copies among <paramref name="ids"/> and answers how many it deleted.</summary>
    public static async Task<int> DeleteCopiesAsync(
        CollectionDbContext context,
        Guid ownerId,
        IReadOnlyList<Guid> ids,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(ids);

        var deleted = 0;
        foreach (var batch in ids.Chunk(BatchSize))
        {
            deleted += await CollectionSql.DeleteCopiesAsync(context, ownerId, batch, cancellationToken);
        }

        return deleted;
    }

    /// <summary>Rewrites the owner's copies with these ids to these values and answers how many it updated.</summary>
    public static async Task<int> UpdateCopiesAsync(
        CollectionDbContext context,
        Guid ownerId,
        IReadOnlyList<CollectionBackupCopy> copies,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(copies);

        var updated = 0;
        foreach (var batch in copies.Chunk(BatchSize))
        {
            updated += await context.Database.ExecuteSqlRawAsync(
                UpdateCopiesSql,
                [CollectionSql.Owner(ownerId), .. CopyParameters(batch)],
                cancellationToken);
        }

        return updated;
    }

    /// <summary>
    /// Inserts these copies for the owner, each under its own id unless a copy of any owner
    /// holds it, and answers the ids it inserted. At most <see cref="BatchSize"/> copies.
    /// </summary>
    public static async Task<IReadOnlySet<Guid>> InsertCopiesAsync(
        CollectionDbContext context,
        Guid ownerId,
        IReadOnlyList<CollectionBackupCopy> copies,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(copies);
        if (copies.Count > BatchSize)
        {
            throw new ArgumentOutOfRangeException(nameof(copies), copies.Count, "An insert takes one batch.");
        }

        var inserted = await context.Database
            .SqlQueryRaw<Guid>(InsertCopiesSql, [CollectionSql.Owner(ownerId), .. CopyParameters(copies)])
            .ToListAsync(cancellationToken);
        return inserted.ToHashSet();
    }

    private static NpgsqlParameter[] CopyParameters(IReadOnlyCollection<CollectionBackupCopy> copies) =>
    [
        CollectionSql.Ids([.. copies.Select(static copy => copy.Id)]),
        Values("games", NpgsqlDbType.Varchar, copies.Select(static copy => copy.Game)),
        Values("names", NpgsqlDbType.Varchar, copies.Select(static copy => copy.Name)),
        Values("set_codes", NpgsqlDbType.Varchar, copies.Select(static copy => copy.SetCode)),
        Values("collector_numbers", NpgsqlDbType.Varchar, copies.Select(static copy => copy.CollectorNumber)),
        Values("print_ids", NpgsqlDbType.Uuid, copies.Select(static copy => copy.CatalogPrintId)),
        Values("finishes", NpgsqlDbType.Varchar, copies.Select(static copy => copy.Finish)),
        Values("conditions", NpgsqlDbType.Varchar, copies.Select(static copy => copy.Condition)),
        Values("notes", NpgsqlDbType.Varchar, copies.Select(static copy => copy.Notes)),
        // The columns are timestamp without time zone holding UTC.
        Values("inserted_at", NpgsqlDbType.Timestamp, copies.Select(static copy => Unzoned(copy.InsertedAt))),
        Values("updated_at", NpgsqlDbType.Timestamp, copies.Select(static copy => Unzoned(copy.UpdatedAt)))
    ];

    private static DateTime Unzoned(DateTime instant) => DateTime.SpecifyKind(instant, DateTimeKind.Unspecified);

    private static NpgsqlParameter Values<T>(string name, NpgsqlDbType type, IEnumerable<T> values) =>
        new(name, NpgsqlDbType.Array | type) { Value = values.ToArray() };
}
