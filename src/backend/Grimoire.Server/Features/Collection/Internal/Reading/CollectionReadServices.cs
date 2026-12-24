using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Collection.Contracts;
using Grimoire.Server.Features.Collection.Internal.Persistence;
using Grimoire.Server.Features.Collection.Internal.Rules;
using Microsoft.EntityFrameworkCore;

namespace Grimoire.Server.Features.Collection.Internal.Reading;

/// <summary>
/// The collection read service both transports call: grouped
/// summaries in the default SQL order or the in-memory value order, the browser list's
/// aggregates and pricing freshness, the browser list narrowed by search text, and one group
/// under a requested copy id. Reads take no lock and see committed state. Every statement is
/// owner-scoped.
/// </summary>
internal sealed class CollectionReadService(
    IDbContextFactory<CollectionDbContext> contexts,
    CollectionSummaries summaries,
    ICatalogPricingFreshness pricing) : ICollectionReadService, ICollectionSearchReads
{
    public Task<CollectionListResult> ListAsync(
        Guid ownerId,
        CollectionSort sort,
        string displayLocale,
        CancellationToken cancellationToken) =>
        ReadListAsync(ownerId, sort, query: null, displayLocale, cancellationToken);

    public Task<CollectionListResult> SearchAsync(
        Guid owner,
        CollectionSort sort,
        string query,
        string displayLocale,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        return ReadListAsync(owner, sort, query, displayLocale, cancellationToken);
    }

    /// <summary>
    /// Every group of the owner, valued and ordered; the stats cover them all, and only then
    /// does a non-null <paramref name="query"/> narrow the groups the list answers.
    /// </summary>
    private async Task<CollectionListResult> ReadListAsync(
        Guid ownerId,
        CollectionSort sort,
        string? query,
        string displayLocale,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<CollectionValuedGroup> groups;
        await using (var context = await contexts.CreateDbContextAsync(cancellationToken))
        {
            groups = await summaries.ValueAsync(
                await CollectionSql.ListGroupsAsync(context, ownerId, cancellationToken),
                cancellationToken);
        }

        if (sort == CollectionSort.ValueDesc)
        {
            groups = CollectionOrderingProductRule.OrderByValueDescending(groups, static group => group.OrderKey);
        }

        var stats = summaries.Stats(CollectionSummaries.Aggregate(groups), CollectionSummaries.DifferentCards(groups), displayLocale);
        var listed = query is null ? groups : Matching(groups, query);
        var freshness = await pricing.GetAsync(cancellationToken);
        return new CollectionListResult(
            [.. listed.Select(group => summaries.Summary(group, group.RepresentativeId, displayLocale))],
            new CollectionListMeta(sort, stats, summaries.Pricing(freshness, displayLocale)));
    }

    /// <summary>
    /// The groups whose name, set code, or notes contain <paramref name="query"/>, both sides
    /// lower-cased by the invariant culture and compared ordinally, in their given order.
    /// </summary>
    private static List<CollectionValuedGroup> Matching(IReadOnlyList<CollectionValuedGroup> groups, string query)
    {
        var needle = query.ToLowerInvariant();
        return [.. groups.Where(group => Contains(group.Row.Name, needle) || Contains(group.Row.SetCode, needle) || Contains(group.Row.Notes, needle))];

        static bool Contains(string? field, string needle) =>
            field is not null && field.ToLowerInvariant().Contains(needle, StringComparison.Ordinal);
    }

    public async Task<CollectionItemResult?> GetAsync(
        Guid ownerId,
        Guid cardId,
        string displayLocale,
        CancellationToken cancellationToken)
    {
        CollectionGroupRow? row;
        await using (var context = await contexts.CreateDbContextAsync(cancellationToken))
        {
            row = await CollectionSql.ReadGroupOfCopyAsync(context, ownerId, cardId, cancellationToken);
        }

        if (row is null)
        {
            return null;
        }

        var group = (await summaries.ValueAsync([row], cancellationToken))[0];
        return new CollectionItemResult(
            summaries.Summary(group, cardId, displayLocale),
            CollectionSummaries.Print(group));
    }
}

/// <summary>
/// <see cref="ICollectionReader"/> for analytics: the owner's groups in the default
/// order with their aggregates, or <see cref="CollectionReadResult.Unavailable"/> while the
/// collection gate fails.
/// </summary>
internal sealed class CollectionReader(
    ICollectionStateProbe probe,
    IDbContextFactory<CollectionDbContext> contexts,
    CollectionSummaries summaries) : ICollectionReader
{
    public async Task<CollectionReadResult> ReadAsync(Guid ownerId, CancellationToken cancellationToken)
    {
        var state = await probe.ObserveAsync(cancellationToken);
        if (!state.IsAvailable)
        {
            return new CollectionReadResult.Unavailable(state.State);
        }

        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        var groups = await summaries.ValueAsync(
            await CollectionSql.ListGroupsAsync(context, ownerId, cancellationToken),
            cancellationToken);
        return new CollectionReadResult.Available(
            [.. groups.Select(CollectionSummaries.Group)],
            CollectionSummaries.Aggregate(groups));
    }
}

