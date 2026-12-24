using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Collection.Contracts;
using Grimoire.Server.Features.Collection.Internal.Mutation;
using Grimoire.Server.Features.Collection.Internal.Reading;
using Grimoire.Server.Infrastructure.Diagnostics;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using static Grimoire.Server.IntegrationTests.Collection.CollectionTestDatabase;

namespace Grimoire.Server.IntegrationTests.Collection;

/// <summary>
/// The collection reads and the Catalog contracts behind them against PostgreSQL 16:
/// grouping and both orders, the list meta, the item read, the published reader and
/// owned-copy counts, <c>CatalogPrintLookup</c>'s key-share lock and filters, valuation
/// inputs, and pricing freshness.
/// </summary>
[Collection(CollectionDomainPostgreSqlTestGroup.Name)]
public sealed class CollectionReadPostgreSqlTests(PostgreSqlFixture fixture)
{
    private const string Locale = DisplayLocales.EnglishUnitedStates;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ListGroupsCopiesAndOrdersByNameThenByValue()
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        var other = await database.AddOwnerAsync(Cancellation);
        var cheap = await database.InsertCopiesAsync(owner, 2, Cancellation, printId: P1);
        await database.InsertCopiesAsync(owner, 2, Cancellation, collectorNumber: "162", printId: P2, condition: "mint");
        var unknown = await database.InsertCopiesAsync(owner, 1, Cancellation, printId: P1, finish: "unknown");
        var noted = await database.InsertCopiesAsync(owner, 1, Cancellation, game: "pokemon", name: "abra", setCode: null, collectorNumber: null, finish: "foil", notes: "Note");
        await database.InsertCopiesAsync(owner, 1, Cancellation, game: "pokemon", name: "abra", setCode: null, collectorNumber: null, finish: "foil", notes: "note");
        await database.InsertCopiesAsync(other, 4, Cancellation, printId: P1);
        var reads = database.Reads();

        var byName = await reads.ListAsync(owner, CollectionSort.NameIdentity, Locale, Cancellation);
        var byValue = await reads.ListAsync(owner, CollectionSort.ValueDesc, Locale, Cancellation);

        Assert.Equal(5, byName.Cards.Count);
        Assert.Equal("abra", byName.Cards[0].Name);
        Assert.Equal(noted[0], byName.Cards.Single(card => card.Notes == "Note").Id);
        var cheapGroup = byName.Cards.Single(card => card.CatalogPrintId == P1 && card.Finish == CollectionFinish.Nonfoil);
        Assert.Equal((cheap.Select(static id => id.ToString()).Min(StringComparer.Ordinal), 2), (cheapGroup.Id.ToString(), cheapGroup.CopyCount));
        Assert.Equal((1.50m, 3.0000m), (cheapGroup.UnitPriceUsd!.Value, cheapGroup.EstimatedValueUsd!.Value));
        Assert.Equal(CollectionValuationStatus.MissingFinish, byName.Cards.Single(card => card.Id == unknown[0]).ValuationStatus);

        Assert.Equal([(P2, 4.4000m), (P1, 3.0000m)], byValue.Cards.Take(2).Select(static card => (card.CatalogPrintId!.Value, card.EstimatedValueUsd!.Value)));
        Assert.All(byValue.Cards.Skip(2), static card => Assert.Null(card.EstimatedValueUsd));
        Assert.Equal(CollectionSort.ValueDesc, byValue.Meta.Sort);

