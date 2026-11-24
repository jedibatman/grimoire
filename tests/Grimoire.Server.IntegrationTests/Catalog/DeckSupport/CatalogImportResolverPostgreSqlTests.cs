using System.Text.Json;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.IntegrationTests.Persistence;
using Npgsql;
using static Grimoire.Server.IntegrationTests.Catalog.DeckSupport.DeckCatalogTestHost;

namespace Grimoire.Server.IntegrationTests.Catalog.DeckSupport;

/// <summary>
/// Exact local resolution of deck-list rows on the catalog fixture plus the deck supplement:
/// Oracle and face names, separator, case, and whitespace variants, complete print hints,
/// special cards on both paths, ordered ambiguity candidates, deterministic print choice, the
/// general-readiness gate, and a 1,000-row list resolved with two queries.
/// </summary>
[Collection(DeckCatalogPostgreSqlTestGroup.Name)]
public sealed class CatalogImportResolverPostgreSqlTests(PostgreSqlFixture fixture)
{
    private static readonly Guid LightningBolt = Guid.Parse("4457ed35-7c10-48c8-9776-456485fdf070");
    private static readonly Guid LightningBoltSld1638 = Guid.Parse("4f43c378-9e6a-4ece-9c24-5dc08c977746");
    private static readonly Guid FireIce = Guid.Parse("ae92942b-919c-4ea9-b693-85fcef765d5a");
    private static readonly Guid DelverTransform = Guid.Parse("edd531b9-f615-4399-8c8c-1c5e18c4acbf");
    private static readonly Guid EarthRumble = Guid.Parse("f04a7763-5fba-42e5-a45a-b3dc2daba902");
    private static readonly Guid EarthRumbleTla174 = Guid.Parse("62730505-56f1-4043-a8b9-4fb7bc508b47");
    private static readonly Guid LedgerClerk = Guid.Parse("60000000-0000-4000-8000-000000000001");
    private static readonly Guid LedgerClerkLowestSeven = Guid.Parse("00000001-0000-4000-8000-0000000000a1");
    private static readonly Guid AlphaCardOne = Guid.Parse("20000000-0000-0000-0000-000000000001");
    private static readonly Guid AlphaCardTwo = Guid.Parse("20000000-0000-0000-0000-000000000002");
    private static readonly Guid MirrorWardenLow = Guid.Parse("7fffffff-ffff-4fff-bfff-fffffffffffe");
    private static readonly Guid MirrorWardenHigh = Guid.Parse("80000000-0000-4000-8000-000000000002");
    private static readonly Guid Atraxa = Guid.Parse("7e6b9b59-cd68-4e3c-827b-38833c92d6eb");
    private static readonly Guid WearTear = Guid.Parse("9842734c-1eac-4509-a731-4c22017ae586");
    private static readonly Guid BalaGed = Guid.Parse("d2075f58-b0e9-4e85-b7e6-0523a27a1d5b");
    private static readonly Guid GloamGlimmer = Guid.Parse("d0000000-0000-4000-8000-000000000011");
    private static readonly Guid Glimmer = Guid.Parse("d0000000-0000-4000-8000-000000000012");
    private static readonly Guid TwinSentryWhite = Guid.Parse("d0000000-0000-4000-8000-000000000021");
    private static readonly Guid TwinSentryBlue = Guid.Parse("d0000000-0000-4000-8000-000000000022");
    private static readonly Guid HollowLantern = Guid.Parse("d0000000-0000-4000-8000-000000000031");
    private static readonly Guid HollowLanternUpperA = Guid.Parse("d0000000-0000-4000-8000-000000001033");
    private static readonly Guid EclatWarden = Guid.Parse("d0000000-0000-4000-8000-000000000061");
    private static readonly Guid Odysseus = Guid.Parse("60000000-0000-4000-8000-000000000003");

    [Theory]
    [InlineData("Lightning Bolt")]
    [InlineData("lightning bolt")]
    [InlineData("  LIGHTNING   bolt  ")]
    [InlineData("Lightning\tBolt")]
    public async Task AnExactOracleNameResolvesWithoutAPrintPreference(string name)
    {
        await using var host = await CreateAsync(fixture);

        var row = Assert.Single(await host.ResolvedRowsAsync(Row(name)));

        AssertResolved(row, LightningBolt, "Lightning Bolt", matchedByPrintHint: false);
        Assert.Null(row.CatalogPrintId);
        Assert.Empty(row.Warnings);
    }

