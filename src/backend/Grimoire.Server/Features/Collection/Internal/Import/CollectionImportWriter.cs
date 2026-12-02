using Grimoire.Server.Features.Collection.Internal.Persistence;
using Grimoire.Server.Features.Collection.Internal.Rules;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;

namespace Grimoire.Server.Features.Collection.Internal.Import;

/// <summary>
/// Inserts an import's copies: one row per copy, quantity one, the resolved print's game,
/// name, set code, and collector number, the mapped finish and condition, and no notes, so the
/// copies join matching groups by the normal grouping rule. One multi-row <c>INSERT</c> per
/// batch of at most <see cref="BatchSize"/> copies.
/// </summary>
internal static class CollectionImportWriter
{
    public const int BatchSize = 1_000;

    private const string InsertSql = """
        INSERT INTO public.cards (
            id, game, name, set_code, collector_number, quantity, finish, condition, notes,
            catalog_print_id, user_id, inserted_at, updated_at)
        SELECT new_copy.id, @game, new_copy.name, new_copy.set_code, new_copy.collector_number, 1,
               new_copy.finish, new_copy.condition, NULL, new_copy.catalog_print_id, @owner, @now, @now
        FROM ROWS FROM (
                pg_catalog.unnest(@ids), pg_catalog.unnest(@names), pg_catalog.unnest(@set_codes),
                pg_catalog.unnest(@collector_numbers), pg_catalog.unnest(@finishes), pg_catalog.unnest(@conditions),
                pg_catalog.unnest(@print_ids))
            AS new_copy(id, name, set_code, collector_number, finish, condition, catalog_print_id)
        """;

    /// <summary>Inserts every importable row's copies and answers how many were inserted.</summary>
    public static async Task<int> InsertAsync(
        CollectionDbContext context,
        Guid ownerId,
        IReadOnlyList<CollectionImportRow> rows,
        DateTime now,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(rows);

        var copies = rows
            .Where(static row => row.Status == CollectionImportRowStatus.Importable)
            .SelectMany(static row => Enumerable.Repeat(row, row.Copies!.Value));
        var inserted = 0;
        foreach (var batch in copies.Chunk(BatchSize))
        {
            inserted += await context.Database.ExecuteSqlRawAsync(
                InsertSql,
                [
                    new NpgsqlParameter("game", NpgsqlDbType.Varchar) { Value = CollectionTokens.Mtg },
                    CollectionSql.Owner(ownerId),
                    CollectionSql.Now(now),
                    CollectionSql.Ids([.. batch.Select(static _ => Guid.NewGuid())]),
                    Texts("names", batch.Select(static row => row.Print!.Name)),
                    Texts("set_codes", batch.Select(static row => row.Print!.SetCode)),
                    Texts("collector_numbers", batch.Select(static row => row.Print!.CollectorNumber)),
                    Texts("finishes", batch.Select(static row => row.Finish!)),
                    Texts("conditions", batch.Select(static row => row.Condition!)),
                    new NpgsqlParameter("print_ids", NpgsqlDbType.Array | NpgsqlDbType.Uuid)
                    {
                        Value = batch.Select(static row => row.Print!.Id).ToArray()
                    }
                ],
                cancellationToken);
        }

        return inserted;
    }

    private static NpgsqlParameter Texts(string name, IEnumerable<string> values) =>
        new(name, NpgsqlDbType.Array | NpgsqlDbType.Varchar) { Value = values.ToArray() };
}
