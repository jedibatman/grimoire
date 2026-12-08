using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;

namespace Grimoire.Server.Features.Catalog.Internal.CollectionSupport;

/// <summary>
/// <see cref="ICollectionCatalogOraclePrints"/> over the catalog tables: one query reads every
/// print whose Oracle card is among the distinct requested identifiers.
/// </summary>
internal sealed class CatalogCollectionOraclePrints(IDbContextFactory<CatalogDbContext> contexts) : ICollectionCatalogOraclePrints
{
    internal const string PrintsSql = """
        SELECT p.id AS "PrintId", p.oracle_card_id AS "OracleCardId"
        FROM public.catalog_prints AS p
        WHERE p.oracle_card_id = ANY(@oracle_card_ids)
        """;

    public async Task<IReadOnlyDictionary<Guid, Guid>> GetPrintOracleCardsAsync(
        IReadOnlyCollection<Guid> oracleCardIds,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(oracleCardIds);
        var ids = oracleCardIds.Distinct().ToArray();
        if (ids.Length == 0)
        {
            return new Dictionary<Guid, Guid>();
        }

        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        var rows = await context.Database
            .SqlQueryRaw<PrintRow>(
                PrintsSql,
                new NpgsqlParameter("oracle_card_ids", NpgsqlDbType.Array | NpgsqlDbType.Uuid) { Value = ids })
            .ToListAsync(cancellationToken);
        return rows.ToDictionary(static row => row.PrintId, static row => row.OracleCardId);
    }

    internal sealed record PrintRow(Guid PrintId, Guid OracleCardId);
}