    [Theory]
    [InlineData("Éclat Warden")]
    [InlineData("éclat warden")]
    [InlineData("ÉCLAT WARDEN")]
    [InlineData("  éCLAT   Warden ")]
    public async Task AnAccentedNameResolvesInAnyCase(string name)
    {
        await using var host = await CreateAsync(fixture);

        // The stored name starts with an uppercase accented letter, so PostgreSQL lower() must
        // lowercase it as the in-memory normalization lowercases the import name.
        AssertResolved(Assert.Single(await host.ResolvedRowsAsync(Row(name))), EclatWarden, "Éclat Warden", matchedByPrintHint: false);
    }

    [Theory]
    [InlineData("Fire // Ice")]
    [InlineData("Fire / Ice")]
    [InlineData("fire  //  ice")]
    [InlineData("FIRE \t/ ICE")]
    [InlineData("Fire")]
    [InlineData("ice")]
    public async Task SplitNamesResolveWithEitherSpacedSeparatorAndByFace(string name)
    {
        await using var host = await CreateAsync(fixture);

        AssertResolved(Assert.Single(await host.ResolvedRowsAsync(Row(name))), FireIce, "Fire // Ice", matchedByPrintHint: false);
    }

    [Theory]
    [InlineData("Fire//Ice")]
    [InlineData("Fire //Ice")]
    [InlineData("Fire/ Ice")]
    [InlineData("Fire /// Ice")]
    public async Task AnUnspacedOrTripleSeparatorIsNotRewritten(string name)
    {
        await using var host = await CreateAsync(fixture);

        AssertUnresolved(Assert.Single(await host.ResolvedRowsAsync(Row(name))), matchedByPrintHint: false);
    }

    [Theory]
    [InlineData("Delver of Secrets // Insectile Aberration", "Delver of Secrets // Insectile Aberration")]
    [InlineData("Delver of Secrets / Insectile Aberration", "Delver of Secrets // Insectile Aberration")]
    [InlineData("Insectile Aberration", "Delver of Secrets // Insectile Aberration")]
    [InlineData("Wear / Tear", "Wear // Tear")]
    [InlineData("tear", "Wear // Tear")]
    [InlineData("Bala Ged Sanctuary", "Bala Ged Recovery // Bala Ged Sanctuary")]
    public async Task DoubleFacedAndSupplementSplitNamesResolve(string name, string oracleName)
    {
        await using var host = await CreateAsync(fixture);

        var row = Assert.Single(await host.ResolvedRowsAsync(Row(name)));

        Assert.Equal(DeckCatalogResolutionStatus.Resolved, row.Status);
        Assert.Equal(oracleName, row.OracleCard!.Name);
        Assert.Contains(row.OracleCard.Id, new[] { DelverTransform, WearTear, BalaGed });
    }

    [Fact]
    public async Task ArtSeriesAndMemorabiliaCardsNeverMatchByName()
    {
        await using var host = await CreateAsync(fixture);

        var rows = await host.ResolvedRowsAsync(
            Row("Delver of Secrets"),
            Row("Lightning Bolt"),
            Row("Atraxa, Praetors' Voice"),
            Row("Earth Rumble"),
            Row("Black Lotus"));

        // An art-series card shares its face name with the gameplay card; only the latter counts.
        AssertResolved(rows[0], DelverTransform, "Delver of Secrets // Insectile Aberration", matchedByPrintHint: false);
        AssertResolved(rows[1], LightningBolt, "Lightning Bolt", matchedByPrintHint: false);
        AssertResolved(rows[2], Atraxa, "Atraxa, Praetors' Voice", matchedByPrintHint: false);
        // One Earth Rumble concept comes from a memorabilia set; the other resolves alone.
        AssertResolved(rows[3], EarthRumble, "Earth Rumble", matchedByPrintHint: false);
        // Every Black Lotus concept is memorabilia.
        AssertUnresolved(rows[4], matchedByPrintHint: false);
    }

    [Theory]
    [InlineData("Lightning Bolt", "ASTX", "76")]
    [InlineData("Black Lotus", "30A", "525")]
    [InlineData("Atraxa, Praetors' Voice", "AMOM", "77")]
    [InlineData("Earth Rumble", "JTLA", "41")]
    [InlineData("Newmoon Herald", "AGLM", "1")]
    public async Task ArtSeriesAndMemorabiliaPrintsNeverMatchAPrintHint(string name, string setCode, string collectorNumber)
    {
        await using var host = await CreateAsync(fixture);

        AssertUnresolved(Assert.Single(await host.ResolvedRowsAsync(Row(name, setCode, collectorNumber))), matchedByPrintHint: true);
    }

