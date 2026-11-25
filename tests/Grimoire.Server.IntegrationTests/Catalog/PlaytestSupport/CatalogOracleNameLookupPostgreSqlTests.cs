using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.IntegrationTests.Catalog.DeckSupport;
using Grimoire.Server.IntegrationTests.Persistence;

namespace Grimoire.Server.IntegrationTests.Catalog.PlaytestSupport;

/// <summary>
/// The Oracle name lookup on the catalog fixture plus the deck supplement: exact
/// <c>lower(name)</c> matches over Magic Scryfall cards in one query, every requested key
/// present, every match returned by identifier, and the states that refuse it.
/// </summary>
[Collection(DeckCatalogPostgreSqlTestGroup.Name)]
public sealed class CatalogOracleNameLookupPostgreSqlTests(PostgreSqlFixture fixture)
{
    private static readonly Guid Atraxa = Guid.Parse("7e6b9b59-cd68-4e3c-827b-38833c92d6eb");
    private static readonly Guid AlphaCardOne = Guid.Parse("20000000-0000-0000-0000-000000000001");
    private static readonly Guid AlphaCardTwo = Guid.Parse("20000000-0000-0000-0000-000000000002");
    private static readonly Guid MirrorWardenLow = Guid.Parse("7fffffff-ffff-4fff-bfff-fffffffffffe");
    private static readonly Guid MirrorWardenHigh = Guid.Parse("80000000-0000-4000-8000-000000000002");
    private static readonly Guid TwinSentryOne = Guid.Parse("d0000000-0000-4000-8000-000000000021");
    private static readonly Guid TwinSentryTwo = Guid.Parse("d0000000-0000-4000-8000-000000000022");
    private static readonly Guid GloamGlimmer = Guid.Parse("d0000000-0000-4000-8000-000000000011");
    private static readonly Guid Glimmer = Guid.Parse("d0000000-0000-4000-8000-000000000012");
    private static readonly Guid EclatWarden = Guid.Parse("d0000000-0000-4000-8000-000000000061");

    [Fact]
    public async Task EveryKeyIsAnsweredWithNoneOneOrEveryMatchByIdentifier()
    {
        await using var host = await PlaytestCatalogTestHost.CreateAsync(fixture);
        host.Statements.Clear();

        var matches = await host.LookupAsync(
            "no such card",
            "atraxa, praetors' voice",
            "alpha card",
            "mirror warden",
            "twin sentry");

        Assert.Equal(
            ["alpha card", "atraxa, praetors' voice", "mirror warden", "no such card", "twin sentry"],
            matches.Keys.Order(StringComparer.Ordinal));
        Assert.Empty(matches["no such card"]);
        Assert.Equal([new CatalogOracleNameMatch(Atraxa, "Atraxa, Praetors' Voice")], matches["atraxa, praetors' voice"]);
        Assert.Equal(
            [new CatalogOracleNameMatch(AlphaCardOne, "Alpha Card"), new CatalogOracleNameMatch(AlphaCardTwo, "Alpha Card")],
            matches["alpha card"]);
        Assert.Equal(
            [new CatalogOracleNameMatch(MirrorWardenLow, "Mirror Warden"), new CatalogOracleNameMatch(MirrorWardenHigh, "Mirror Warden")],
            matches["mirror warden"]);
        Assert.Equal(
            [new CatalogOracleNameMatch(TwinSentryOne, "Twin Sentry"), new CatalogOracleNameMatch(TwinSentryTwo, "Twin Sentry")],
            matches["twin sentry"]);

        // Every key in one query.
        Assert.Single(host.Statements.All);
    }

    [Fact]
    public async Task ARepeatedKeyIsAnsweredOnce()
    {
        await using var host = await PlaytestCatalogTestHost.CreateAsync(fixture);

        var matches = await host.LookupAsync("alpha card", "alpha card");

        Assert.Equal(["alpha card"], matches.Keys);
        Assert.Equal([AlphaCardOne, AlphaCardTwo], matches["alpha card"].Select(static match => match.OracleCardId));
    }

    [Fact]
    public async Task TheStoredNameMatchesCaseInsensitivelyAndTheKeyMatchesExactly()
    {
        await using var host = await PlaytestCatalogTestHost.CreateAsync(fixture);

        var matches = await host.LookupAsync("éclat warden", "ÉCLAT WARDEN", "Alpha Card", "alpha  card", " alpha card");

        Assert.Equal([new CatalogOracleNameMatch(EclatWarden, "Éclat Warden")], matches["éclat warden"]);

        // The caller normalizes keys; the lookup compares them as given.
        Assert.Empty(matches["ÉCLAT WARDEN"]);
        Assert.Empty(matches["Alpha Card"]);
        Assert.Empty(matches["alpha  card"]);
        Assert.Empty(matches[" alpha card"]);
    }

    [Fact]
    public async Task OnlyTheCardNameMatchesNeverAFaceName()
    {
        await using var host = await PlaytestCatalogTestHost.CreateAsync(fixture);

        var matches = await host.LookupAsync("glimmer", "gloam", "gloam // glimmer");

        Assert.Equal([new CatalogOracleNameMatch(Glimmer, "Glimmer")], matches["glimmer"]);
        Assert.Empty(matches["gloam"]);
        Assert.Equal([new CatalogOracleNameMatch(GloamGlimmer, "Gloam // Glimmer")], matches["gloam // glimmer"]);
    }

