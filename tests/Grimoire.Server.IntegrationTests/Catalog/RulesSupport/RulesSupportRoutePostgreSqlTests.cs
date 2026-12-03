using System.Data.Common;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Compilation;
using Grimoire.GameRules.Snapshots;
using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.DeckSupport;
using Grimoire.Server.Features.Catalog.Internal.Http;
using Grimoire.Server.Features.Catalog.Internal.Persistence;
using Grimoire.Server.Features.Catalog.Internal.Rules;
using Grimoire.Server.Features.Catalog.Internal.RulesSupport;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.IntegrationTests.Catalog.DeckSupport;
using Grimoire.Server.IntegrationTests.Catalog.Support;
using Grimoire.Server.IntegrationTests.Diagnostics;
using Grimoire.Server.IntegrationTests.Persistence;
using Grimoire.Server.IntegrationTests.Playtesting.Adapter;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
using static Grimoire.Server.IntegrationTests.Catalog.RulesSupport.RulesSupportRoutes;

namespace Grimoire.Server.IntegrationTests.Catalog.RulesSupport;

/// <summary>
/// The four rules support reads over the deck catalog fixture (report-engine-coverage design
/// Decision 11): the real <c>CatalogDeckCards</c> entry point behind the card route and the real
/// facts stream behind the snapshot, in a <see cref="CatalogTransportTestHost"/> with readiness
/// available. It holds the route to <c>ICardCapabilitySupport</c>, follows withheld legalities,
/// compares the two transports, proves every statement is a read, and fails reads with
/// <c>42501</c>.
/// </summary>
[Collection(DeckCatalogPostgreSqlTestGroup.Name)]
public sealed class RulesSupportRoutePostgreSqlTests(PostgreSqlFixture fixture)
{
    /// <summary>
    /// A fragment only the snapshot build's card read sends: its keyset batch
    /// (<see cref="CatalogRulesSupportCards.BatchSql"/>), which runs after the build reads the
    /// decisive import.
    /// </summary>
    private const string BuildRead = "c.id > @after";

    private static readonly Guid LightningBolt = Guid.Parse("4457ed35-7c10-48c8-9776-456485fdf070");
    private static readonly Guid LlanowarElves = Guid.Parse("68954295-54e3-4303-a6bc-fc4547a4e3a3");
    private static readonly Guid SolRing = Guid.Parse("6ad8011d-3471-4369-9d68-b264cc027487");
    private static readonly Guid Atraxa = Guid.Parse("7e6b9b59-cd68-4e3c-827b-38833c92d6eb");
    private static readonly Guid DawnwardPilgrim = Guid.Parse("d0000000-0000-4000-8000-000000000051");
    private static readonly Guid NewmoonHerald = Guid.Parse("d0000000-0000-4000-8000-000000000041");

    private static readonly DateTime DataTime = new(2026, 11, 20, 23, 30, 0, DateTimeKind.Utc);

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    /// <summary>
    /// For a verified, a covered, a not-supported, a stale, and a not-assessed card, the route
    /// reports covered or verified exactly when a bundle built from the same facts grants it.
    /// </summary>
    [Fact]
    public async Task TheCardRouteAgreesWithTheCapabilitySupportContract()
    {
        await using var deck = await DeckCatalogTestHost.CreateAsync(fixture);
        var facts = await MappedFactsAsync(deck, LightningBolt, LlanowarElves, SolRing, Atraxa, DawnwardPilgrim);
        var bolt = TestSupportManifests.RowOf(facts[LightningBolt]);
        var elves = TestSupportManifests.RowOf(facts[LlanowarElves]);
        var atraxa = TestSupportManifests.RowOf(facts[Atraxa]);
        var solRing = TestSupportManifests.RowOf(facts[SolRing] with { OracleText = facts[SolRing].OracleText + "\nDraw a card." });
        Assert.Equal(
            [TestSupportManifests.Covered, TestSupportManifests.Covered, TestSupportManifests.NotSupported],
            [bolt.Tier, elves.Tier, atraxa.Tier]);
        var manifest = SupportManifest.FromRows([bolt with { Tier = TestSupportManifests.Verified }, elves, atraxa, solRing]);
        var bundle = TestSupportManifests.Support(new InMemoryCatalogSupportManifest(manifest)).Build(facts.Values, DateTimeOffset.UnixEpoch);
        await using var routes = await RoutesAsync(deck, manifest);
        using var client = routes.Host.CreateClient();
        var expected = new Dictionary<Guid, (string Tier, string Assessment)>
        {
            [LightningBolt] = ("verified", "current"),
            [LlanowarElves] = ("covered", "current"),
            [Atraxa] = ("not_supported", "current"),
            [SolRing] = ("not_supported", "stale"),
            [DawnwardPilgrim] = ("not_supported", "not_assessed"),
        };

        foreach (var (id, card) in facts)
        {
            using var body = await GetBearerJsonAsync(client, Public + Card(id));
            var data = body.RootElement.GetProperty("data");
            var tier = data.GetProperty("tier").GetString();
            var granted = bundle.CardsByOracleId[card.OracleCardId].SupportStatus == SupportStatus.Supported;

            Assert.Equal(expected[id], (tier!, data.GetProperty("assessment").GetString()!));
            Assert.Equal(granted, tier is "covered" or "verified");
        }
    }

