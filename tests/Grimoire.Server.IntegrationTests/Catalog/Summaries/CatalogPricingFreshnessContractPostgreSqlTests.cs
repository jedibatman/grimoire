using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.IntegrationTests.Catalog.Operations;
using Grimoire.Server.IntegrationTests.Persistence;
using static Grimoire.Server.IntegrationTests.Catalog.Summaries.RecurringWorkSeed;

namespace Grimoire.Server.IntegrationTests.Catalog.Summaries;

/// <summary>
/// The published pricing freshness against a migrated database: the status and refresh time
/// follow the latest completed or skipped refresh, while the completion time follows the
/// latest completed refresh only.
/// </summary>
[Collection(CatalogOperationsPostgreSqlTestGroup.Name)]
public sealed class CatalogPricingFreshnessContractPostgreSqlTests(PostgreSqlFixture fixture)
{
    private static readonly DateTimeOffset Start = RecurringWorkTestHost.Start;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task NoRefreshIsMissingWithNoCompletion()
    {
        await using var host = await RecurringWorkTestHost.CreateAsync(fixture);

        var pricing = await host.Get<ICatalogPricingFreshness>().GetAsync(Cancellation);

        Assert.Equal(new CatalogPricingFreshnessSnapshot(CatalogPricingFreshnessStatuses.Missing, null), pricing);
        Assert.Null(pricing.CompletedAt);
    }

    /// <summary>
    /// A skip after a completion moves the refresh time but not the completion time, and a
    /// later failure moves neither.
    /// </summary>
    [Fact]
    public async Task TheCompletionTimeIgnoresSkippedAndFailedRefreshes()
    {
        await using var host = await RecurringWorkTestHost.CreateAsync(fixture);
        await host.SeedAsync(
            PricingRefresh(Guid.NewGuid(), "completed", Start.AddHours(-3).AddMinutes(-1), Start.AddHours(-3)) +
            PricingRefresh(Guid.NewGuid(), "skipped", Start.AddHours(-2).AddMinutes(-1), Start.AddHours(-2)) +
            PricingRefresh(Guid.NewGuid(), "failed", Start.AddHours(-1).AddMinutes(-1), Start.AddHours(-1), errorSummary: "later"));

        var pricing = await host.Get<ICatalogPricingFreshness>().GetAsync(Cancellation);

        Assert.Equal(CatalogPricingFreshnessStatuses.Fresh, pricing.Status);
        Assert.Equal(Start.AddHours(-2), pricing.RefreshedAt);
        Assert.Equal(Start.AddHours(-3), pricing.CompletedAt);
    }

    /// <summary>Only skipped refreshes: fresh as of the skip, with no completion.</summary>
    [Fact]
    public async Task OnlySkippedRefreshesHaveNoCompletion()
    {
        await using var host = await RecurringWorkTestHost.CreateAsync(fixture);
        await host.SeedAsync(PricingRefresh(Guid.NewGuid(), "skipped", Start.AddHours(-1).AddMinutes(-1), Start.AddHours(-1)));

        var pricing = await host.Get<ICatalogPricingFreshness>().GetAsync(Cancellation);

        Assert.Equal((CatalogPricingFreshnessStatuses.Fresh, Start.AddHours(-1)), (pricing.Status, pricing.RefreshedAt!.Value));
        Assert.Null(pricing.CompletedAt);
    }

    /// <summary>A completed refresh without a finish time completes at its start, as freshness reads it.</summary>
    [Fact]
    public async Task ACompletionWithoutAFinishTimeUsesItsStart()
    {
        await using var host = await RecurringWorkTestHost.CreateAsync(fixture);
        await host.SeedAsync(PricingRefresh(Guid.NewGuid(), "completed", Start.AddHours(-30), null));

        var pricing = await host.Get<ICatalogPricingFreshness>().GetAsync(Cancellation);

        Assert.Equal(CatalogPricingFreshnessStatuses.Stale, pricing.Status);
        Assert.Equal(Start.AddHours(-30), pricing.RefreshedAt);
        Assert.Equal(Start.AddHours(-30), pricing.CompletedAt);
    }
}
