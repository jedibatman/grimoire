using Grimoire.Server.Features.Collection.Internal.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Grimoire.Server.Features.Collection.Internal.Backup;

/// <summary>
/// The backup's statements on <c>public.cards</c>, each filtered on <c>user_id = @owner</c>
/// and run through <see cref="CollectionDbContext"/>, so its gate-aware interceptor sees each.
/// </summary>
internal static class CollectionBackupStore
{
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
}
