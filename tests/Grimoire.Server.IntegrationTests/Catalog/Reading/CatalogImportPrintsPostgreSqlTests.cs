using System.Data;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.Persistence;
using Grimoire.Server.Features.Catalog.Internal.Reading;
using Grimoire.Server.IntegrationTests.Catalog.DeckSupport;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using static Grimoire.Server.IntegrationTests.Catalog.DeckSupport.DeckCatalogTestHost;

namespace Grimoire.Server.IntegrationTests.Catalog.Reading;

/// <summary>
/// The collection import's set-based print resolution on the catalog fixture plus the deck
/// supplement: prints by identifier, prints by set code and collector number with the
/// deck-list key normalization, name and face-name matches, several prints under one key,
/// the readiness gate, bounded queries for 10,000 inputs, the existing reference hold used
/// with no Oracle cards, and the ManaBox CSV export's set names and rarities.
/// </summary>
[Collection(DeckCatalogPostgreSqlTestGroup.Name)]
public sealed class CatalogImportPrintsPostgreSqlTests(PostgreSqlFixture fixture)
{
    private static readonly Guid LightningBoltSld1638 = Guid.Parse("4f43c378-9e6a-4ece-9c24-5dc08c977746");
    private static readonly Guid LightningBoltSld1638Star = Guid.Parse("54199d7c-02f8-4ff0-9e43-e7bf66ef9715");
    private static readonly Guid LightningBoltSta105 = Guid.Parse("b14fae63-2e82-49c1-8e62-d84a65f27479");
    private static readonly Guid FireIceUma225 = Guid.Parse("3f822331-315e-4297-bb69-f1069032c6c5");
    private static readonly Guid DelverSld2367 = Guid.Parse("a808459c-f086-4cb6-a53e-4b9e196c1000");
    private static readonly Guid BlackLotus30a525 = Guid.Parse("983c1308-d81b-444f-9806-a9723b987af1");
    private static readonly Guid HollowLanternGlm12aLower = Guid.Parse("d0000000-0000-4000-8000-000000001031");
    private static readonly Guid HollowLanternGlm12aMixed = Guid.Parse("d0000000-0000-4000-8000-000000001032");
    private static readonly Guid HollowLanternGlm12aUpper = Guid.Parse("d0000000-0000-4000-8000-000000001033");
    private static readonly Guid Absent = Guid.Parse("00000000-dead-4000-8000-000000000000");

    [Fact]
    public async Task PrintsResolveByIdentifierWithTheirReferenceFields()
    {
        await using var host = await CreateAsync(fixture);

        var resolved = await ResolveAsync(host, [LightningBoltSta105, FireIceUma225, Absent], []);

        Assert.Equal(2, resolved.PrintsById.Count);
        Assert.False(resolved.PrintsById.ContainsKey(Absent));
        var bolt = resolved.PrintsById[LightningBoltSta105];
        Assert.Equal("Lightning Bolt", bolt.Name);
        Assert.Equal("STA", bolt.SetCode.ToUpperInvariant());
        Assert.Equal("105", bolt.CollectorNumber);
        Assert.True(bolt.IsNonfoilAvailable && bolt.IsFoilAvailable && bolt.IsEtchedAvailable);
        Assert.Empty(resolved.KeyMatches);
    }

    [Fact]
    public async Task MemorabiliaPrintsStillResolveByIdentifier()
    {
        await using var host = await CreateAsync(fixture);

        // Unlike deck-list hints, an import takes any MTG print, as a manual create does.
        var resolved = await ResolveAsync(host, [BlackLotus30a525], []);

        Assert.True(resolved.PrintsById.ContainsKey(BlackLotus30a525));
    }

    [Theory]
    [InlineData("SLD", "1638", "Lightning Bolt")]
    [InlineData("sld", "1638", "lightning bolt")]
    [InlineData(" Sld ", " #1638 ", "  LIGHTNING   bolt ")]
    public async Task AKeyResolvesItsPrintWithTheDeckListNormalization(string setCode, string collectorNumber, string name)
    {
        await using var host = await CreateAsync(fixture);

        var resolved = await ResolveAsync(host, [], [new CatalogImportPrintKey(setCode, collectorNumber, name)]);

        var match = Assert.Single(Assert.Single(resolved.KeyMatches));
        Assert.Equal(LightningBoltSld1638, match.Print.Id);
        Assert.True(match.NameMatches);
    }