    /// <summary>
    /// A card whose legalities the deck reader withholds gets the badge of its grant in a
    /// playtest bundle built through <c>PlaytestAdapter</c>'s facts; with no row and a stored
    /// Commander legality of <c>legal</c> it is <c>not_in_seed</c>.
    /// </summary>
    [Fact]
    public async Task AWithheldCardFollowsItsPlaytestGrantAndIsNotInSeedWithoutARow()
    {
        await using var deck = await DeckCatalogTestHost.CreateAsync(fixture);
        try
        {
            await deck.SetCatalogDataTimeAsync(DataTime);
            var withheld = await MappedFactsAsync(deck, NewmoonHerald, Atraxa);
            Assert.Empty((await deck.CardsAsync([NewmoonHerald])).Cards[NewmoonHerald].Facts.Legalities!);
            var manifest = TestSupportManifests.Over(withheld.Values);
            var bundle = TestSupportManifests.Support(new InMemoryCatalogSupportManifest(manifest)).Build(withheld.Values, DateTimeOffset.UnixEpoch);
            await using (var routes = await RoutesAsync(deck, manifest))
            {
                using var client = routes.Host.CreateClient();
                foreach (var (id, card) in withheld)
                {
                    using var body = await GetBearerJsonAsync(client, Public + Card(id));
                    var tier = body.RootElement.GetProperty("data").GetProperty("tier").GetString();
                    Assert.Equal("current", body.RootElement.GetProperty("data").GetProperty("assessment").GetString());
                    Assert.Equal(bundle.CardsByOracleId[card.OracleCardId].SupportStatus == SupportStatus.Supported, tier is "covered" or "verified");
                }
            }

            // Before Dawnward Pilgrim's earliest release its legalities are withheld too.
            await deck.SetCatalogDataTimeAsync(new DateTime(2019, 5, 1, 12, 0, 0, DateTimeKind.Utc));
            Assert.Empty((await deck.CardsAsync([DawnwardPilgrim])).Cards[DawnwardPilgrim].Facts.Legalities!);
            await using (var routes = await RoutesAsync(deck, TestSupportManifests.WalkFixtureManifest))
            {
                using var client = routes.Host.CreateClient();
                using var body = await GetBearerJsonAsync(client, Public + Card(DawnwardPilgrim));
                var data = body.RootElement.GetProperty("data");
                Assert.Equal(
                    ("not_supported", "not_assessed", "not_in_seed"),
                    (data.GetProperty("tier").GetString(), data.GetProperty("assessment").GetString(), data.GetProperty("not_assessed_reason").GetString()));
            }
        }
        finally
        {
            await deck.SetCatalogDataTimeAsync(null);
        }
    }

