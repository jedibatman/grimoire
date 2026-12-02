using System.Diagnostics;
using System.Globalization;
using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Compilation;
using Grimoire.Server.Features.Catalog.Internal.DeckSupport;
using Grimoire.Server.Features.Catalog.Internal.RulesSupport;
using Grimoire.Server.IntegrationTests.Catalog.DeckSupport;
using Grimoire.Server.IntegrationTests.Persistence;
using static Grimoire.Server.IntegrationTests.Catalog.DeckSupport.DeckCatalogTestHost;

namespace Grimoire.Server.IntegrationTests.Catalog.RulesSupport;

/// <summary>
/// The per-card read's budget (report-engine-coverage design Decision 5: at most 100 ms at p95
/// once the manifest is loaded), measured in two parts that together are the read: the decision
/// and support for every card of the committed seed against the committed manifest, mapped
/// through the server's stored-payload facts path; and the one-card catalog transaction on the
/// deck catalog fixture. Explicit, so the default run and the gate skip them; run them on an
/// otherwise idle machine and record the figures in the design's Implementation Evidence.
/// </summary>
[Collection(DeckCatalogPostgreSqlTestGroup.Name)]
public sealed class CardRulesSupportBudgetTests(PostgreSqlFixture fixture)
{
    private const double BudgetMilliseconds = 100;

    [Fact(Explicit = true)]
    public void EveryCommittedSeedCardIsDecidedWithinTheBudget()
    {
        var manifest = SupportManifest.Parse(File.ReadLines(RulesSupportSeed.ManifestPath)).Manifest;
        Assert.True(manifest.IsAvailable);
        var taxonomy = CapabilityTaxonomy.Embedded;
        var rows = RulesSupportSeed.FirstPrintRows();

        // Warm the compiler and the taxonomy on a few cards first.
        foreach (var row in rows.Take(50))
        {
            Decide(row, manifest, taxonomy);
        }

        var timings = new double[rows.Count];
        for (var index = 0; index < rows.Count; index++)
        {
            var start = Stopwatch.GetTimestamp();
            Decide(rows[index], manifest, taxonomy);
            timings[index] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }

        Report("decision and support", timings);
    }

    [Fact(Explicit = true)]
    public async Task TheOneCardCatalogReadIsWithinTheBudget()
    {
        await using var host = await CreateAsync(fixture);
        var ids = (await host.CardsAsync(await OracleCardIdsAsync(host))).Cards.Keys.ToArray();
        var cancellationToken = TestContext.Current.CancellationToken;
        foreach (var id in ids.Take(20))
        {
            await host.Cards.GetRulesSupportCardAsync(id, cancellationToken);
        }

        var timings = new List<double>();
        for (var round = 0; round < 5; round++)
        {
            foreach (var id in ids)
            {
                var start = Stopwatch.GetTimestamp();
                Assert.IsType<CatalogRulesSupportCard.Found>(await host.Cards.GetRulesSupportCardAsync(id, cancellationToken));
                timings.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            }
        }

        Report("one-card catalog transaction", [.. timings]);
    }

    private static void Decide(CatalogDeckCards.CardRow row, SupportManifest manifest, CapabilityTaxonomy taxonomy)
    {
        var facts = RulesSupportFacts.From(CatalogDeckCards.Facts(row, legalitiesWithheld: false));
        CardRulesSupport.From(facts, CapabilityBundle.Decide(facts, manifest), "legal", taxonomy);
    }

    private static void Report(string part, double[] timings)
    {
        Array.Sort(timings);
        double At(double share) => timings[Math.Min(timings.Length - 1, (int)Math.Ceiling(share * timings.Length) - 1)];
        TestContext.Current.TestOutputHelper?.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"{part}: {timings.Length} reads, p50 {At(0.50):F3} ms, p95 {At(0.95):F3} ms, p99 {At(0.99):F3} ms, max {timings[^1]:F3} ms"));
        Assert.True(At(0.95) <= BudgetMilliseconds, $"{part} p95 {At(0.95):F3} ms exceeds {BudgetMilliseconds} ms.");
    }

    private static async Task<Guid[]> OracleCardIdsAsync(DeckCatalogTestHost host)
    {
        await using var connection = await host.DataSource.OpenConnectionAsync(TestContext.Current.CancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT id FROM public.catalog_oracle_cards";
        var ids = new List<Guid>();
        await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        while (await reader.ReadAsync(TestContext.Current.CancellationToken))
        {
            ids.Add(reader.GetGuid(0));
        }

        return [.. ids];
    }
}