    [Fact]
    public async Task AStarredCollectorNumberIsItsOwnKey()
    {
        await using var host = await CreateAsync(fixture);

        var resolved = await ResolveAsync(host, [], [new CatalogImportPrintKey("SLD", "1638★", "Lightning Bolt")]);

        Assert.Equal(LightningBoltSld1638Star, Assert.Single(Assert.Single(resolved.KeyMatches)).Print.Id);
    }

    [Theory]
    [InlineData("UMA", "225", "Fire // Ice", FireIce)]
    [InlineData("UMA", "225", "Fire / Ice", FireIce)]
    [InlineData("UMA", "225", "ice", FireIce)]
    [InlineData("SLD", "2367", "Insectile Aberration", Delver)]
    [InlineData("SLD", "2367", "Delver of Secrets", Delver)]
    public async Task OracleAndFaceNamesMatch(string setCode, string collectorNumber, string name, string printKey)
    {
        await using var host = await CreateAsync(fixture);
        var expected = printKey == FireIce ? FireIceUma225 : DelverSld2367;

        var resolved = await ResolveAsync(host, [], [new CatalogImportPrintKey(setCode, collectorNumber, name)]);

        var match = Assert.Single(Assert.Single(resolved.KeyMatches));
        Assert.Equal(expected, match.Print.Id);
        Assert.True(match.NameMatches);
    }

    [Theory]
    [InlineData("Counterspell")]
    [InlineData("Fire//Ice")]
    [InlineData("")]
    public async Task AKeyWhoseNameDiffersStillReturnsThePrintUnmatched(string name)
    {
        await using var host = await CreateAsync(fixture);

        var resolved = await ResolveAsync(host, [], [new CatalogImportPrintKey("UMA", "225", name)]);

        var match = Assert.Single(Assert.Single(resolved.KeyMatches));
        Assert.Equal(FireIceUma225, match.Print.Id);
        Assert.False(match.NameMatches);
    }

    [Fact]
    public async Task SeveralPrintsUnderOneKeyAreAllReturnedInIdentifierOrder()
    {
        await using var host = await CreateAsync(fixture);

        var resolved = await ResolveAsync(host, [], [new CatalogImportPrintKey("glm", "12A", "Hollow Lantern")]);

        Assert.Equal(
            [HollowLanternGlm12aLower, HollowLanternGlm12aMixed, HollowLanternGlm12aUpper],
            Assert.Single(resolved.KeyMatches).Select(static match => match.Print.Id));
    }

    [Theory]
    [InlineData("NOPE", "1638")]
    [InlineData("SLD", "999999")]
    [InlineData("SLD", "")]
    [InlineData("", "1638")]
    [InlineData("SL\0D", "1638")]
    public async Task AnUnmatchedOrIncompleteKeyHasNoMatches(string setCode, string collectorNumber)
    {
        await using var host = await CreateAsync(fixture);

        var resolved = await ResolveAsync(host, [], [new CatalogImportPrintKey(setCode, collectorNumber, "Lightning Bolt")]);

        Assert.Empty(Assert.Single(resolved.KeyMatches));
    }

    [Fact]
    public async Task KeyMatchesFollowRequestOrderIncludingRepeats()
    {
        await using var host = await CreateAsync(fixture);

        var resolved = await ResolveAsync(host, [],
        [
            new CatalogImportPrintKey("UMA", "225", "Fire // Ice"),
            new CatalogImportPrintKey("NOPE", "1", "Nothing"),
            new CatalogImportPrintKey("SLD", "1638", "Lightning Bolt"),
            new CatalogImportPrintKey("UMA", "225", "Counterspell")
        ]);

        Assert.Equal(4, resolved.KeyMatches.Count);
        Assert.Equal(FireIceUma225, Assert.Single(resolved.KeyMatches[0]).Print.Id);
        Assert.Empty(resolved.KeyMatches[1]);
        Assert.Equal(LightningBoltSld1638, Assert.Single(resolved.KeyMatches[2]).Print.Id);
        Assert.False(Assert.Single(resolved.KeyMatches[3]).NameMatches);
    }