    /// <summary>
    /// Every operation answers the same bytes on both transports when both callers saved the same
    /// locale; a caller who saved another locale gets the same body with the data date displayed
    /// in that locale. <c>Accept-Language</c> does not decide it.
    /// </summary>
    [Fact]
    public async Task BothTransportsServeTheSameRepresentationWithTheSavedLocalesDate()
    {
        await using var deck = await DeckCatalogTestHost.CreateAsync(fixture);
        try
        {
            await deck.SetCatalogDataTimeAsync(DataTime);
            var manifest = TestSupportManifests.Over((await MappedFactsAsync(deck, LightningBolt, LlanowarElves, Atraxa)).Values);
            var date = DateOnly.FromDateTime(DataTime);
            var american = DateDisplayProductRule.Format(date, "en-US")!;
            var british = DateDisplayProductRule.Format(date, "en-GB")!;
            Assert.NotEqual(american, british);
            string[] suffixes =
            [
                .. ReadOperations(LightningBolt).Select(static operation => operation.Suffix),
                Cards("commander", "?status=covered"),
                Cards("vintage", "?status=not_assessed&page=2"),
            ];

            await using var sameLocale = await RoutesAsync(deck, manifest, bearerLocale: "en-US");
            await using var otherLocale = await RoutesAsync(deck, manifest, bearerLocale: "en-GB");
            using var sameClient = sameLocale.Host.CreateClient();
            using var otherClient = otherLocale.Host.CreateClient();
            foreach (var suffix in suffixes)
            {
                var browser = await SendAsync(sameClient, Browser + suffix, bearer: false);
                var bearer = await SendAsync(sameClient, Public + suffix, bearer: true);
                var other = await SendAsync(otherClient, Public + suffix, bearer: true);

                Assert.Equal(browser, bearer);
                Assert.Contains($"\"catalog_data_as_of_display\":\"{american}\"", browser, StringComparison.Ordinal);
                Assert.Contains("\"catalog_data_as_of\":\"2026-11-20T23:30:00+00:00\"", browser, StringComparison.Ordinal);
                Assert.Equal(browser.Replace(american, british, StringComparison.Ordinal), other);
            }
        }
        finally
        {
            await deck.SetCatalogDataTimeAsync(null);
        }
    }

    /// <summary>Every statement the card read and the facts stream send is a read, and no catalog row changes.</summary>
    [Fact]
    public async Task EveryRulesSupportReadSendsOnlyReadsAndChangesNoRow()
    {
        await using var deck = await DeckCatalogTestHost.CreateAsync(fixture);
        var manifest = TestSupportManifests.Over((await MappedFactsAsync(deck, LightningBolt, Atraxa)).Values);
        await using var routes = await RoutesAsync(deck, manifest);
        using var client = routes.Host.CreateClient();
        var before = await fixture.CaptureCatalogRowDigestAsync(Cancellation);
        deck.Statements.Clear();
        routes.Statements.Clear();

        foreach (var (_, suffix) in ReadOperations(Atraxa).Append((CardsTemplate, Cards("modern", "?status=covered&page=2"))))
        {
            Assert.NotNull(await SendAsync(client, Browser + suffix, bearer: false));
            Assert.NotNull(await SendAsync(client, Public + suffix, bearer: true));
        }

        Assert.NotEmpty(deck.Statements.All);
        Assert.NotEmpty(routes.Statements.All);
        Assert.All(deck.Statements.All.Concat(routes.Statements.All), static statement =>
        {
            Assert.True(ReadOnlyCommandPolicy.IsRead(statement), statement);
            Assert.StartsWith("SELECT", statement.TrimStart(), StringComparison.Ordinal);
        });
        Assert.Contains(routes.Statements.All, static statement => statement.Contains(BuildRead, StringComparison.Ordinal));
        Assert.Equal(before, await fixture.CaptureCatalogRowDigestAsync(Cancellation));
    }

    /// <summary>
    /// A privilege lost after readiness passed fails the facts stream's observation: it drops the
    /// cached readiness and answers catalog-unavailable, and the routes answer the catalog <c>503</c>.
    /// </summary>
    [Fact]
    public async Task APrivilegeDenialWhileObservingTheCatalogInvalidatesReadinessAndAnswersUnavailable()
    {
        await using var deck = await DeckCatalogTestHost.CreateAsync(fixture);
        var fault = new SqlFault();
        var invalidations = new RecordingReadinessInvalidation();
        var source = new CatalogRulesSupportCards(new FaultingContextFactory(deck.DataSource, new DeckCatalogTestHost.StatementCapture(), fault), deck.Readiness, invalidations);

        fault.Arm(Denied(), static _ => true);
        var observed = await source.ObserveAsync(Cancellation);

        Assert.Equal(
            new RulesSupportObservation.Unavailable(CatalogState.Incompatible, CatalogReadFailures.PrivilegeDeniedReason),
            observed);
        Assert.Equal(1, invalidations.Calls);

        // A failed observation is not remembered, so each request meets the fault afresh.
        await using var routes = await RoutesAsync(deck, TestSupportManifests.WalkFixtureManifest);
        using var client = routes.Host.CreateClient();
        await AssertCatalogUnavailableAsync(client, FormatsTemplate, () => routes.Fault.Arm(Denied(), static _ => true));
        Assert.Equal(2, routes.Host.Invalidations.Calls);
    }