    [Theory]
    [InlineData("SLD", "1638")]
    [InlineData("sld", "1638")]
    [InlineData(" Sld ", " #1638 ")]
    public async Task ACompletePrintHintResolvesTheConceptAndThePrint(string setCode, string collectorNumber)
    {
        await using var host = await CreateAsync(fixture);

        var row = Assert.Single(await host.ResolvedRowsAsync(Row("lightning bolt", setCode, collectorNumber)));

        AssertResolved(row, LightningBolt, "Lightning Bolt", matchedByPrintHint: true);
        Assert.Equal(LightningBoltSld1638, row.CatalogPrintId);
        Assert.Empty(row.Warnings);
    }

    [Fact]
    public async Task APrintHintResolvesThroughAFaceNameAndIgnoresTheMemorabiliaConcept()
    {
        await using var host = await CreateAsync(fixture);

        var row = Assert.Single(await host.ResolvedRowsAsync(Row("Earth Rumble", "TLA", "174")));

        AssertResolved(row, EarthRumble, "Earth Rumble", matchedByPrintHint: true);
        Assert.Equal(EarthRumbleTla174, row.CatalogPrintId);
    }

    [Theory]
    [InlineData("Counterspell", "SLD", "1638")]
    [InlineData("Lightning Bolt", "SLD", "999999")]
    [InlineData("Lightning Bolt", "NOPE", "1638")]
    public async Task APrintHintWhoseCardHasAnotherNameOrNoPrintIsUnresolved(string name, string setCode, string collectorNumber)
    {
        await using var host = await CreateAsync(fixture);

        // No fallback to the name: a row with a complete hint resolves by that hint or not at all.
        AssertUnresolved(Assert.Single(await host.ResolvedRowsAsync(Row(name, setCode, collectorNumber))), matchedByPrintHint: true);
    }

    [Theory]
    [InlineData("SLD", null)]
    [InlineData("SLD", "  ")]
    [InlineData(null, "1638")]
    [InlineData("", "1638")]
    public async Task AnIncompletePrintHintResolvesByNameAlone(string? setCode, string? collectorNumber)
    {
        await using var host = await CreateAsync(fixture);

        var row = Assert.Single(await host.ResolvedRowsAsync(Row("Lightning Bolt", setCode, collectorNumber)));

        AssertResolved(row, LightningBolt, "Lightning Bolt", matchedByPrintHint: false);
        Assert.Null(row.CatalogPrintId);
    }

    [Theory]
    [InlineData("12a")]
    [InlineData("12A")]
    [InlineData("#12a")]
    public async Task CollectorNumbersCompareCaseInsensitivelyAndThePrintChoiceIgnoresIdOrder(string collectorNumber)
    {
        await using var host = await CreateAsync(fixture);

        var row = Assert.Single(await host.ResolvedRowsAsync(Row("Hollow Lantern", "glm", collectorNumber)));

        // Stored (glm) 12a, (GLM) 12a, and (GLM) 12A: set code in binary order puts GLM first,
        // and the collector number's text run puts 12A before 12a, though 12A has the highest id.
        AssertResolved(row, HollowLantern, "Hollow Lantern", matchedByPrintHint: true);
        Assert.Equal(HollowLanternUpperA, row.CatalogPrintId);
        Assert.Equal([DeckCatalogResolutionWarnings.MultiplePrintsSameOracle], row.Warnings);
    }

    [Fact]
    public async Task DuplicatePrintsOfOneConceptResolveToTheLowestIdWithAWarning()
    {
        await using var host = await CreateAsync(fixture);

        var row = Assert.Single(await host.ResolvedRowsAsync(Row("Ledger Clerk", "LDG", "7")));

        AssertResolved(row, LedgerClerk, "Ledger Clerk", matchedByPrintHint: true);
        Assert.Equal(LedgerClerkLowestSeven, row.CatalogPrintId);
        Assert.Equal([DeckCatalogResolutionWarnings.MultiplePrintsSameOracle], row.Warnings);
    }