        var stats = byName.Meta.Stats;
        Assert.Equal((7.4000m, 7, 5, 2, 2, 1, 2), (stats.TotalValueUsd!.Value, stats.TotalCopies, stats.UniqueCards, stats.DifferentCards, stats.PricedGroups, stats.MissingFinishGroups, stats.MissingPriceGroups));
        Assert.NotNull(stats.TotalValueUsdDisplay);
        Assert.Equal(CollectionPricingStatus.Missing, byName.Meta.Pricing.Status);
        Assert.Null(byName.Meta.Pricing.RefreshedAt);
    }

    /// <summary>
    /// One Oracle card in two prints, one of them in foil and nonfoil, and a manual Pokemon card
    /// in two conditions under two spellings: five groups, two cards, from the list's one
    /// collection statement.
    /// </summary>
    [Fact]
    public async Task CountDifferentCards()
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        var other = await database.AddOwnerAsync(Cancellation);
        await database.InsertCopiesAsync(owner, 2, Cancellation, printId: P1);
        await database.InsertCopiesAsync(owner, 1, Cancellation, printId: P1, finish: "foil");
        await database.InsertCopiesAsync(owner, 1, Cancellation, collectorNumber: "162", printId: P2);
        await database.InsertCopiesAsync(owner, 1, Cancellation, game: "pokemon", name: "Abra", setCode: null, collectorNumber: null);
        await database.InsertCopiesAsync(owner, 1, Cancellation, game: "pokemon", name: "abra", setCode: null, collectorNumber: null, condition: "damaged");
        await database.InsertCopiesAsync(other, 1, Cancellation, name: "Counterspell", collectorNumber: "55", printId: P3);
        database.ClearStatements();

        var stats = (await database.Reads().ListAsync(owner, CollectionSort.NameIdentity, Locale, Cancellation)).Meta.Stats;

        Assert.Equal((5, 2), (stats.UniqueCards, stats.DifferentCards));
        Assert.Single(database.Statements);
    }

    /// <summary>A corrected condition joins a group to another of the same print: one group fewer, the same cards.</summary>
    [Fact]
    public async Task KeepTheCountOfDifferentCardsWhenAConditionIsCorrected()
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        await database.InsertCopiesAsync(owner, 2, Cancellation, printId: P1);
        var damaged = await database.InsertCopiesAsync(owner, 1, Cancellation, printId: P1, condition: "damaged");
        await database.InsertCopiesAsync(owner, 1, Cancellation, name: "Counterspell", collectorNumber: "55", printId: P3);
        var before = (await database.Reads().ListAsync(owner, CollectionSort.NameIdentity, Locale, Cancellation)).Meta.Stats;

        Assert.IsType<CollectionMutationOutcome.Succeeded>(await database.Mutations().UpdateAsync(
            owner,
            damaged[0],
            CollectionTestDatabase.Json("""{"condition":"near_mint"}"""),
            DiagnosticEvents.CollectionBrowserTransport,
            Locale,
            Cancellation));
        var after = (await database.Reads().ListAsync(owner, CollectionSort.NameIdentity, Locale, Cancellation)).Meta.Stats;

        Assert.Equal((3, 2), (before.UniqueCards, before.DifferentCards));
        Assert.Equal((2, 2), (after.UniqueCards, after.DifferentCards));
    }

    [Fact]
    public async Task PricingFreshnessFollowsTheLatestSuccessfulRefresh()
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        var now = database.Catalog.Clock.Now;

        Assert.Equal(CatalogPricingFreshnessStatuses.Missing, (await database.Pricing.GetAsync(Cancellation)).Status);

        await InsertPricingRefreshAsync(database, now.AddHours(-30), "completed");
        var stale = await database.Pricing.GetAsync(Cancellation);
        await InsertPricingRefreshAsync(database, now.AddHours(-1), "completed");
        await InsertPricingRefreshAsync(database, now.AddMinutes(-1), "failed");
        var fresh = await database.Pricing.GetAsync(Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        var meta = (await database.Reads().ListAsync(owner, CollectionSort.NameIdentity, Locale, Cancellation)).Meta;

        Assert.Equal(CatalogPricingFreshnessStatuses.Stale, stale.Status);
        Assert.Equal(CatalogPricingFreshnessStatuses.Fresh, fresh.Status);
        Assert.Equal(Seconds(now.AddHours(-1).AddMinutes(1)), fresh.RefreshedAt);
        Assert.Equal((CollectionPricingStatus.Fresh, fresh.RefreshedAt), (meta.Pricing.Status, meta.Pricing.RefreshedAt));
        Assert.NotNull(meta.Pricing.RefreshedAtDisplay);
        Assert.Equal((0m, 0, 0), (meta.Stats.TotalValueUsd!.Value, meta.Stats.UniqueCards, meta.Stats.DifferentCards));
    }

    [Fact]
    public async Task GetKeepsTheRequestedIdAndCarriesThePrint()
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        var other = await database.AddOwnerAsync(Cancellation);
        var ids = await database.InsertCopiesAsync(owner, 3, Cancellation, printId: P3, finish: "etched");
        var manual = await database.InsertCopiesAsync(owner, 1, Cancellation, game: "pokemon", name: "Pika", setCode: null, collectorNumber: null, finish: "foil");
        var theirs = await database.InsertCopiesAsync(other, 1, Cancellation, printId: P1);
        var reads = database.Reads();

        var item = await reads.GetAsync(owner, ids[2], Locale, Cancellation);
        var manualItem = await reads.GetAsync(owner, manual[0], Locale, Cancellation);

        Assert.NotNull(item);
        Assert.Equal((ids[2], 3), (item.Card.Id, item.Card.CopyCount));
        Assert.Equal(CollectionValuationStatus.MissingPrice, item.Card.ValuationStatus);
        Assert.Equal((OracleB, "Legends"), (item.Print!.OracleCardId, item.Print.SetName));
        Assert.Equal([CollectionFinish.Nonfoil, CollectionFinish.Foil, CollectionFinish.Etched], item.Print.AvailableFinishes);
        Assert.Equal(CollectionFinish.Nonfoil, item.Print.DefaultFinish);
        Assert.Null(manualItem!.Print);
        Assert.Null(await reads.GetAsync(owner, theirs[0], Locale, Cancellation));
        Assert.Null(await reads.GetAsync(owner, Guid.NewGuid(), Locale, Cancellation));
    }

    [Fact]
    public async Task ReaderReturnsGroupsAndAggregatesOrUnavailable()
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        await database.InsertCopiesAsync(owner, 2, Cancellation, printId: P2);

        var available = Assert.IsType<CollectionReadResult.Available>(await database.Reader().ReadAsync(owner, Cancellation));
        var unavailable = await database.Reader(new FixedStateProbe(CollectionState.Incompatible)).ReadAsync(owner, Cancellation);

        var group = Assert.Single(available.Groups);
        Assert.Equal((P2, "nonfoil", 2, 4.00m, "priced"), (group.CatalogPrintId!.Value, group.Finish, group.CopyCount, group.EstimatedValueUsd!.Value, group.ValuationStatus));
        Assert.Equal((4.00m, 2), (available.Aggregates.TotalValueUsd, available.Aggregates.TotalCopies));
        Assert.Equal(CollectionState.Incompatible, Assert.IsType<CollectionReadResult.Unavailable>(unavailable).State);
    }

    /// <summary>
    /// Owned quantities by Oracle card: every owned copy of every print
    /// of the Oracle card, across finishes (<c>unknown</c> and foil included), conditions, and
    /// notes; print-less copies and other owners excluded; <c>0</c> for a requested card
    /// without copies.
    /// </summary>
    [Fact]
    public async Task OwnedCopyCountsSumEveryPrintOfTheOracleCard()
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        var other = await database.AddOwnerAsync(Cancellation);
        await database.InsertCopiesAsync(owner, 2, Cancellation, printId: P1);
        await database.InsertCopiesAsync(owner, 1, Cancellation, printId: P1, finish: "foil", notes: "x");
        await database.InsertCopiesAsync(owner, 3, Cancellation, printId: P2, condition: "damaged");
        await database.InsertCopiesAsync(owner, 1, Cancellation, printId: P2, finish: "unknown");
        await database.InsertCopiesAsync(owner, 5, Cancellation, printId: null);
        await database.InsertCopiesAsync(other, 7, Cancellation, printId: P3);
        var missing = Guid.NewGuid();
        var counts = database.Counts();

        var result = Assert.IsType<CollectionOwnedCopyCountsResult.Available>(
            await counts.GetOwnedCopyCountsAsync(owner, [OracleA, OracleB, missing, OracleA], Cancellation));
        database.ClearStatements();
        var empty = Assert.IsType<CollectionOwnedCopyCountsResult.Available>(await counts.GetOwnedCopyCountsAsync(owner, [], Cancellation));
        var unavailable = await database.Counts(new FixedStateProbe(CollectionState.Absent)).GetOwnedCopyCountsAsync(owner, [OracleA], Cancellation);

        Assert.Equal(new Dictionary<Guid, int> { [OracleA] = 7, [OracleB] = 0, [missing] = 0 }, result.Counts);
        Assert.Empty(empty.Counts);
        Assert.Empty(database.Statements);
        Assert.Equal(CollectionState.Absent, Assert.IsType<CollectionOwnedCopyCountsResult.Unavailable>(unavailable).State);
    }

    // Catalog contracts.

    [Fact]
    public async Task PrintLookupKeyShareBlocksADeleteUntilCommit()
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        await using var context = await database.Contexts.CreateDbContextAsync(Cancellation);
        await using var transaction = await context.Database.BeginTransactionAsync(Cancellation);

        var print = await database.Prints.ResolveForReferenceAsync(P2, transaction.GetDbTransaction(), Cancellation);
        var delete = Background(() => database.Catalog.ExecuteAsync($"DELETE FROM public.catalog_prints WHERE id = '{P2}'", Cancellation));
        await database.WaitForLockWaitersAsync(1, "public.catalog_prints", Cancellation);
        Assert.False(delete.IsCompleted);
        await transaction.CommitAsync(Cancellation);
        await delete;

        Assert.Equal(
            new CatalogPrintReference(P2, "Lightning Bolt", "LDG", "162", true, false, false, OracleA),
            print);
        Assert.Equal(0L, await database.Catalog.ScalarAsync<long>($"SELECT count(*) FROM public.catalog_prints WHERE id = '{P2}'", Cancellation));
    }

    [Theory]
    [InlineData("game")]
    [InlineData("provider")]
    public async Task PrintLookupIgnoresANonMagicOrNonScryfallPrint(string column)
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        await using var admin = await database.Catalog.OpenAdminAsync(Cancellation);
        await using (var disable = new NpgsqlCommand("ALTER TABLE public.catalog_prints DISABLE TRIGGER ALL", admin))
        {
            await disable.ExecuteNonQueryAsync(Cancellation);
        }

        await using (var change = new NpgsqlCommand(
            $"ALTER TABLE public.catalog_prints DROP CONSTRAINT IF EXISTS catalog_prints_{column}_check; UPDATE public.catalog_prints SET {column} = 'other' WHERE id = '{P1}'",
            admin))
        {
            await change.ExecuteNonQueryAsync(Cancellation);
        }

        await using var context = await database.Contexts.CreateDbContextAsync(Cancellation);
        await using var transaction = await context.Database.BeginTransactionAsync(Cancellation);

        Assert.Null(await database.Prints.ResolveForReferenceAsync(P1, transaction.GetDbTransaction(), Cancellation));
        Assert.NotNull(await database.Prints.ResolveForReferenceAsync(P2, transaction.GetDbTransaction(), Cancellation));
        Assert.Null(await database.Prints.ResolveForReferenceAsync(Guid.NewGuid(), transaction.GetDbTransaction(), Cancellation));
    }

    [Fact]
    public async Task ValuationInputsAnswerKnownPrintsOnly()
    {
        await using var database = await CreateAsync(fixture, Cancellation);

        var empty = await database.Prints.GetValuationInputsAsync([], Cancellation);
        var mixed = await database.Prints.GetValuationInputsAsync([P1, Guid.NewGuid(), P3, P1], Cancellation);

        Assert.Empty(empty);
        Assert.Equal([P1, P3], mixed.Keys.Order());
        Assert.Equal(
            new CatalogPrintValuationInputs(P1, 1.50m, 3.00m, null, true, true, false, OracleA, "Legends"),
            mixed[P1]);
        Assert.Equal(
            new CatalogPrintValuationInputs(P3, null, null, null, false, false, false, OracleB, "Legends"),
            mixed[P3]);
    }

    private static DateTimeOffset Seconds(DateTimeOffset instant) =>
        new(instant.UtcTicks - (instant.UtcTicks % TimeSpan.TicksPerSecond), TimeSpan.Zero);

    private static Task InsertPricingRefreshAsync(CollectionTestDatabase database, DateTimeOffset startedAt, string status)
    {
        var started = startedAt.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
        var finished = startedAt.AddMinutes(1).UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
        return database.Catalog.ExecuteAsync(
            $"""
            INSERT INTO public.catalog_pricing_refreshes
                (id, game, provider, dataset_type, status, started_at, finished_at, inserted_at, updated_at)
            VALUES ('{Guid.NewGuid()}', 'mtg', 'scryfall', 'default_cards', '{status}',
                    '{started}', '{finished}', '{started}', '{started}')
            """,
            Cancellation);
    }
}
