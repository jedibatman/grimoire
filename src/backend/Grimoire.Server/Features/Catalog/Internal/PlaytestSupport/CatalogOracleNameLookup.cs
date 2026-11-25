using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;

namespace Grimoire.Server.Features.Catalog.Internal.PlaytestSupport;

/// <summary>
/// <see cref="ICatalogOracleNameLookup"/> over the catalog tables: one query joins the
/// distinct requested keys to the MTG Oracle cards whose <c>lower(name)</c> equals one.
/// </summary>
internal sealed class CatalogOracleNameLookup(
    IDbContextFactory<CatalogDbContext> contexts,
    ICatalogReadiness readiness,
    ICatalogReadinessInvalidation readinessInvalidation) : ICatalogOracleNameLookup
{
    /// <summary>
    /// Every MTG Oracle card whose lowercased stored name equals a requested key, by Oracle
    /// card identifier. Only the card name matches; face names do not.
    /// </summary>
    // Matching relies on PostgreSQL lower() agreeing with TextCaseMapping.Downcase, which builds the keys.
    internal const string NameSql = """
        SELECT wanted.name_key AS "NameKey", c.id AS "OracleCardId", c.name AS "Name"
        FROM unnest(@name_keys) AS wanted(name_key)
        JOIN public.catalog_oracle_cards AS c
          ON lower(c.name) = wanted.name_key
        WHERE c.game = 'mtg'
          AND c.provider = 'scryfall'
        ORDER BY c.id
        """;

    public async Task<CatalogOracleNameLookupResult> LookupAsync(
        IReadOnlyCollection<string> nameKeys,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(nameKeys);
        if (nameKeys.Any(static key => key is null))
        {
            throw new ArgumentException("A name key is null.", nameof(nameKeys));
        }

        var keys = nameKeys.Distinct(StringComparer.Ordinal).ToArray();
        if (keys.Length == 0)
        {
            return Available(keys, []);
        }

        var observed = await readiness.GetAsync(cancellationToken);
        if (observed.State is CatalogState.Absent or CatalogState.Incompatible)
        {
            return new CatalogOracleNameLookupResult.Unavailable(observed.State);
        }

        List<MatchRow> rows;
        try
        {
            await using var context = await contexts.CreateDbContextAsync(cancellationToken);
            rows = await context.Database
                .SqlQueryRaw<MatchRow>(
                    NameSql,
                    new NpgsqlParameter("name_keys", NpgsqlDbType.Array | NpgsqlDbType.Text) { Value = keys })
                .ToListAsync(cancellationToken);
        }
        catch (Exception exception) when (CatalogReadFailures.IsPrivilegeDenied(exception))
        {
            // A privilege revoked after readiness passed: the catalog cannot be read, and the
            // cached available state must not outlive this read.
            readinessInvalidation.Invalidate();
            return new CatalogOracleNameLookupResult.Unavailable(CatalogState.Incompatible);
        }

        return Available(keys, rows);
    }

    /// <summary>Every key, each with its matches in the identifier order the query returned.</summary>
    private static CatalogOracleNameLookupResult.Available Available(string[] keys, List<MatchRow> rows)
    {
        var matchesByKey = rows.ToLookup(static row => row.NameKey, StringComparer.Ordinal);
        return new CatalogOracleNameLookupResult.Available(
            keys.ToDictionary(
                static key => key,
                key => (IReadOnlyList<CatalogOracleNameMatch>)
                [
                    .. matchesByKey[key].Select(static row => new CatalogOracleNameMatch(row.OracleCardId, row.Name))
                ],
                StringComparer.Ordinal));
    }

    internal sealed record MatchRow(string NameKey, Guid OracleCardId, string Name);
}