    [Fact]
    public async Task AmbiguousNamesListTheirCandidatesByNameThenId()
    {
        await using var host = await CreateAsync(fixture);

        var rows = await host.ResolvedRowsAsync(
            Row("Glimmer"),
            Row("Mirror Warden"),
            Row("alpha card"),
            Row("Twin Sentry"));

        // Glimmer's own card sorts first by name although the split card has the lower id.
        AssertAmbiguous(rows[0], matchedByPrintHint: false, (Glimmer, "Glimmer"), (GloamGlimmer, "Gloam // Glimmer"));
        AssertAmbiguous(rows[1], matchedByPrintHint: false, (MirrorWardenLow, "Mirror Warden"), (MirrorWardenHigh, "Mirror Warden"));
        AssertAmbiguous(rows[2], matchedByPrintHint: false, (AlphaCardOne, "Alpha Card"), (AlphaCardTwo, "Alpha Card"));
        AssertAmbiguous(rows[3], matchedByPrintHint: false, (TwinSentryWhite, "Twin Sentry"), (TwinSentryBlue, "Twin Sentry"));
    }

    [Fact]
    public async Task APrintHintSharedByTwoConceptsIsAmbiguous()
    {
        await using var host = await CreateAsync(fixture);

        var row = Assert.Single(await host.ResolvedRowsAsync(Row("Twin Sentry", "GLM", "9")));

        AssertAmbiguous(row, matchedByPrintHint: true, (TwinSentryWhite, "Twin Sentry"), (TwinSentryBlue, "Twin Sentry"));
        Assert.Empty(row.Warnings);
    }

    [Theory]
    [InlineData("Nonexistent Card")]
    [InlineData("Cross Source Sentinel")]
    [InlineData("Light\0ning Bolt")]
    [InlineData("Lightning Bolt\uD800")]
    [InlineData("")]
    public async Task AnUnknownNameIsUnresolved(string name)
    {
        await using var host = await CreateAsync(fixture);

        AssertUnresolved(Assert.Single(await host.ResolvedRowsAsync(Row(name))), matchedByPrintHint: false);
    }

    [Fact]
    public async Task AKeyPostgreSqlCannotHoldInAPrintHintIsUnresolved()
    {
        await using var host = await CreateAsync(fixture);

        var rows = await host.ResolvedRowsAsync(Row("Lightning Bolt", "SL\0D", "1638"), Row("Lightning Bolt", "SLD", "16\uDC0038"));

        Assert.All(rows, static row => AssertUnresolved(row, matchedByPrintHint: true));
    }

