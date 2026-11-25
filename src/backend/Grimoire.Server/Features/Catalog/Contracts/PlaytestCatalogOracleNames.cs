namespace Grimoire.Server.Features.Catalog.Contracts;

/// <summary>One Oracle card whose name matched a requested name key.</summary>
/// <param name="OracleCardId">The Oracle card.</param>
/// <param name="Name">The card's stored name.</param>
public sealed record CatalogOracleNameMatch(Guid OracleCardId, string Name);

/// <summary>The matches of a name lookup, or the catalog state that prevents reading them.</summary>
public abstract record CatalogOracleNameLookupResult
{
    private CatalogOracleNameLookupResult()
    {
    }

    /// <summary>
    /// The matches for each distinct requested key. Every requested key is present; a key
    /// no card matches maps to an empty list. Each list is ordered by Oracle card identifier.
    /// </summary>
    public sealed record Available(
        IReadOnlyDictionary<string, IReadOnlyList<CatalogOracleNameMatch>> MatchesByNameKey) : CatalogOracleNameLookupResult;

    /// <summary>The catalog tables cannot be read; <see cref="State"/> is absent or incompatible.</summary>
    public sealed record Unavailable(CatalogState State) : CatalogOracleNameLookupResult;
}

/// <summary>
/// Resolves banlist names to Oracle cards. Callers never join catalog tables themselves.
/// </summary>
public interface ICatalogOracleNameLookup
{
    /// <summary>
    /// Matches each name key exactly against PostgreSQL <c>lower(name)</c> of the Magic
    /// Scryfall Oracle cards, in one query, and returns every match: one match resolves a
    /// name, none leaves it unresolved, and several make it ambiguous. The caller builds each
    /// key with <see cref="TextCaseMapping.Downcase"/> after trimming and collapsing Unicode
    /// whitespace to single spaces. Catalog import readiness does not gate it. An empty
    /// request answers an empty map without a query.
    /// </summary>
    Task<CatalogOracleNameLookupResult> LookupAsync(
        IReadOnlyCollection<string> nameKeys,
        CancellationToken cancellationToken);
}
