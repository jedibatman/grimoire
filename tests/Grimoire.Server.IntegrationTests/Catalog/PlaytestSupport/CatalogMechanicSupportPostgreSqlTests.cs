using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.Http;
using Grimoire.Server.Features.Catalog.Internal.Reading;
using Grimoire.Server.Features.Catalog.Internal.RulesSupport;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.IntegrationTests.Catalog.DeckSupport;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.AspNetCore.Http;
using Npgsql;

namespace Grimoire.Server.IntegrationTests.Catalog.PlaytestSupport;

/// <summary>
/// The mechanic support contract's keyword cards on the catalog fixture plus the deck supplement
/// (modern-dotnet-platform "Read keyword cards through the published contract"): the same total and
/// first concepts, in the same order, as the list operation's keyword-filtered browse.
/// </summary>
[Collection(DeckCatalogPostgreSqlTestGroup.Name)]
public sealed class CatalogMechanicSupportPostgreSqlTests(PostgreSqlFixture fixture)
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    /// <summary>
    /// Two names with a limit of 12, as the scenario states; one name with a limit of 1; enough
    /// names (22 concepts) that a limit of 21 runs past the list's first page of 20; and the
    /// largest limit, which returns every one of those 22.
    /// </summary>
    [Theory]
    [InlineData(12, "Flying| investigate ")]
    [InlineData(1, "FLYING")]
    [InlineData(21, "Flying|Investigate|Vigilance|Trample|Partner|Reach|Flash|Lifelink")]
    [InlineData(24, "Flying|Investigate|Vigilance|Trample|Partner|Reach|Flash|Lifelink")]
    public async Task KeywordCardsEqualTheListOperationsFirstConcepts(int limit, string names)
    {
        await using var host = await PlaytestCatalogTestHost.CreateAsync(fixture);
        var reads = host.CatalogReads();
        var support = host.MechanicSupport(reads, new UnusedSupportReads());
        var keywords = names.Split('|');

        var result = await support.KeywordCardsAsync(keywords, limit, Cancellation);

        var available = Assert.IsType<CatalogKeywordCardsResult.Available>(result);
        var query = string.Join('&', keywords.Select(static keyword => "keywords[]=" + Uri.EscapeDataString(keyword)));
        var first = await ListAsync(reads, query, page: 1);
        var second = await ListAsync(reads, query, page: 2);
        Assert.True(first.Meta.TotalEntries > Math.Min(limit, 21), $"The fixture has {first.Meta.TotalEntries} matching concepts.");
        Assert.Equal(first.Meta.TotalEntries, available.Total);
        var expected = first.Data.Concat(second.Data).Take(limit)
            .Select(static card => new CatalogKeywordCard(card.Id, card.Name, card.TypeLine, card.ManaCost, card.ThumbnailUri))
            .ToList();
        Assert.Equal(Math.Min(limit, first.Meta.TotalEntries), expected.Count);
        Assert.Equal(expected, available.Cards);
    }

    [Fact]
    public async Task KeywordCardsMatchUnderKeywordEqualityAndEveryStatementIsARead()
    {
        await using var host = await PlaytestCatalogTestHost.CreateAsync(fixture);
        var support = host.MechanicSupport(host.CatalogReads(), new UnusedSupportReads());
        host.Statements.Clear();

        var upper = Assert.IsType<CatalogKeywordCardsResult.Available>(await support.KeywordCardsAsync(["FLYING"], 24, Cancellation));
        var lower = Assert.IsType<CatalogKeywordCardsResult.Available>(await support.KeywordCardsAsync(["flying"], 24, Cancellation));
        var none = Assert.IsType<CatalogKeywordCardsResult.Available>(await support.KeywordCardsAsync(["Fly"], 24, Cancellation));

        Assert.True(upper.Total > 0);
        Assert.Equal(upper.Total, lower.Total);
        Assert.Equal(upper.Cards, lower.Cards);
        Assert.Equal(0, none.Total);
        Assert.Empty(none.Cards);
        Assert.NotEmpty(host.Statements.All);
        Assert.All(host.Statements.All, static sql => Assert.True(ReadOnlyCommandPolicy.IsRead(sql), sql));
    }

    /// <summary>A privilege lost after readiness passed answers with the catalog state, and drops the cached state.</summary>
    [Fact]
    public async Task APrivilegeFailureDuringKeywordCardsAnswersIncompatible()
    {
        await using var host = await PlaytestCatalogTestHost.CreateAsync(fixture, new FakeCatalogReadiness(CatalogState.Available));
        var support = host.MechanicSupport(host.CatalogReads(), new UnusedSupportReads());
        host.Faults.Arm(new PostgresException(
            "permission denied for table catalog_oracle_cards",
            "ERROR",
            "ERROR",
            PostgresErrorCodes.InsufficientPrivilege));

        var result = await support.KeywordCardsAsync(["Flying"], 12, Cancellation);

        Assert.Equal(CatalogState.Incompatible, Assert.IsType<CatalogKeywordCardsResult.Unavailable>(result).State);
        Assert.Equal(1, host.Invalidations.Calls);
    }

    private static Task<CatalogSearchResponse> ListAsync(CatalogReadService reads, string query, int page)
    {
        var binding = CatalogParameterBinder.BindSearch(new QueryString($"?{query}&page={page}"));
        return reads.SearchAsync(binding.Request!, DisplayLocales.EnglishUnitedStates, Cancellation);
    }

    /// <summary>Keyword cards never reads rules support.</summary>
    private sealed class UnusedSupportReads : IRulesSupportReads
    {
        public Task<RulesSupportRead> GetAsync(CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Keyword cards reads no rules support.");
    }
}