    [Fact]
    public async Task AnEmptyListResolvesToNoRowsWithoutAQuery()
    {
        await using var host = await CreateAsync(fixture);
        await host.ResolveAsync(Row("Lightning Bolt"));
        await using var connection = await host.DataSource.OpenConnectionAsync(TestContext.Current.CancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(TestContext.Current.CancellationToken);

        using var counter = new NpgsqlCommandCounter();
        var result = await host.Resolver.ResolveAsync([], transaction, TestContext.Current.CancellationToken);

        Assert.Empty(Assert.IsType<DeckCatalogResolutionResult.Resolved>(result).Rows);
        Assert.Equal(0, counter.Count);
    }

    [Fact]
    public async Task RowsResolveInInputOrderWithTheSameOutcomeAsAlone()
    {
        await using var host = await CreateAsync(fixture);
        DeckCatalogImportRow[] rows =
        [
            Row("Glimmer"),
            Row("Lightning Bolt", "SLD", "1638"),
            Row("Nonexistent Card"),
            Row("Fire / Ice"),
            Row("Hollow Lantern", "GLM", "12a"),
            Row("Lightning Bolt"),
        ];

        var together = await host.ResolvedRowsAsync(rows);

        Assert.Equal(rows.Length, together.Count);
        for (var index = 0; index < rows.Length; index++)
        {
            Assert.Equal(Canonical(Assert.Single(await host.ResolvedRowsAsync(rows[index]))), Canonical(together[index]));
        }
    }

    [Fact]
    public async Task AThousandRowsResolveWithTwoQueriesAndTheSameOutcomesAsEachAlone()
    {
        await using var host = await CreateAsync(fixture);
        DeckCatalogImportRow[] variants =
        [
            Row("Lightning Bolt"),
            Row("  lightning   BOLT "),
            Row("Fire / Ice"),
            Row("Ice"),
            Row("Insectile Aberration"),
            Row("Glimmer"),
            Row("Mirror Warden"),
            Row("Twin Sentry"),
            Row("Black Lotus"),
            Row("Earth Rumble"),
            Row("Atraxa, Praetors' Voice"),
            Row("Thrasios, Triton Hero"),
            Row("Forest"),
            Row("Nonexistent Card"),
            Row("Light\0ning Bolt"),
            Row("Lightning Bolt", "SLD", "1638"),
            Row("Lightning Bolt", "sld", "#1638"),
            Row("Lightning Bolt", "ASTX", "76"),
            Row("Counterspell", "SLD", "1638"),
            Row("Hollow Lantern", "GLM", "12A"),
            Row("Ledger Clerk", "LDG", "7"),
            Row("Twin Sentry", "GLM", "9"),
            Row("Earth Rumble", "TLA", "174"),
            Row("Lightning Bolt", "SLD", null),
        ];
        var rows = Enumerable.Range(0, 1_000).Select(index => variants[index % variants.Length]).ToArray();

        // Readiness is cached by the first resolution, so the counted one runs only its own queries.
        await host.ResolveAsync(Row("Lightning Bolt"));
        await using var connection = await host.DataSource.OpenConnectionAsync(TestContext.Current.CancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(TestContext.Current.CancellationToken);
        DeckCatalogResolutionResult together;
        int queries;
        using (var counter = new NpgsqlCommandCounter())
        {
            together = await host.Resolver.ResolveAsync(rows, transaction, TestContext.Current.CancellationToken);
            queries = counter.Count;
        }

        await transaction.RollbackAsync(TestContext.Current.CancellationToken);
        Assert.Equal(2, queries);

        var resolved = Assert.IsType<DeckCatalogResolutionResult.Resolved>(together).Rows;
        Assert.Equal(rows.Length, resolved.Count);
        var alone = new Dictionary<DeckCatalogImportRow, string>();
        foreach (var variant in variants)
        {
            alone[variant] = Canonical(Assert.Single(await host.ResolvedRowsAsync(variant)));
        }

        for (var index = 0; index < rows.Length; index++)
        {
            Assert.Equal(alone[rows[index]], Canonical(resolved[index]));
        }

        Assert.Contains(resolved, static row => row.Status == DeckCatalogResolutionStatus.Resolved && row.MatchedByPrintHint);
        Assert.Contains(resolved, static row => row.Status == DeckCatalogResolutionStatus.Ambiguous);
        Assert.Contains(resolved, static row => row.Status == DeckCatalogResolutionStatus.Unresolved);
    }

    [Fact]
    public async Task OnlyNameRowsRunOnlyTheNameQuery()
    {
        await using var host = await CreateAsync(fixture);
        await host.ResolveAsync(Row("Lightning Bolt"));
        await using var connection = await host.DataSource.OpenConnectionAsync(TestContext.Current.CancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(TestContext.Current.CancellationToken);

        using var counter = new NpgsqlCommandCounter();
        await host.Resolver.ResolveAsync([Row("Lightning Bolt"), Row("Ice")], transaction, TestContext.Current.CancellationToken);

        Assert.Equal(1, counter.Count);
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
            var snapshot = await host.Readiness.GetAsync(cancellationToken);
            Assert.False(snapshot.GeneralReady);

            Assert.IsType<DeckCatalogResolutionResult.CatalogNotSynced>(await host.ResolveAsync(Row("Lightning Bolt")));
        }
        finally
        {
            await fixture.SetLatestImportReadyAsync(ready: true, cancellationToken);
        }
    }

    [Fact]
    public async Task AGenerallyReadyCatalogResolvesWithoutTheFullCommanderSelection()
    {
        await using (var setup = await CreateAsync(fixture))
        {
            await setup.SetDecisiveSelectionAsync("all_prints_for_standard_family_oracle_cards");
        }

        try
        {
            await using var host = await CreateAsync(fixture);
            var snapshot = await host.Readiness.GetAsync(TestContext.Current.CancellationToken);
            Assert.True(snapshot.GeneralReady);
            Assert.False(snapshot.CommanderReady);

            AssertResolved(Assert.Single(await host.ResolvedRowsAsync(Row("Lightning Bolt"))), LightningBolt, "Lightning Bolt", matchedByPrintHint: false);
        }
        finally
        {
            await using var restore = await CreateAsync(fixture);
            await restore.SetDecisiveSelectionAsync("full_default_cards");
        }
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
        var result = await host.Resolver.ResolveAsync([Row("Lightning Bolt")], transaction, TestContext.Current.CancellationToken);

        Assert.IsType<DeckCatalogResolutionResult.CatalogNotSynced>(result);
        Assert.Equal(0, counter.Count);
    }

    /// <summary>
    /// The stored name ends a Greek word in a capital sigma. PostgreSQL <c>lower()</c> must
    /// lowercase it to <c>σ</c>, as <see cref="TextCaseMapping.Downcase"/> keys the import name,
    /// so the uppercase, lowercase, and mixed spellings all resolve.
    /// </summary>
    [Theory]
    [InlineData("ΟΔΥΣΣΕΥΣ, Who Wandered")]
    [InlineData("οδυσσευσ, who wandered")]
    [InlineData("Οδυσσευσ, WHO WANDERED")]
    public async Task AGreekNameResolvesWithEverySigmaLowercasedAlike(string name)
    {
        await using var host = await CreateAsync(fixture);

        AssertResolved(Assert.Single(await host.ResolvedRowsAsync(Row(name))), Odysseus, "ΟΔΥΣΣΕΥΣ, Who Wandered", matchedByPrintHint: false);
    }

    /// <summary>A typed final <c>ς</c> is another letter than the stored <c>Σ</c> lowercases to, as catalog search treats it.</summary>
    [Fact]
    public async Task ATypedFinalSigmaDoesNotMatchTheStoredCapitalSigma()
    {
        await using var host = await CreateAsync(fixture);

        AssertUnresolved(Assert.Single(await host.ResolvedRowsAsync(Row("Οδυσσευς, Who Wandered"))), matchedByPrintHint: false);
    }

    /// <summary>
    /// The resolver has no privilege-denied outcome of its own: a catalog table the web role
    /// can no longer read fails the name and the print-hint query with PostgreSQL's
    /// <c>42501</c>, rather than answering every row unresolved. The grant is restored after.
    /// </summary>
    [Fact]
    public async Task APrivilegeDeniedReadFailsWithItsSqlStateAndAnswersNoRows()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await CreateAsync(fixture);
        Assert.IsType<DeckCatalogResolutionResult.Resolved>(await host.ResolveAsync(Row("Lightning Bolt")));

        await fixture.ExecuteMigratorAsync("REVOKE SELECT ON TABLE public.catalog_oracle_cards FROM grimoire_web", cancellationToken);
        try
        {
            foreach (var row in new[] { Row("Lightning Bolt"), Row("Lightning Bolt", "SLD", "1638") })
            {
                var denied = await Assert.ThrowsAsync<PostgresException>(() => host.ResolveAsync(row));
                Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, denied.SqlState);
            }
        }
        finally
        {
            await fixture.ExecuteMigratorAsync("GRANT SELECT ON TABLE public.catalog_oracle_cards TO grimoire_web", cancellationToken);
        }

        AssertResolved(Assert.Single(await host.ResolvedRowsAsync(Row("Lightning Bolt"))), LightningBolt, "Lightning Bolt", matchedByPrintHint: false);
    }