    /// <summary>A <c>42501</c> inside the build's transaction is the catalog <c>503</c> on both transports, not <c>snapshot_failed</c>.</summary>
    [Fact]
    public async Task APrivilegeDenialDuringTheSnapshotBuildIsCatalogUnavailable()
    {
        await using var deck = await DeckCatalogTestHost.CreateAsync(fixture);
        await using var routes = await RoutesAsync(deck, TestSupportManifests.WalkFixtureManifest);
        routes.Fault.Arm(Denied(), static sql => sql.Contains(BuildRead, StringComparison.Ordinal));
        using var client = routes.Host.CreateClient();

        // The build's failure is remembered for its backoff, so the second transport gets the same answer.
        await AssertCatalogUnavailableAsync(client, Format("commander"), static () => { });
        Assert.Contains(routes.Statements.All, static statement => statement.Contains(BuildRead, StringComparison.Ordinal));
        Assert.True(routes.Host.Invalidations.Calls >= 1);
    }

    /// <summary>
    /// The snapshot events over the real facts stream: a build logs 1510, and a build whose
    /// transaction fails after reading the decisive import logs 1511, each naming the import that
    /// build's transaction read and a non-negative <c>elapsedMs</c>.
    /// </summary>
    [Fact]
    public async Task TheSnapshotEventsNameTheImportTheBuildReadAndTheirElapsedTime()
    {
        await using var deck = await DeckCatalogTestHost.CreateAsync(fixture);
        using var logs = new TestLogCollectorProvider();

        await using (var built = await RoutesAsync(deck, TestSupportManifests.WalkFixtureManifest, logs: logs))
        {
            using var client = built.Host.CreateClient();
            await SendAsync(client, Browser + FormatsTemplate, bearer: false);
        }

        await using (var failed = await RoutesAsync(deck, TestSupportManifests.WalkFixtureManifest, logs: logs))
        {
            failed.Fault.Arm(new InvalidOperationException("injected build failure"), static sql => sql.Contains(BuildRead, StringComparison.Ordinal));
            using var client = failed.Host.CreateClient();
            using var response = await client.GetAsync(Browser + FormatsTemplate, Cancellation);
            using var problem = await ReadProblemAsync(response);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            Assert.Equal("snapshot_failed", problem.RootElement.GetProperty("reason").GetString());
        }

        var success = Assert.Single(logs.Entries, static entry => entry.EventId.Id == 1510);
        var failure = Assert.Single(logs.Entries, static entry => entry.EventId.Id == 1511);
        Assert.Equal(DeckCatalogTestHost.DecisiveImportId.ToString(), success.Properties["importId"]?.ToString());
        Assert.True(Convert.ToInt32(success.Properties["cardCount"], System.Globalization.CultureInfo.InvariantCulture) > 0);
        Assert.Equal(DeckCatalogTestHost.DecisiveImportId.ToString(), failure.Properties["importId"]?.ToString());
        Assert.Equal("snapshot_failed", failure.Properties["outcome"]?.ToString());
        Assert.Equal(nameof(InvalidOperationException), failure.Properties["errorType"]?.ToString());
        foreach (var entry in new[] { success, failure })
        {
            Assert.True(entry.Properties.ContainsKey("elapsedMs"));
            Assert.True(Convert.ToDouble(entry.Properties["elapsedMs"], System.Globalization.CultureInfo.InvariantCulture) >= 0);
        }
    }