    [Fact]
    public async Task CardsFromAnotherGameOrProviderNeverMatch()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await PlaytestCatalogTestHost.CreateAsync(fixture);
        Guid magicScryfall = Guid.Parse("c0000000-0000-4000-8000-0000000000a1"),
            magicOtherProvider = Guid.Parse("c0000000-0000-4000-8000-0000000000a2"),
            otherGameScryfall = Guid.Parse("c0000000-0000-4000-8000-0000000000a3");
        await fixture.ExecuteMigratorAsync(
            $$"""
            INSERT INTO public.catalog_oracle_cards
                (id, game, provider, name, face_names, search_text, featured_print_id, print_count,
                 standard_family_print_count, payload, inserted_at, updated_at)
            VALUES
                ('{{magicScryfall}}', 'mtg', 'scryfall', 'Source Probe', '{}', 'source probe', NULL, 0, 0,
                 '{"name": "Source Probe"}', TIMESTAMP '2026-01-15 00:00:00', TIMESTAMP '2026-01-15 00:00:00'),
                ('{{magicOtherProvider}}', 'mtg', 'other-provider', 'Source Probe', '{}', 'source probe', NULL, 0, 0,
                 '{"name": "Source Probe"}', TIMESTAMP '2026-01-15 00:00:00', TIMESTAMP '2026-01-15 00:00:00'),
                ('{{otherGameScryfall}}', 'other-game', 'scryfall', 'Source Probe', '{}', 'source probe', NULL, 0, 0,
                 '{"name": "Source Probe"}', TIMESTAMP '2026-01-15 00:00:00', TIMESTAMP '2026-01-15 00:00:00')
            """,
            cancellationToken);
        try
        {
            var matches = await host.LookupAsync("source probe", "cross source sentinel");

            Assert.Equal([new CatalogOracleNameMatch(magicScryfall, "Source Probe")], matches["source probe"]);
            Assert.Empty(matches["cross source sentinel"]);
        }
        finally
        {
            await fixture.ExecuteMigratorAsync(
                $"DELETE FROM public.catalog_oracle_cards WHERE id IN ('{magicScryfall}', '{magicOtherProvider}', '{otherGameScryfall}')",
                cancellationToken);
        }
    }

    [Fact]
    public async Task AnEmptyRequestReadsNothing()
    {
        var readiness = new FakeCatalogReadiness(CatalogState.Available);
        await using var host = await PlaytestCatalogTestHost.CreateAsync(fixture, readiness);

        var matches = await host.LookupAsync();

        Assert.Empty(matches);
        Assert.Empty(host.Statements.All);
        Assert.Equal(0, readiness.Calls);
    }

    [Theory]
    [InlineData(CatalogState.Absent)]
    [InlineData(CatalogState.Incompatible)]
    public async Task AnAbsentOrIncompatibleCatalogIsUnavailable(CatalogState state)
    {
        await using var host = await PlaytestCatalogTestHost.CreateAsync(fixture, new FakeCatalogReadiness(state));

        var result = await host.Names.LookupAsync(["alpha card"], TestContext.Current.CancellationToken);

        Assert.Equal(new CatalogOracleNameLookupResult.Unavailable(state), result);
        Assert.Empty(host.Statements.All);
    }

    [Fact]
    public async Task ACatalogThatIsNotReadyStillAnswers()
    {
        await using var host = await PlaytestCatalogTestHost.CreateAsync(fixture, new FakeCatalogReadiness(CatalogState.NotReady));

        var matches = await host.LookupAsync("atraxa, praetors' voice");

        Assert.Equal([Atraxa], matches["atraxa, praetors' voice"].Select(static match => match.OracleCardId));
    }

    [Fact]
    public async Task APrivilegeLostAfterReadinessIsUnavailableAndDropsTheCachedState()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await PlaytestCatalogTestHost.CreateAsync(fixture, new FakeCatalogReadiness(CatalogState.Available));

        await fixture.ExecuteMigratorAsync("REVOKE SELECT ON TABLE public.catalog_oracle_cards FROM grimoire_web", cancellationToken);
        try
        {
            var result = await host.Names.LookupAsync(["alpha card"], cancellationToken);

            Assert.Equal(new CatalogOracleNameLookupResult.Unavailable(CatalogState.Incompatible), result);
            Assert.Equal(1, host.Invalidations.Calls);
        }
        finally
        {
            await fixture.ExecuteMigratorAsync("GRANT SELECT ON TABLE public.catalog_oracle_cards TO grimoire_web", cancellationToken);
        }

        Assert.Equal(2, (await host.LookupAsync("alpha card"))["alpha card"].Count);
    }

    [Fact]
    public async Task ANullKeyIsRefused()
    {
        await using var host = await PlaytestCatalogTestHost.CreateAsync(fixture);

        await Assert.ThrowsAsync<ArgumentException>(
            () => host.Names.LookupAsync(["alpha card", null!], TestContext.Current.CancellationToken));
    }
}