/// <summary>
/// <see cref="ICollectionOwnedCopyCounts"/> for decks: the owner's copies per
/// print (every finish, condition, and note; print-less copies excluded), mapped to Oracle
/// cards through <see cref="ICatalogPrintLookup"/>, with <c>0</c> for a requested card the
/// owner has no copy of. It takes no lock and reads committed state.
/// </summary>
internal sealed class CollectionOwnedCopyCounts(
    ICollectionStateProbe probe,
    IDbContextFactory<CollectionDbContext> contexts,
    ICatalogPrintLookup prints) : ICollectionOwnedCopyCounts
{
    public async Task<CollectionOwnedCopyCountsResult> GetOwnedCopyCountsAsync(
        Guid ownerId,
        IReadOnlyCollection<Guid> oracleCardIds,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(oracleCardIds);
        if (oracleCardIds.Count == 0)
        {
            return new CollectionOwnedCopyCountsResult.Available(new Dictionary<Guid, int>());
        }

        var state = await probe.ObserveAsync(cancellationToken);
        if (!state.IsAvailable)
        {
            return new CollectionOwnedCopyCountsResult.Unavailable(state.State);
        }

        List<CollectionPrintCountRow> perPrint;
        await using (var context = await contexts.CreateDbContextAsync(cancellationToken))
        {
            perPrint = await CollectionSql.ReadPrintCountsAsync(context, ownerId, cancellationToken);
        }

        var counts = oracleCardIds.Distinct().ToDictionary(static id => id, static _ => 0);
        if (perPrint.Count == 0)
        {
            return new CollectionOwnedCopyCountsResult.Available(counts);
        }

        var inputs = await prints.GetValuationInputsAsync([.. perPrint.Select(static row => row.PrintId)], cancellationToken);
        foreach (var row in perPrint)
        {
            if (inputs.TryGetValue(row.PrintId, out var print) && counts.TryGetValue(print.OracleCardId, out var count))
            {
                counts[print.OracleCardId] = checked(count + (int)row.Copies);
            }
        }

        return new CollectionOwnedCopyCountsResult.Available(counts);
    }
}

/// <summary>
/// <see cref="ICollectionOwnedCountReads"/> for the owned count route: the prints of the
/// requested Oracle cards from <see cref="ICollectionCatalogOraclePrints"/> in one catalog
/// query, then the owner's copies of those prints in one grouped count (every finish,
/// condition, and note; print-less copies never match). It takes no lock and reads committed
/// state; only the owner's own copies are counted.
/// </summary>
internal sealed class CollectionOwnedCountReads(
    ICollectionStateProbe probe,
    IDbContextFactory<CollectionDbContext> contexts,
    ICollectionCatalogOraclePrints prints) : ICollectionOwnedCountReads
{
    public async Task<CollectionOwnedCountsResult> GetOwnedCountsAsync(
        Guid owner,
        IReadOnlyList<Guid> oracleCardIds,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(oracleCardIds);

        var state = await probe.ObserveAsync(cancellationToken);
        if (!state.IsAvailable)
        {
            return new CollectionOwnedCountsResult.Unavailable(state.State);
        }

        var requested = oracleCardIds.Distinct().ToArray();
        var oracleCardsByPrint = await prints.GetPrintOracleCardsAsync(requested, cancellationToken);
        List<CollectionPrintCountRow> perPrint = [];
        if (oracleCardsByPrint.Count > 0)
        {
            await using var context = await contexts.CreateDbContextAsync(cancellationToken);
            perPrint = await CollectionSql.ReadOwnedPrintCountsAsync(context, owner, [.. oracleCardsByPrint.Keys], cancellationToken);
        }

        var printsByCard = perPrint
            .Where(row => oracleCardsByPrint.ContainsKey(row.PrintId))
            .ToLookup(row => oracleCardsByPrint[row.PrintId]);
        return new CollectionOwnedCountsResult.Counted(
        [
            .. requested.Select(oracleCardId =>
            {
                CollectionOwnedPrintCount[] held =
                [
                    .. printsByCard[oracleCardId]
                        .OrderBy(static row => row.PrintId.ToString("D"), StringComparer.Ordinal)
                        .Select(static row => new CollectionOwnedPrintCount(row.PrintId, checked((int)row.Copies)))
                ];
                return new CollectionOwnedCountEntry(oracleCardId, held.Sum(static print => print.Copies), held);
            })
        ]);
    }
}