    private static void AssertResolved(DeckCatalogRowResolution row, Guid oracleCardId, string name, bool matchedByPrintHint)
    {
        Assert.Equal(DeckCatalogResolutionStatus.Resolved, row.Status);
        Assert.Equal(matchedByPrintHint, row.MatchedByPrintHint);
        Assert.Equal(new DeckCatalogOracleCard(oracleCardId, name), row.OracleCard);
        Assert.Empty(row.Candidates);
    }

    private static void AssertUnresolved(DeckCatalogRowResolution row, bool matchedByPrintHint)
    {
        Assert.Equal(DeckCatalogResolutionStatus.Unresolved, row.Status);
        Assert.Equal(matchedByPrintHint, row.MatchedByPrintHint);
        Assert.Null(row.OracleCard);
        Assert.Null(row.CatalogPrintId);
        Assert.Empty(row.Candidates);
        Assert.Empty(row.Warnings);
    }

    private static void AssertAmbiguous(
        DeckCatalogRowResolution row,
        bool matchedByPrintHint,
        params (Guid Id, string Name)[] candidates)
    {
        Assert.Equal(DeckCatalogResolutionStatus.Ambiguous, row.Status);
        Assert.Equal(matchedByPrintHint, row.MatchedByPrintHint);
        Assert.Null(row.OracleCard);
        Assert.Null(row.CatalogPrintId);
        Assert.Equal(candidates.Select(static candidate => new DeckCatalogOracleCard(candidate.Id, candidate.Name)), row.Candidates);
    }

    private static string Canonical(DeckCatalogRowResolution row)
    {
        return JsonSerializer.Serialize(row);
    }
}
