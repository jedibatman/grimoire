using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.Http;
using Grimoire.Server.Features.Catalog.Internal.Persistence;
using Grimoire.Server.Features.Catalog.Internal.Rules;
using Grimoire.Server.Features.Catalog.Internal.Summaries;
using Microsoft.EntityFrameworkCore;

namespace Grimoire.Server.Features.Catalog.Internal.Reading;

/// <summary>
/// The catalog read service both transports call. It reads the app-owned catalog
/// through <see cref="CatalogDbContext"/> without tracking, runs search, grouping, and
/// presentation, and evaluates every date rule against the injected clock's UTC date.
/// </summary>
/// <remarks>
/// <para>
/// A read refused with PostgreSQL <c>42501</c> drops the cached readiness and becomes
/// <see cref="CatalogReadUnavailableException"/>, which both transports answer with the
/// catalog-unavailable outcome. Cancellation propagates as
/// <see cref="OperationCanceledException"/>.
/// </para>
/// <para>
/// PostgreSQL text cannot hold U+0000 or an unpaired surrogate, so a search value
/// containing one never reaches SQL: such search text, or a color, matches nothing; such a
/// set, rarity, or type value is an alternative that matches nothing, so a filter made
/// only of them matches nothing.
/// </para>
/// <para>
/// Keyword filters match under keyword equality (add-mechanic-glossary design Decision 10): the
/// request's keys are matched in .NET against the catalog's stored spellings, and the search
/// compares the matching spellings exactly. A keyword filter no stored spelling matches matches
/// nothing.
/// </para>
/// <para>
/// The keyword-only browse the glossary reads (<see cref="KeywordBrowseAsync"/>) is served from
/// the service's own <see cref="CatalogKeywordBrowseIndex"/> (speed-up-mechanic-glossary design
/// Decision 1), which lives as long as the service, a singleton; the list routes stay on SQL.
/// </para>
/// </remarks>
internal sealed class CatalogReadService(
    IDbContextFactory<CatalogDbContext> contextFactory,
    ICatalogReadinessInvalidation readinessInvalidation,
    TimeProvider timeProvider,
    CatalogKeywordSpellings keywordSpellings) : ICatalogReadService, IDisposable
{
    private const string Game = "mtg";
    private const string Provider = "scryfall";

    /// <summary>The keyword browse index; the warm-up and the tests reach it here.</summary>
    internal CatalogKeywordBrowseIndex KeywordIndex { get; } = new(contextFactory);

    /// <summary>
    /// A read service with its own keyword spelling cache, for test hosts only. It is internal so
    /// dependency injection, which picks public constructors, always shares the registered cache.
    /// </summary>
    internal CatalogReadService(
        IDbContextFactory<CatalogDbContext> contextFactory,
        ICatalogReadinessInvalidation readinessInvalidation,
        TimeProvider timeProvider)
        : this(contextFactory, readinessInvalidation, timeProvider, new CatalogKeywordSpellings())
    {
    }

    public async Task<CatalogSearchResponse> SearchAsync(
        CatalogSearchRequest request,
        string displayLocale,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        var (totalEntries, summaries) = await SearchPageAsync(
            request,
            Presenter(displayLocale),
            request.Offset,
            CatalogSearchRequest.PageSize,
            cancellationToken);
        return Page(request, totalEntries, summaries);
    }

    /// <summary>
    /// The browse filtered only by <paramref name="keywords"/> (keyword-equality keys from
    /// <see cref="CatalogKeywords.Normalize"/>): its total and its first <paramref name="limit"/>
    /// concepts in browse order, with the list's display-print rules. The caller checks
    /// readiness first, as the transports do. It is served from the keyword browse index, built
    /// for the latest completed import and today's UTC date when none fits, and the whole read,
    /// a build it waits on included, runs inside the read's failure classification.
    /// </summary>
    public Task<(long Total, IReadOnlyList<CatalogOracleCardSummary> Cards)> KeywordBrowseAsync(
        IReadOnlyList<string> keywords,
        int limit,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(keywords);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);
        cancellationToken.ThrowIfCancellationRequested();
        if (keywords.Count == 0)
        {
            throw new ArgumentException("A keyword browse needs at least one keyword.", nameof(keywords));
        }

        var request = new CatalogSearchRequest(null, 1, [], [], [], [], keywords);
        var criteria = Criteria(request);
        if (criteria is null)
        {
            return Task.FromResult<(long, IReadOnlyList<CatalogOracleCardSummary>)>((0, []));
        }

        var presenter = Presenter(DisplayLocales.EnglishUnitedStates);
        return ReadAsync<(long, IReadOnlyList<CatalogOracleCardSummary>)>(
            async context =>
            {
                var observed = await CatalogKeywordBrowseIndex.ObserveAsync(context, cancellationToken);
                var index = await KeywordIndex.GetAsync(observed, presenter.Today, cancellationToken);
                var (total, ids) = index.Page(request.Keywords, limit);
                return (total, await SummariesAsync(context, ids, criteria, presenter, cancellationToken));
            },
            cancellationToken);
    }

    /// <summary>
    /// Builds the keyword browse index for the latest completed import and today, unless one
    /// fits; for the startup warm-up, inside the read's failure classification.
    /// </summary>
    internal Task WarmKeywordIndexAsync(CancellationToken cancellationToken)
    {
        var today = Presenter(DisplayLocales.EnglishUnitedStates).Today;
        return ReadAsync(
            async context => await KeywordIndex.GetAsync(
                await CatalogKeywordBrowseIndex.ObserveAsync(context, cancellationToken),
                today,
                cancellationToken),
            cancellationToken);
    }

    public void Dispose()
    {
        KeywordIndex.Dispose();
    }

    private async Task<(long Total, IReadOnlyList<CatalogOracleCardSummary> Cards)> SearchPageAsync(
        CatalogSearchRequest request,
        CatalogPresenter presenter,
        long offset,
        int limit,
        CancellationToken cancellationToken)
    {
        var criteria = Criteria(request);
        if (criteria is null)
        {
            return (0, []);
        }

        return await ReadAsync<(long, IReadOnlyList<CatalogOracleCardSummary>)>(
            async context =>
            {
                // Criteria() leaves Keywords empty, which means no keyword filter. A keyword
                // request gets its exact stored spellings here, read on this context.
                if (request.Keywords.Count > 0)
                {
                    var spellings = await keywordSpellings.ExpandAsync(context, request.Keywords, cancellationToken);
                    if (spellings.Length == 0)
                    {
                        return (0, []);
                    }

                    criteria = criteria with { Keywords = spellings };
                }

                var count = CatalogSearchSql.Count(criteria);
                var totalEntries = (await context.Database
                    .SqlQueryRaw<long>(count.Sql, [.. count.Parameters])
                    .ToListAsync(cancellationToken))[0];

                var page = CatalogSearchSql.Page(criteria, presenter.Today, offset, limit);
                var ids = await context.Database
                    .SqlQueryRaw<Guid>(page.Sql, [.. page.Parameters])
                    .ToListAsync(cancellationToken);

                return (totalEntries, await SummariesAsync(context, ids, criteria, presenter, cancellationToken));
            },
            cancellationToken);
    }

    /// <summary>
    /// The list summaries of <paramref name="ids"/>, in their order, each with its display print;
    /// an identifier whose card is gone is skipped.
    /// </summary>
    private static async Task<IReadOnlyList<CatalogOracleCardSummary>> SummariesAsync(
        CatalogDbContext context,
        List<Guid> ids,
        CatalogSearchCriteria criteria,
        CatalogPresenter presenter,
        CancellationToken cancellationToken)
    {
        if (ids.Count == 0)
        {
            return [];
        }

        var cards = (await context.OracleCards
                .Where(card => ids.Contains(card.Id))
                .ToListAsync(cancellationToken))
            .ToDictionary(static card => card.Id);

        var candidates = await DisplayCandidatesAsync(context, ids, criteria, cancellationToken);
        return ids
            .Where(cards.ContainsKey)
            .Select(id =>
            {
                var card = new LoadedOracleCard(cards[id]);
                var displayPrint = DisplayPrintProductRule.ChooseDisplayPrint(
                    candidates[id].ToList(),
                    LoadedPrint.FactsOf,
                    card.Row.FeaturedPrintId,
                    criteria.PrintFiltersActive,
                    presenter.Today);
                return presenter.Summary(card, displayPrint);
            })
            .ToList();
    }

    public Task<CatalogOracleCardDetail?> GetCardAsync(
        CatalogIdentifier cardId,
        string displayLocale,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var presenter = Presenter(displayLocale);
        return ReadAsync(
            async context =>
            {
                var card = await FindCardAsync(context, cardId.Value, cancellationToken);
                if (card is null)
                {
                    return null;
                }

                // Every completed import replaces the whole catalog, so the latest one's
                // source time dates every row this read returns. Its finish time is not a
                // stand-in: it is later than the data.
                var sourceUpdatedAt = await CatalogImportAuditReads.LatestSuccessful(context)
                    .Select(static import => import.SourceUpdatedAt)
                    .FirstOrDefaultAsync(cancellationToken);
                return presenter.Detail(new LoadedOracleCard(card), CatalogFreshness.Utc(sourceUpdatedAt));
            },
            cancellationToken);
    }

    public Task<CatalogGroupedPrints?> GetGroupedPrintsAsync(
        CatalogIdentifier cardId,
        string displayLocale,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var presenter = Presenter(displayLocale);
        return ReadAsync(
            async context =>
            {
                var card = await FindCardAsync(context, cardId.Value, cancellationToken);
                if (card is null)
                {
                    return null;
                }

                var prints = await context.Prints
                    .Where(print => print.Game == Game &&
                                    print.Provider == Provider &&
                                    print.OracleCardId == card.Id)
                    .ToListAsync(cancellationToken);
                return presenter.Grouped(card, prints.Select(static print => new LoadedPrint(print)));
            },
            cancellationToken);
    }

    public Task<CatalogIndividualPrint?> GetPrintAsync(
        CatalogIdentifier printId,
        string displayLocale,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var presenter = Presenter(displayLocale);
        return ReadAsync(
            async context =>
            {
                var id = printId.Value;
                var print = await context.Prints
                    .Where(candidate => candidate.Id == id &&
                                        candidate.Game == Game &&
                                        candidate.Provider == Provider)
                    .FirstOrDefaultAsync(cancellationToken);
                return print is null ? null : presenter.PrintDetail(new LoadedPrint(print));
            },
            cancellationToken);
    }

    public Task<CatalogFilterOptions> GetFilterOptionsAsync(
        string displayLocale,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        return ReadAsync(
            async context =>
            {
                // Newest release first, with PostgreSQL's default for DESC stated: undated
                // sets come first.
                var sets = await context.Sets
                    .Where(set => context.Prints.Any(print =>
                        print.SetCode == set.Code &&
                        print.Game == Game &&
                        print.Provider == Provider))
                    .OrderByDescending(static set => set.ReleasedAt == null)
                    .ThenByDescending(static set => set.ReleasedAt)
                    .ThenBy(static set => set.Code)
                    .Select(static set => new CatalogSetFilterOption(set.Code, set.Name, set.IconSvgUri, set.ReleasedAt))
                    .ToListAsync(cancellationToken);

                var rarities = await context.Prints
                    .Where(static print => print.Game == Game && print.Provider == Provider && print.Rarity != null)
                    .Select(static print => print.Rarity!)
                    .Distinct()
                    .ToListAsync(cancellationToken);

                var typeLines = await context.Database
                    .SqlQueryRaw<string?>(FilterTypeLinesSql)
                    .ToListAsync(cancellationToken);

                return new CatalogFilterOptions(
                    sets,
                    FilterOptionProductRule.SortRarities(rarities),
                    FilterOptionProductRule.TopLevelTypes(typeLines));
            },
            cancellationToken);
    }

    /// <summary>
    /// Non-special Oracle concepts' type lines, the source of the type filter options.
    /// </summary>
    internal const string FilterTypeLinesSql = """
        SELECT c.payload ->> 'type_line' AS "Value"
        FROM public.catalog_oracle_cards AS c
        WHERE c.game = 'mtg'
          AND c.provider = 'scryfall'
          AND coalesce(c.payload ->> 'layout', '') <> 'art_series'
          AND coalesce(c.payload ->> 'set_type', '') NOT IN ('art_series', 'memorabilia')
        """;

    /// <summary>
    /// The normalized search, or <c>null</c> when a value no stored text can hold makes it
    /// match nothing (see the remarks on <see cref="CatalogReadService"/>). Its keyword spellings
    /// are empty: the search fills them in from the stored spellings.
    /// </summary>
    internal static CatalogSearchCriteria? Criteria(CatalogSearchRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var query = CatalogSearchProductRule.NormalizeQuery(request.Query);
        if (query is not null && !CatalogSearchProductRule.IsStorable(query))
        {
            return null;
        }

        if (request.Colors.Any(static color => !CatalogSearchProductRule.IsStorable(color)))
        {
            return null;
        }

        var sets = Storable(request.Sets);
        var rarities = Storable(request.Rarities);
        var types = Storable(request.Types);
        if ((request.Sets.Count > 0 && sets.Count == 0) ||
            (request.Rarities.Count > 0 && rarities.Count == 0) ||
            (request.Types.Count > 0 && types.Count == 0))
        {
            return null;
        }

        return new CatalogSearchCriteria(
            query,
            query is null ? [] : CatalogSearchProductRule.Tokens(query),
            sets,
            rarities,
            request.Colors,
            types,
            []);
    }

    private static List<string> Storable(IReadOnlyList<string> values)
    {
        return [.. values.Where(CatalogSearchProductRule.IsStorable)];
    }

    private static CatalogSearchResponse Page(
        CatalogSearchRequest request,
        long totalEntries,
        IReadOnlyList<CatalogOracleCardSummary> data)
    {
        var totalPages = Math.Max((totalEntries + CatalogSearchRequest.PageSize - 1) / CatalogSearchRequest.PageSize, 1);
        var hasMore = request.Page < totalPages && totalEntries > 0;

        return new CatalogSearchResponse(
            data,
            new CatalogSearchMeta(
                request.Page,
                CatalogSearchRequest.PageSize,
                ClampToInt32(totalEntries),
                ClampToInt32(totalPages),
                hasMore,
                hasMore ? request.Page + 1 : null,
                request.Mode));
    }

    /// <summary>A SQL <c>count(*)</c> is 64-bit; the meta fields are 32-bit.</summary>
    internal static int ClampToInt32(long value)
    {
        return (int)Math.Clamp(value, 0, int.MaxValue);
    }

    private static async Task<ILookup<Guid, LoadedPrint>> DisplayCandidatesAsync(
        CatalogDbContext context,
        List<Guid> oracleCardIds,
        CatalogSearchCriteria criteria,
        CancellationToken cancellationToken)
    {
        if (oracleCardIds.Count == 0)
        {
            return Array.Empty<LoadedPrint>().ToLookup(static print => print.Row.OracleCardId);
        }

        var prints = context.Prints.Where(print =>
            print.Game == Game &&
            print.Provider == Provider &&
            oracleCardIds.Contains(print.OracleCardId));
        if (criteria.Sets.Count > 0)
        {
            var sets = criteria.Sets.ToList();
            prints = prints.Where(print => sets.Contains(print.SetCode));
        }

        if (criteria.Rarities.Count > 0)
        {
            var rarities = criteria.Rarities.ToList();
            prints = prints.Where(print => print.Rarity != null && rarities.Contains(print.Rarity));
        }

        return (await prints.ToListAsync(cancellationToken))
            .Select(static print => new LoadedPrint(print))
            .ToLookup(static print => print.Row.OracleCardId);
    }

    private static Task<CatalogOracleCardRow?> FindCardAsync(
        CatalogDbContext context,
        Guid id,
        CancellationToken cancellationToken)
    {
        return context.OracleCards
            .Where(card => card.Id == id && card.Game == Game && card.Provider == Provider)
            .FirstOrDefaultAsync(cancellationToken);
    }

    private CatalogPresenter Presenter(string displayLocale)
    {
        ArgumentNullException.ThrowIfNull(displayLocale);
        return new CatalogPresenter(DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime), displayLocale);
    }

    private async Task<T> ReadAsync<T>(
        Func<CatalogDbContext, Task<T>> read,
        CancellationToken cancellationToken)
    {
        try
        {
            await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
            return await read(context);
        }
        catch (Exception exception) when (CatalogReadFailures.IsPrivilegeDenied(exception))
        {
            // A privilege revoked after readiness passed: the catalog is unavailable, and the
            // cached available state must not outlive this read.
            readinessInvalidation.Invalidate();
            throw new CatalogReadUnavailableException(
                CatalogState.Incompatible,
                CatalogReadFailures.PrivilegeDeniedReason,
                exception);
        }
    }
}