    /// <summary>
    /// A card list filtered by a <c>capability:</c> key over the fixture. Atraxa's row carries
    /// <c>cap.deathtouch</c> and <c>cap.lifelink</c> reasons, attached with <c>with</c>: the filtered
    /// list holds exactly Atraxa on both transports, its total equals the one-format route's count
    /// for the key, the card route shows the key, and a capability no row names lists nothing.
    /// </summary>
    [Fact]
    public async Task ACardListFilteredByACapabilityKeyListsExactlyTheCardsItBlocks()
    {
        await using var deck = await DeckCatalogTestHost.CreateAsync(fixture);
        var facts = await MappedFactsAsync(deck, Atraxa, LightningBolt, LlanowarElves);
        var atraxaRow = TestSupportManifests.RowOf(facts[Atraxa]);
        Assert.Equal(TestSupportManifests.NotSupported, atraxaRow.Tier);
        atraxaRow = atraxaRow with
        {
            Faces =
            [
                atraxaRow.Faces[0] with
                {
                    Reasons =
                    [
                        .. atraxaRow.Faces[0].Reasons,
                        new SupportManifestFaceReason { Code = CompilationReasons.NotLowerable, Capability = "cap.deathtouch" },
                        new SupportManifestFaceReason { Code = CompilationReasons.NotLowerable, Capability = "cap.lifelink" },
                    ],
                },
                .. atraxaRow.Faces.Skip(1),
            ],
        };
        var manifest = SupportManifest.FromRows(
            [atraxaRow, TestSupportManifests.RowOf(facts[LightningBolt]), TestSupportManifests.RowOf(facts[LlanowarElves])]);
        await using var routes = await RoutesAsync(deck, manifest);
        using var client = routes.Host.CreateClient();
        const string key = "capability:cap.lifelink";

        using var atraxa = await GetBearerJsonAsync(client, Public + Card(Atraxa));
        Assert.Contains(key, atraxa.RootElement.GetProperty("data").GetProperty("blockers").EnumerateArray().Select(static blocker => blocker.GetProperty("key").GetString()));
        using var format = await GetBearerJsonAsync(client, Public + Format("commander"));
        var ranked = Assert.Single(
            format.RootElement.GetProperty("data").GetProperty("capability_blockers").EnumerateArray(),
            static blocker => blocker.GetProperty("key").GetString() == key);

        var browser = await SendAsync(client, Browser + Cards("commander", $"?blocker={Uri.EscapeDataString(key)}"), bearer: false);
        var bearer = await SendAsync(client, Public + Cards("commander", $"?status=not_supported&blocker={Uri.EscapeDataString(key)}"), bearer: true);
        using var list = JsonDocument.Parse(bearer);
        using var none = JsonDocument.Parse(await SendAsync(client, Public + Cards("commander", "?blocker=capability%3Acap.not-in-any-row"), bearer: true));

        Assert.Equal(browser, bearer);
        var listed = Assert.Single(list.RootElement.GetProperty("data").EnumerateArray());
        Assert.Equal(Atraxa, listed.GetProperty("oracle_card_id").GetGuid());
        Assert.Equal(("not_supported", "current"), (listed.GetProperty("tier").GetString(), listed.GetProperty("assessment").GetString()));
        Assert.Equal((1, 1), (ranked.GetProperty("cards").GetInt32(), list.RootElement.GetProperty("meta").GetProperty("total_entries").GetInt32()));
        Assert.Empty(none.RootElement.GetProperty("data").EnumerateArray());
    }

    private static async Task AssertCatalogUnavailableAsync(HttpClient client, string suffix, Action beforeEachRequest)
    {
        beforeEachRequest();
        using var browser = await client.GetAsync(Browser + suffix, Cancellation);
        using var problem = await ReadProblemAsync(browser);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, browser.StatusCode);
        Assert.Equal(CatalogProblemTypes.Unavailable, problem.RootElement.GetProperty("type").GetString());
        Assert.Equal(
            ("incompatible", CatalogReadFailures.PrivilegeDeniedReason),
            (problem.RootElement.GetProperty("catalogState").GetString(), problem.RootElement.GetProperty("catalogReason").GetString()));

