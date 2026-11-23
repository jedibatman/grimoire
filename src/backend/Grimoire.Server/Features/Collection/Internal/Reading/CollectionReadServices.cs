using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Collection.Contracts;
using Grimoire.Server.Features.Collection.Internal.Persistence;
using Grimoire.Server.Features.Collection.Internal.Rules;
using Microsoft.EntityFrameworkCore;

namespace Grimoire.Server.Features.Collection.Internal.Reading;

/// <summary>
/// The collection read service both transports call (design Decisions 4 and 7): grouped
/// summaries in the default SQL order or the in-memory value order, the browser list's
/// aggregates and pricing freshness, and one group under a requested copy id. Reads take no
/// lock and see committed state. Every statement is owner-scoped.
/// </summary>
internal sealed class CollectionReadService(
    IDbContextFactory<CollectionDbContext> contexts,
    CollectionSummaries summaries,
    ICatalogPricingFreshness pricing) : ICollectionReadService
{
    public async Task<CollectionListResult> ListAsync(
        Guid ownerId,
        CollectionSort sort,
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

        var freshness = await pricing.GetAsync(cancellationToken);
        return new CollectionListResult(
            [.. groups.Select(group => summaries.Summary(group, group.RepresentativeId, displayLocale))],
            new CollectionListMeta(
                sort,
                summaries.Stats(CollectionSummaries.Aggregate(groups), displayLocale),
                summaries.Pricing(freshness, displayLocale)));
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
/// <see cref="ICollectionReader"/> for migrate-analytics: the owner's groups in the default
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
/// <see cref="ICollectionOwnedCopyCounts"/> for migrate-decks-and-import, counted as
/// Phoenix's <c>load_owned_quantities_by_oracle_id/2</c> counts: the owner's copies per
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