    [Fact]
    public async Task NoInputsRunNoQuery()
    {
        await using var host = await CreateAsync(fixture);
        await WarmReadinessAsync(host);
        await using var connection = await host.DataSource.OpenConnectionAsync(TestContext.Current.CancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(TestContext.Current.CancellationToken);

        using var counter = new NpgsqlCommandCounter();
        var result = await Lookup(host).ResolveForImportAsync([], [], transaction, TestContext.Current.CancellationToken);

        var resolved = Assert.IsType<CatalogImportPrintResolution.Resolved>(result);
        Assert.Empty(resolved.PrintsById);
        Assert.Empty(resolved.KeyMatches);
        Assert.Equal(0, counter.Count);
    }

    [Fact]
    public async Task TenThousandInputsResolveWithTwoQueriesAndTheSameOutcomesAsEachAlone()
    {
        await using var host = await CreateAsync(fixture);
        Guid[] idVariants = [LightningBoltSld1638, FireIceUma225, Absent, HollowLanternGlm12aUpper];
        CatalogImportPrintKey[] keyVariants =
        [
            new("SLD", "1638", "Lightning Bolt"),
            new("uma", "#225", "ice"),
            new("GLM", "12a", "Hollow Lantern"),
            new("NOPE", "1", "Nothing"),
            new("UMA", "225", "Counterspell")
        ];
        var ids = Enumerable.Range(0, 10_000).Select(index => idVariants[index % idVariants.Length]).ToArray();
        var keys = Enumerable.Range(0, 10_000).Select(index => keyVariants[index % keyVariants.Length]).ToArray();
        await WarmReadinessAsync(host);

        CatalogImportPrintResolution.Resolved all;
        await using (var connection = await host.DataSource.OpenConnectionAsync(TestContext.Current.CancellationToken))
        await using (var transaction = await connection.BeginTransactionAsync(TestContext.Current.CancellationToken))
        {
            using var counter = new NpgsqlCommandCounter();
            all = Assert.IsType<CatalogImportPrintResolution.Resolved>(
                await Lookup(host).ResolveForImportAsync(ids, keys, transaction, TestContext.Current.CancellationToken));
            Assert.Equal(2, counter.Count);
        }

        Assert.Equal(10_000, all.KeyMatches.Count);
        for (var variant = 0; variant < keyVariants.Length; variant++)
        {
            var alone = Assert.Single((await ResolveAsync(host, [], [keyVariants[variant]])).KeyMatches);
            for (var index = variant; index < keys.Length; index += keyVariants.Length)
            {
                Assert.Equal(alone, all.KeyMatches[index]);
            }
        }

        Assert.Equal(3, all.PrintsById.Count);
    }

    [Theory]
    [InlineData(CatalogState.Absent)]
    [InlineData(CatalogState.Incompatible)]
    [InlineData(CatalogState.NotReady)]
    public async Task AnUnavailableCatalogIsNotSyncedAndRunsNoQuery(CatalogState state)
    {
        await using var host = await CreateAsync(fixture, new FakeCatalogReadiness(state));
        await using var connection = await host.DataSource.OpenConnectionAsync(TestContext.Current.CancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(TestContext.Current.CancellationToken);

        using var counter = new NpgsqlCommandCounter();
        var result = await Lookup(host).ResolveForImportAsync(
            [LightningBoltSld1638],
            [new CatalogImportPrintKey("SLD", "1638", "Lightning Bolt")],
            transaction,
            TestContext.Current.CancellationToken);

        Assert.IsType<CatalogImportPrintResolution.CatalogNotSynced>(result);
        Assert.Equal(0, counter.Count);
    }

    [Fact]
    public async Task ACatalogThatIsNotGenerallyReadyIsNotSynced()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await (await CreateAsync(fixture)).DisposeAsync();
        await fixture.SetLatestImportReadyAsync(ready: false, cancellationToken);
        try
        {
            await using var host = await CreateAsync(fixture);
            Assert.False((await host.Readiness.GetAsync(cancellationToken)).GeneralReady);

            Assert.IsType<CatalogImportPrintResolution.CatalogNotSynced>(await ResolveRawAsync(host, [LightningBoltSld1638], []));
        }
        finally
        {
            await fixture.SetLatestImportReadyAsync(ready: true, cancellationToken);
        }
    }

    [Fact]
    public async Task TheExistingReferenceHoldWorksWithNoOracleCards()
    {
        await using var host = await CreateAsync(fixture);
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var connection = await host.DataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        var locks = await host.Resolver.LockReferencesAsync([], [LightningBoltSld1638, FireIceUma225, Absent], transaction, cancellationToken);

        Assert.Empty(locks.MissingOracleCardIds);
        Assert.Equal([Absent], locks.MissingPrintIds);
        await transaction.RollbackAsync(cancellationToken);
    }

    [Theory]
    [InlineData("game")]
    [InlineData("provider")]
    public async Task APrintOfAnotherGameOrProviderIsNotACandidate(string column)
    {
        await using var host = await CreateAsync(fixture);
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var connection = new NpgsqlConnection(fixture.AdminConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var update = new NpgsqlCommand(
            $"UPDATE public.catalog_prints SET {column} = 'other' WHERE id = @id",
            connection,
            transaction))
        {
            update.Parameters.AddWithValue("id", LightningBoltSta105);
            Assert.Equal(1, await update.ExecuteNonQueryAsync(cancellationToken));
        }

        var resolved = Assert.IsType<CatalogImportPrintResolution.Resolved>(await Lookup(host).ResolveForImportAsync(
            [LightningBoltSta105, FireIceUma225],
            [new CatalogImportPrintKey("STA", "105", "Lightning Bolt")],
            transaction,
            cancellationToken));

        Assert.Equal([FireIceUma225], resolved.PrintsById.Keys);
        Assert.Empty(Assert.Single(resolved.KeyMatches));
        await transaction.RollbackAsync(cancellationToken);
    }

    [Fact]
    public async Task TheHoldReportsAPrintRemovedAfterResolution()
    {
        await using var host = await CreateAsync(fixture);
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var connection = new NpgsqlConnection(fixture.AdminConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        var resolved = Assert.IsType<CatalogImportPrintResolution.Resolved>(await Lookup(host).ResolveForImportAsync(
            [LightningBoltSta105, FireIceUma225], [], transaction, cancellationToken));
        Assert.Equal(2, resolved.PrintsById.Count);

        await using (var delete = new NpgsqlCommand("DELETE FROM public.catalog_prints WHERE id = @id", connection, transaction))
        {
            delete.Parameters.AddWithValue("id", LightningBoltSta105);
            Assert.Equal(1, await delete.ExecuteNonQueryAsync(cancellationToken));
        }

        var locks = await host.Resolver.LockReferencesAsync([], resolved.PrintsById.Keys.ToArray(), transaction, cancellationToken);

        Assert.Equal([LightningBoltSta105], locks.MissingPrintIds);
        await transaction.RollbackAsync(cancellationToken);
    }

    [Fact]
    public async Task TheFixturePrintIdentifiersAreTheirScryfallIdentifiers()
    {
        await using var host = await CreateAsync(fixture);
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var connection = new NpgsqlConnection(fixture.AdminConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            SELECT count(*),
                   count(*) FILTER (WHERE payload ->> 'id' IS DISTINCT FROM id::text)
            FROM public.catalog_prints
            """,
            connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        Assert.True(await reader.ReadAsync(cancellationToken));

        Assert.True(reader.GetInt64(0) > 0);
        Assert.Equal(0, reader.GetInt64(1));
    }

    /// <summary>
    /// The ManaBox CSV export's labels (design, ManaBox CSV Export): each requested MTG Scryfall
    /// print's set name and rarity; an id the catalog does not hold is absent.
    /// </summary>
    [Fact]
    public async Task ExportLabelsAnswerEachPrintsSetNameAndRarity()
    {
        await using var host = await CreateAsync(fixture);

        var labels = await ExportLabelsAsync(host, [LightningBoltSta105, FireIceUma225, Absent, LightningBoltSta105]);

        Assert.Equal(
            new Dictionary<Guid, CatalogPrintExportLabels>
            {
                [LightningBoltSta105] = new(LightningBoltSta105, "Strixhaven Mystical Archive", "rare"),
                [FireIceUma225] = new(FireIceUma225, "Ultimate Masters", "common")
            },
            labels);
    }

    /// <summary>
    /// The labels are read on the caller's transaction, so its uncommitted changes show: a print
    /// whose rarity it cleared answers a null rarity, and a print it made non-MTG is absent.
    /// </summary>
    [Fact]
    public async Task ExportLabelsReadTheCallersTransaction()
    {
        await using var host = await CreateAsync(fixture);
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var connection = new NpgsqlConnection(fixture.AdminConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var update = new NpgsqlCommand(
            """
            UPDATE public.catalog_prints SET rarity = NULL WHERE id = @bolt;
            UPDATE public.catalog_prints SET game = 'other' WHERE id = @fire_ice;
            """,
            connection,
            transaction))
        {
            update.Parameters.AddWithValue("bolt", LightningBoltSta105);
            update.Parameters.AddWithValue("fire_ice", FireIceUma225);
            await update.ExecuteNonQueryAsync(cancellationToken);
        }

        var labels = await Lookup(host).GetExportLabelsAsync([LightningBoltSta105, FireIceUma225], transaction, cancellationToken);

        Assert.Equal(new CatalogPrintExportLabels(LightningBoltSta105, "Strixhaven Mystical Archive", null), Assert.Single(labels).Value);
        await transaction.RollbackAsync(cancellationToken);
    }

    [Fact]
    public async Task NoExportLabelsRequestedRunNoQuery()
    {
        await using var host = await CreateAsync(fixture);
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var connection = await host.DataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        using var counter = new NpgsqlCommandCounter();
        var labels = await Lookup(host).GetExportLabelsAsync([], transaction, cancellationToken);

        Assert.Empty(labels);
        Assert.Equal(0, counter.Count);
    }

    /// <summary>2,000 ids take the same number of queries as 2.</summary>
    [Fact]
    public async Task TwoThousandExportLabelIdsTakeAsManyQueriesAsTwo()
    {
        await using var host = await CreateAsync(fixture);
        var cancellationToken = TestContext.Current.CancellationToken;
        var many = Enumerable.Range(0, 2_000)
            .Select(static index => index < 2 ? (index == 0 ? LightningBoltSta105 : FireIceUma225) : Guid.NewGuid())
            .ToArray();

        async Task<(int Queries, int Labels)> CountAsync(Guid[] ids)
        {
            await using var connection = await host.DataSource.OpenConnectionAsync(cancellationToken);
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
            using var counter = new NpgsqlCommandCounter();
            var labels = await Lookup(host).GetExportLabelsAsync(ids, transaction, cancellationToken);
            return (counter.Count, labels.Count);
        }

        var two = await CountAsync([LightningBoltSta105, FireIceUma225]);
        var thousands = await CountAsync(many);

        Assert.Equal((1, 2), two);
        Assert.Equal(two, thousands);
    }

    /// <summary>The labels have no readiness gate: they answer while the catalog is not generally ready.</summary>
    [Theory]
    [InlineData(CatalogState.Absent)]
    [InlineData(CatalogState.Incompatible)]
    [InlineData(CatalogState.NotReady)]
    public async Task ExportLabelsAnswerWhileTheCatalogIsNotReady(CatalogState state)
    {
        await using var host = await CreateAsync(fixture, new FakeCatalogReadiness(state));

        var labels = await ExportLabelsAsync(host, [LightningBoltSta105]);

        Assert.Equal("rare", Assert.Single(labels).Value.Rarity);
    }

    [Fact]
    public async Task ExportLabelsAnswerWhenTheLatestImportIsNotGenerallyReady()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await (await CreateAsync(fixture)).DisposeAsync();
        await fixture.SetLatestImportReadyAsync(ready: false, cancellationToken);
        try
        {
            await using var host = await CreateAsync(fixture);
            Assert.False((await host.Readiness.GetAsync(cancellationToken)).GeneralReady);

            Assert.Equal("Strixhaven Mystical Archive", Assert.Single(await ExportLabelsAsync(host, [LightningBoltSta105])).Value.SetName);
        }
        finally
        {
            await fixture.SetLatestImportReadyAsync(ready: true, cancellationToken);
        }
    }

    [Fact]
    public void ImportQueriesConsiderOnlyMtgScryfallPrints()
    {
        foreach (var sql in new[] { CatalogPrintLookup.ImportByIdSql, CatalogPrintLookup.ImportByKeySql, CatalogPrintLookup.ExportLabelsSql })
        {
            Assert.Contains("p.game = 'mtg'", sql, StringComparison.Ordinal);
            Assert.Contains("p.provider = 'scryfall'", sql, StringComparison.Ordinal);
            Assert.DoesNotContain("FOR KEY SHARE", sql, StringComparison.Ordinal);
        }
    }

    private const string FireIce = "fire-ice";
    private const string Delver = "delver";

    /// <summary>Reads readiness once so the counted region holds only resolution queries.</summary>
    private static async Task WarmReadinessAsync(DeckCatalogTestHost host)
    {
        await ResolveRawAsync(host, [], []);
    }

    private static CatalogPrintLookup Lookup(DeckCatalogTestHost host)
    {
        return new CatalogPrintLookup(UnusedContextFactory.Instance, host.Readiness);
    }

    private static async Task<CatalogImportPrintResolution.Resolved> ResolveAsync(
        DeckCatalogTestHost host,
        IReadOnlyCollection<Guid> ids,
        IReadOnlyList<CatalogImportPrintKey> keys)
    {
        return Assert.IsType<CatalogImportPrintResolution.Resolved>(await ResolveRawAsync(host, ids, keys));
    }

    /// <summary>Resolves on a fresh read-only repeatable-read transaction, as a preview does.</summary>
    private static async Task<CatalogImportPrintResolution> ResolveRawAsync(
        DeckCatalogTestHost host,
        IReadOnlyCollection<Guid> ids,
        IReadOnlyList<CatalogImportPrintKey> keys)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var connection = await host.DataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        await using (var readOnly = new NpgsqlCommand("SET TRANSACTION READ ONLY", connection, transaction))
        {
            await readOnly.ExecuteNonQueryAsync(cancellationToken);
        }

        var result = await Lookup(host).ResolveForImportAsync(ids, keys, transaction, cancellationToken);
        await transaction.RollbackAsync(cancellationToken);
        return result;
    }

    /// <summary>Reads the export labels on a fresh read-only repeatable-read transaction, as an export does.</summary>
    private static async Task<IReadOnlyDictionary<Guid, CatalogPrintExportLabels>> ExportLabelsAsync(
        DeckCatalogTestHost host,
        IReadOnlyCollection<Guid> ids)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var connection = await host.DataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        await using (var readOnly = new NpgsqlCommand("SET TRANSACTION READ ONLY", connection, transaction))
        {
            await readOnly.ExecuteNonQueryAsync(cancellationToken);
        }

        var labels = await Lookup(host).GetExportLabelsAsync(ids, transaction, cancellationToken);
        await transaction.RollbackAsync(cancellationToken);
        return labels;
    }

    /// <summary>The import resolution never opens a catalog context; any use is a test failure.</summary>
    private sealed class UnusedContextFactory : IDbContextFactory<CatalogDbContext>
    {
        public static readonly UnusedContextFactory Instance = new();

        public CatalogDbContext CreateDbContext()
        {
            throw new InvalidOperationException("Import resolution must not open a catalog context.");
        }
    }
}