        beforeEachRequest();
        using var bearer = await SendBearerAsync(client, Public + suffix);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, bearer.StatusCode);
        Assert.Equal(
            JsonSerializer.Serialize(new { errors = new { detail = CatalogFailureText.UnavailableDetail } }),
            await bearer.Content.ReadAsStringAsync(Cancellation));
    }

    private static PostgresException Denied() => new(
        "permission denied for table catalog_oracle_cards",
        "ERROR",
        "ERROR",
        PostgresErrorCodes.InsufficientPrivilege);

    /// <summary>The cards' deck facts mapped as <c>PlaytestAdapter</c> maps them, by identifier.</summary>
    private static async Task<Dictionary<Guid, CatalogCardFacts>> MappedFactsAsync(DeckCatalogTestHost deck, params Guid[] ids)
    {
        var adapter = PlaytestTableFixture.NewAdapter();
        var cards = (await deck.CardsAsync(ids)).Cards;
        Assert.Equal(ids.Length, cards.Count);
        return cards.ToDictionary(static card => card.Key, card => adapter.MapFacts(card.Value.Facts));
    }

    /// <summary>
    /// A transport host whose card route reads through the deck host's <c>CatalogDeckCards</c> and
    /// whose snapshot streams through a <c>CatalogRulesSupportCards</c> on a capturing, faultable
    /// context, both over the deck host's production readiness.
    /// </summary>
    private static Task<RouteHost> RoutesAsync(
        DeckCatalogTestHost deck,
        SupportManifest manifest,
        string bearerLocale = "en-US",
        ILoggerProvider? logs = null)
    {
        var statements = new DeckCatalogTestHost.StatementCapture();
        var fault = new SqlFault();
        var contexts = new FaultingContextFactory(deck.DataSource, statements, fault);
        var host = CatalogTransportTestHost.Create(
            signedIn: true,
            productLocaleRule: true,
            logs: logs,
            bearerLocale: bearerLocale,
            configureServices: services =>
            {
                services.AddSingleton<IRulesSupportCardReads>(deck.Cards);
                services.AddSingleton<IRulesSupportCardSource>(serviceProvider => new CatalogRulesSupportCards(
                    contexts,
                    deck.Readiness,
                    serviceProvider.GetRequiredService<ICatalogReadinessInvalidation>()));
                services.AddSingleton<ICatalogSupportManifest>(new InMemoryCatalogSupportManifest(manifest));
            });
        return Task.FromResult(new RouteHost(host, statements, fault));
    }

    private static async Task<string> SendAsync(HttpClient client, string path, bool bearer)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.AcceptLanguage.ParseAdd("en-GB");
        if (bearer)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", TestBearerHandler.Token(ApiScopes.CatalogRead));
            request.Headers.TryAddWithoutValidation("Cookie", "unrelated=1");
        }

        using var response = await client.SendAsync(request, Cancellation);
        var text = await response.Content.ReadAsStringAsync(Cancellation);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{path}: {response.StatusCode} {text}");
        return text;
    }

    private static async Task<JsonDocument> GetBearerJsonAsync(HttpClient client, string path) =>
        JsonDocument.Parse(await SendAsync(client, path, bearer: true));

    private sealed record RouteHost(CatalogTransportTestHost Host, DeckCatalogTestHost.StatementCapture Statements, SqlFault Fault)
        : IAsyncDisposable
    {
        public ValueTask DisposeAsync()
        {
            Host.Dispose();
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>Throws an armed failure from the next query whose text matches, instead of sending it.</summary>
    private sealed class SqlFault : DbCommandInterceptor
    {
        private (Exception Failure, Func<string, bool> Matches)? _armed;
        private readonly Lock _gate = new();

        public void Arm(Exception failure, Func<string, bool> matches)
        {
            lock (_gate)
            {
                _armed = (failure, matches);
            }
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            return Take(command.CommandText) is { } failure ? throw failure : ValueTask.FromResult(result);
        }

        public override InterceptionResult<DbDataReader> ReaderExecuting(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result)
        {
            return Take(command.CommandText) is { } failure ? throw failure : result;
        }

        private Exception? Take(string sql)
        {
            lock (_gate)
            {
                if (_armed is not { } armed || !armed.Matches(sql))
                {
                    return null;
                }

                _armed = null;
                return armed.Failure;
            }
        }
    }

    /// <summary>The production catalog context options, with the capture and the fault before the read-only interceptor.</summary>
    private sealed class FaultingContextFactory(
        NpgsqlDataSource dataSource,
        DeckCatalogTestHost.StatementCapture capture,
        SqlFault fault)
        : IDbContextFactory<CatalogDbContext>
    {
        public CatalogDbContext CreateDbContext()
        {
            var options = new DbContextOptionsBuilder<CatalogDbContext>();
            options.UseNpgsql(dataSource);
            options.UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking);
            options.AddInterceptors(capture, fault, ReadOnlyCommandInterceptor.Instance);
            return new CatalogDbContext(options.Options);
        }
    }
}
