using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Grimoire.GameRules.Compilation;
using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.DeckSupport;
using Grimoire.Server.Features.Catalog.Internal.Http;
using Grimoire.Server.Features.Catalog.Internal.Rules;
using Grimoire.Server.Features.Catalog.Internal.RulesSupport;
using Grimoire.Server.Features.Decks.Contracts;
using Grimoire.Server.Features.Playtesting.Internal.Adapter;
using Grimoire.Server.IntegrationTests.Catalog.Support;
using Grimoire.Server.IntegrationTests.Diagnostics;
using Grimoire.Server.IntegrationTests.OpenApi;
using Grimoire.Server.IntegrationTests.Playtesting.Adapter;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using static Grimoire.Server.IntegrationTests.Catalog.RulesSupport.RulesSupportRoutes;

namespace Grimoire.Server.IntegrationTests.Catalog.RulesSupport;

/// <summary>
/// The four rules support reads on both transports with no database (report-engine-coverage
/// design Decisions 6 and 11): the policy, then readiness, then the parameters, then rules
/// support availability, then the card or the snapshot. Hosts are
/// <see cref="CatalogTransportTestHost"/> with the card reads, the facts stream, and the
/// manifest replaced through its hook.
/// </summary>
public sealed class RulesSupportRouteContractTests
{
    private static readonly Guid BoltId = Guid.Parse("d1000000-0000-4000-8000-000000000001");
    private static readonly Guid TypelessId = Guid.Parse("d1000000-0000-4000-8000-000000000002");
    private static readonly Guid RelicId = Guid.Parse("d1000000-0000-4000-8000-000000000003");
    private static readonly Guid UnseededId = Guid.Parse("d1000000-0000-4000-8000-000000000004");
    private static readonly Guid UnknownId = Guid.Parse("d1000000-0000-4000-8000-0000000000ff");
    private static readonly DateTimeOffset DataAsOf = new(2026, 11, 20, 23, 30, 0, TimeSpan.Zero);

    private const string BlockerSecret = "keyword:secret-7b2d41";

    /// <summary>Compiles Complete, so its row is <c>covered</c>.</summary>
    private static readonly DeckCatalogCardFacts Bolt = RulesSupportCards.Card(
        BoltId, "Lightning Bolt", "Instant", "{R}", "Lightning Bolt deals 3 damage to any target.", "commander", "modern", "vintage");

    /// <summary>The same card with no type line: a catalog blocker.</summary>
    private static readonly DeckCatalogCardFacts Typeless = Bolt with { OracleCardId = TypelessId.ToString("D"), PayloadTypeLine = null };

    /// <summary>Text the parser cannot read, so its row is <c>not_supported</c>.</summary>
    private static readonly DeckCatalogCardFacts Relic = RulesSupportCards.Card(
        RelicId, "Unreadable Relic", "Artifact", "{1}", "Whenever the moon is full, ponder the void.", "commander");

    /// <summary>Commander-legal with no row: <c>not_in_seed</c>.</summary>
    private static readonly DeckCatalogCardFacts Unseeded = RulesSupportCards.Card(
        UnseededId, "Unseeded Pilgrim", "Creature — Human", "{W}", "Vigilance", "commander");

    private static readonly DeckCatalogCardFacts[] AllCards = [Bolt, Typeless, Relic, Unseeded];

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private static SupportManifest Manifest() => SupportManifest.FromRows(
    [
        TestSupportManifests.RowOf(RulesSupportFacts.From(Bolt)),
        SupportManifestRows.FromCompilation(RulesSupportFacts.From(Typeless), TestSupportManifests.NotSupported),
        SupportManifestRows.FromCompilation(RulesSupportFacts.From(Relic), TestSupportManifests.NotSupported),
    ]);

    public static TheoryData<string> BrowserPaths() => [.. ReadOperations(BoltId).Select(static operation => Browser + operation.Suffix)];

    public static TheoryData<string> PublicPaths() => [.. ReadOperations(BoltId).Select(static operation => Public + operation.Suffix)];

    [Theory]
    [MemberData(nameof(BrowserPaths))]
    public async Task ABrowserRouteRefusesNoSessionAndABearerTokenBeforeReadiness(string path)
    {
        var (host, cards, source) = Host(signedIn: false);
        using var _ = host;
        using var client = host.CreateClient();

        using var anonymous = await client.GetAsync(path, Cancellation);
        using var bearer = await SendBearerAsync(client, path);

        foreach (var response in new[] { anonymous, bearer })
        {
            using var problem = await ReadProblemAsync(response);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.Equal("urn:grimoire:problem:unauthenticated", problem.RootElement.GetProperty("type").GetString());
        }

        AssertNothingRead(host, cards, source);
    }

    [Theory]
    [MemberData(nameof(PublicPaths))]
    public async Task APublicRouteRefusesASessionCookieAndATokenWithoutCatalogReadBeforeReadiness(string path)
    {
        var (host, cards, source) = Host(signedIn: true);
        using var _ = host;
        using var client = host.CreateClient();

        using var cookie = await client.GetAsync(path, Cancellation);
        using var cookieBody = await ReadEnvelopeAsync(cookie);
        using var scoped = await SendBearerAsync(client, path, ApiScopes.OpenId, ApiScopes.CardsRead, ApiScopes.CatalogAdmin);
        using var scopedBody = await ReadEnvelopeAsync(scoped);

        Assert.Equal(HttpStatusCode.Unauthorized, cookie.StatusCode);
        Assert.Equal(PublicApiFailures.InvalidTokenDetail, cookieBody.RootElement.GetProperty("errors").GetProperty("detail").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, scoped.StatusCode);
        Assert.Equal(PublicApiFailures.InsufficientScopeChallenge, Assert.Single(scoped.Headers.GetValues("WWW-Authenticate")));
        var errors = scopedBody.RootElement.GetProperty("errors");
        Assert.Equal(PublicApiFailures.InsufficientScopeDetail, errors.GetProperty("detail").GetString());
        Assert.Equal([ApiScopes.CatalogRead], errors.GetProperty("required_scopes").EnumerateArray().Select(static scope => scope.GetString()));
        AssertNothingRead(host, cards, source);
    }

    public static TheoryData<CatalogState, string, string> UnavailableStates() => new()
    {
        { CatalogState.Absent, "absent", "catalog_shape_absent" },
        { CatalogState.Incompatible, "incompatible", "catalog_probe_failed" },
        { CatalogState.NotReady, "not_ready", "catalog_import_not_ready" },
    };

    /// <summary>Readiness comes before the parameters: malformed input on an unavailable catalog is still the catalog <c>503</c>.</summary>
    [Theory]
    [MemberData(nameof(UnavailableStates))]
    public async Task EveryRouteAnswersCatalogUnavailableBeforeItsParameters(CatalogState state, string token, string reason)
    {
        var (host, cards, source) = Host(readiness: new FakeCatalogReadiness(state, reason));
        using var _ = host;
        using var client = host.CreateClient();
        (string Template, string Suffix)[] requests =
        [
            .. ReadOperations(BoltId),
            (CardTemplate, "/cards/not-a-uuid/rules-support"),
            (FormatTemplate, Format("edh")),
            (CardsTemplate, Cards("commander", "?status=nope")),
            (CardsTemplate, Cards("commander", "?blocker=nope")),
        ];

        foreach (var (template, suffix) in requests)
        {
            using var browser = await client.GetAsync(Browser + suffix, Cancellation);
            using var problem = await ReadProblemAsync(browser);
            var root = problem.RootElement;
            Assert.Equal(HttpStatusCode.ServiceUnavailable, browser.StatusCode);
            Assert.Equal(CatalogProblemTypes.Unavailable, root.GetProperty("type").GetString());
            Assert.Equal((token, reason), (root.GetProperty("catalogState").GetString(), root.GetProperty("catalogReason").GetString()));
            Assert.False(root.TryGetProperty("reason", out var _));
            AppOpenApiDocument.AssertConformsDeeply(Browser + template, 503, ProblemJson, root);

            using var bearer = await SendBearerAsync(client, Public + suffix);
            using var envelope = await ReadEnvelopeAsync(bearer);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, bearer.StatusCode);
            Assert.Equal(
                JsonSerializer.Serialize(new { errors = new { detail = CatalogFailureText.UnavailableDetail } }),
                envelope.RootElement.GetRawText());
            PublicOpenApiDocument.AssertConformsDeeply(Public + template, 503, Json, envelope.RootElement);
        }

        Assert.Equal(2 * requests.Length, host.Readiness.Calls);
        Assert.Equal((0, 0, 0), (cards.Calls, source.Observations, source.Reads));
    }

    public static TheoryData<CatalogSupportManifestAvailability, string> ManifestReasons() => new()
    {
        { CatalogSupportManifestAvailability.ManifestMissing, "manifest_missing" },
        { CatalogSupportManifestAvailability.ManifestMalformed, "manifest_malformed" },
        { CatalogSupportManifestAvailability.ManifestVersionMismatch, "manifest_version_mismatch" },
    };

    /// <summary>
    /// An unavailable manifest answers its reason on every route without reading a card or the
    /// facts, but only after the parameters: a malformed one is still the <c>400</c>.
    /// </summary>
    [Theory]
    [MemberData(nameof(ManifestReasons))]
    public async Task AnUnavailableManifestAnswersItsReasonAfterTheParameters(CatalogSupportManifestAvailability availability, string reason)
    {
        var (host, cards, source) = Host(
            manifest: new InMemoryCatalogSupportManifest(SupportManifest.Unavailable, availability),
            cards: AllCards);
        using var _ = host;
        using var client = host.CreateClient();

        foreach (var (template, suffix) in ReadOperations(BoltId))
        {
            await AssertRulesSupportUnavailableAsync(client, template, suffix, reason);
        }

        using var malformed = await client.GetAsync(Browser + "/cards/not-a-uuid/rules-support", Cancellation);
        using var badStatus = await SendBearerAsync(client, Public + Cards("commander", "?status=nope"));
        Assert.Equal(HttpStatusCode.BadRequest, malformed.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, badStatus.StatusCode);
        Assert.Equal((0, 0, 0), (cards.Calls, source.Observations, source.Reads));
    }

    /// <summary>
    /// A non-permission build failure is <c>snapshot_failed</c>: <c>errors.reason</c> on the bearer
    /// transport and the Problem Details <c>reason</c> member on the browser one. The card route
    /// reads no snapshot and still answers.
    /// </summary>
    [Fact]
    public async Task ASnapshotBuildFailureIsSnapshotFailedOnBothTransports()
    {
        var (host, cards, source) = Host(
            manifest: new InMemoryCatalogSupportManifest(Manifest()),
            cards: AllCards,
            source: new FixedRulesSupportCardSource(AllCards, DataAsOf) { Failure = new InvalidOperationException("injected build failure") });
        using var _ = host;
        using var client = host.CreateClient();

        foreach (var (template, suffix) in ReadOperations(BoltId).Skip(1))
        {
            await AssertRulesSupportUnavailableAsync(client, template, suffix, "snapshot_failed");
        }

        using var card = await SendBearerAsync(client, Public + Card(BoltId));
        Assert.Equal(HttpStatusCode.OK, card.StatusCode);
        Assert.True(source.Reads >= 1);
        Assert.Equal(0, host.Invalidations.Calls);
    }

    /// <summary>A <c>42501</c> during a snapshot build is the catalog <c>503</c>, and drops the cached readiness.</summary>
    [Fact]
    public async Task APrivilegeDenialDuringASnapshotBuildIsCatalogUnavailable()
    {
        var denied = new Npgsql.PostgresException(
            "permission denied for table catalog_oracle_cards",
            "ERROR",
            "ERROR",
            Npgsql.PostgresErrorCodes.InsufficientPrivilege);
        var (host, _, source) = Host(
            manifest: new InMemoryCatalogSupportManifest(Manifest()),
            source: new FixedRulesSupportCardSource(AllCards, DataAsOf) { Failure = denied });
        using var _ = host;
        using var client = host.CreateClient();

        foreach (var (template, suffix) in ReadOperations(BoltId).Skip(1))
        {
            using var browser = await client.GetAsync(Browser + suffix, Cancellation);
            using var problem = await ReadProblemAsync(browser);
            var root = problem.RootElement;
            Assert.Equal(HttpStatusCode.ServiceUnavailable, browser.StatusCode);
            Assert.Equal(CatalogProblemTypes.Unavailable, root.GetProperty("type").GetString());
            Assert.Equal(("incompatible", "catalog_privilege_denied"), (root.GetProperty("catalogState").GetString(), root.GetProperty("catalogReason").GetString()));
            AppOpenApiDocument.AssertConformsDeeply(Browser + template, 503, ProblemJson, root);

            using var bearer = await SendBearerAsync(client, Public + suffix);
            var text = await bearer.Content.ReadAsStringAsync(Cancellation);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, bearer.StatusCode);
            Assert.Equal(JsonSerializer.Serialize(new { errors = new { detail = CatalogFailureText.UnavailableDetail } }), text);
            Assert.DoesNotContain("permission denied", text, StringComparison.Ordinal);
        }

        Assert.True(source.Reads >= 1);
        Assert.True(host.Invalidations.Calls >= 1);
    }

    public static TheoryData<string, string, string> MalformedParameters() => new()
    {
        { CardTemplate, "/cards/not-a-uuid/rules-support", "id" },
        { CardTemplate, "/cards/d1000000000040008000000000000001/rules-support", "id" },
        { CardsTemplate, Cards("commander", "?status=supported"), "status" },
        { CardsTemplate, Cards("commander", "?status=covered&status=covered"), "status" },
        { CardsTemplate, Cards("commander", "?blocker=unknown%3Acode"), "blocker" },
        { CardsTemplate, Cards("commander", "?blocker=keyword%3A"), "blocker" },
        { CardsTemplate, Cards("commander", $"?blocker=keyword%3A{new string('a', 193)}"), "blocker" },
        { CardsTemplate, Cards("commander", "?status=covered&blocker=keyword%3Adevoid"), "blocker" },
    };

    [Theory]
    [MemberData(nameof(MalformedParameters))]
    public async Task AMalformedIdentifierStatusOrBlockerIsA400(string template, string suffix, string key)
    {
        var (host, cards, source) = Host(manifest: new InMemoryCatalogSupportManifest(Manifest()), cards: AllCards);
        using var _ = host;
        using var client = host.CreateClient();

        using var browser = await client.GetAsync(Browser + suffix, Cancellation);
        using var problem = await ReadProblemAsync(browser);
        using var bearer = await SendBearerAsync(client, Public + suffix);
        using var envelope = await ReadEnvelopeAsync(bearer);

        Assert.Equal(HttpStatusCode.BadRequest, browser.StatusCode);
        var message = Assert.Single(problem.RootElement.GetProperty("errors").GetProperty(key).EnumerateArray()).GetString();
        AppOpenApiDocument.AssertConformsDeeply(Browser + template, 400, ProblemJson, problem.RootElement);
        Assert.Equal(HttpStatusCode.BadRequest, bearer.StatusCode);
        Assert.Equal(message, envelope.RootElement.GetProperty("errors").GetProperty("detail").GetString());
        PublicOpenApiDocument.AssertConformsDeeply(Public + template, 400, Json, envelope.RootElement);
        Assert.Equal((0, 0, 0), (cards.Calls, source.Observations, source.Reads));
    }

    [Fact]
    public async Task AnUnknownFormatOrCardIsA404()
    {
        var (host, cards, source) = Host(manifest: new InMemoryCatalogSupportManifest(Manifest()), cards: AllCards);
        using var _ = host;
        using var client = host.CreateClient();
        (string Template, string Suffix, string Type)[] requests =
        [
            (FormatTemplate, Format("edh"), CatalogProblemTypes.FormatNotFound),
            (FormatTemplate, Format("Commander"), CatalogProblemTypes.FormatNotFound),
            (CardsTemplate, Cards("edh", "?status=nope"), CatalogProblemTypes.FormatNotFound),
            (CardTemplate, Card(UnknownId), CatalogProblemTypes.CardNotFound),
        ];

        foreach (var (template, suffix, type) in requests)
        {
            using var browser = await client.GetAsync(Browser + suffix, Cancellation);
            using var problem = await ReadProblemAsync(browser);
            Assert.Equal(HttpStatusCode.NotFound, browser.StatusCode);
            Assert.Equal(type, problem.RootElement.GetProperty("type").GetString());
            AppOpenApiDocument.AssertConformsDeeply(Browser + template, 404, ProblemJson, problem.RootElement);

            using var bearer = await SendBearerAsync(client, Public + suffix);
            using var envelope = await ReadEnvelopeAsync(bearer);
            Assert.Equal(HttpStatusCode.NotFound, bearer.StatusCode);
            PublicOpenApiDocument.AssertConformsDeeply(Public + template, 404, Json, envelope.RootElement);
        }

        // Only the unknown card reached a read; the format key is checked before the snapshot.
        Assert.Equal((2, 0), (cards.Calls, source.Reads));
    }

    /// <summary>
    /// Every operation's success on both transports: the same bytes, a body that conforms at
    /// every depth to both documents, and provenance from the manifest header and the data date.
    /// </summary>
    [Fact]
    public async Task EveryOperationServesTheSameDocumentedRepresentationOnBothTransports()
    {
        var (host, _, _) = Host(
            manifest: new InMemoryCatalogSupportManifest(Manifest()),
            cards: AllCards,
            source: new FixedRulesSupportCardSource(AllCards, DataAsOf),
            bearerLocale: "en-US");
        using var _ = host;
        using var client = host.CreateClient();
        (string Template, string Suffix)[] requests =
        [
            .. ReadOperations(BoltId),
            (CardTemplate, Card(TypelessId)),
            (CardTemplate, Card(RelicId)),
            (CardTemplate, Card(UnseededId)),
            (CardsTemplate, Cards("commander", "?blocker=catalog%3Amissing_type_line")),
            (CardsTemplate, Cards("commander", "?status=not_assessed")),
            (CardsTemplate, Cards("vintage", "?status=covered")),
        ];

        foreach (var (template, suffix) in requests)
        {
            using var browser = await client.GetAsync(Browser + suffix, Cancellation);
            var browserText = await browser.Content.ReadAsStringAsync(Cancellation);
            using var bearer = await SendBearerAsync(client, Public + suffix);
            var bearerText = await bearer.Content.ReadAsStringAsync(Cancellation);

            Assert.True(browser.StatusCode == HttpStatusCode.OK, $"{suffix}: {browser.StatusCode} {browserText}");
            Assert.Equal(HttpStatusCode.OK, bearer.StatusCode);
            Assert.Equal(browserText, bearerText);
            using var body = JsonDocument.Parse(bearerText);
            AppOpenApiDocument.AssertConformsDeeply(Browser + template, 200, Json, body.RootElement);
            PublicOpenApiDocument.AssertConformsDeeply(Public + template, 200, Json, body.RootElement);
            var provenance = body.RootElement.TryGetProperty("meta", out var meta)
                ? meta.GetProperty("provenance")
                : body.RootElement.GetProperty("data").GetProperty("provenance");
            Assert.Equal(OracleCompilation.ParserVersion, provenance.GetProperty("parser_version").GetString());
            Assert.Equal(OracleCompilation.GrammarDigest, provenance.GetProperty("grammar_digest").GetString());
            Assert.Equal(DataAsOf, provenance.GetProperty("catalog_data_as_of").GetDateTimeOffset());

            // The test resolver answers en-GB for every caller.
            Assert.Equal(
                DateDisplayProductRule.Format(DateOnly.FromDateTime(DataAsOf.UtcDateTime), DisplayLocales.EnglishGreatBritain),
                provenance.GetProperty("catalog_data_as_of_display").GetString());
        }
    }

    [Fact]
    public async Task TheFormatReadsCountAndFilterTheSnapshot()
    {
        var (host, _, _) = Host(
            manifest: new InMemoryCatalogSupportManifest(Manifest()),
            cards: AllCards,
            source: new FixedRulesSupportCardSource(AllCards, DataAsOf));
        using var _ = host;
        using var client = host.CreateClient();

        using var formats = await GetJsonAsync(client, Browser + FormatsTemplate);
        var commander = Assert.Single(
            formats.RootElement.GetProperty("data").GetProperty("formats").EnumerateArray(),
            static format => format.GetProperty("key").GetString() == "commander");
        Assert.Equal(13, formats.RootElement.GetProperty("data").GetProperty("formats").GetArrayLength());
        Assert.Equal(
            (4, 1, 0, 2, 0, 1),
            (commander.GetProperty("legal_cards").GetInt32(),
             commander.GetProperty("covered_cards").GetInt32(),
             commander.GetProperty("verified_cards").GetInt32(),
             commander.GetProperty("not_supported_cards").GetInt32(),
             commander.GetProperty("stale_cards").GetInt32(),
             commander.GetProperty("not_assessed_cards").GetInt32()));
        Assert.Contains(
            commander.GetProperty("top_other_blockers").EnumerateArray(),
            static blocker => blocker.GetProperty("key").GetString() == "catalog:missing_type_line" && blocker.GetProperty("cards").GetInt32() == 1);

        using var format = await GetJsonAsync(client, Browser + Format("modern"));
        Assert.Equal("modern", format.RootElement.GetProperty("data").GetProperty("format").GetProperty("key").GetString());
        Assert.Equal(2, format.RootElement.GetProperty("data").GetProperty("format").GetProperty("legal_cards").GetInt32());

        using var blocked = await GetJsonAsync(client, Browser + Cards("commander", "?blocker=catalog%3Amissing_type_line"));
        var listed = Assert.Single(blocked.RootElement.GetProperty("data").EnumerateArray());
        Assert.Equal(TypelessId, listed.GetProperty("oracle_card_id").GetGuid());
        Assert.Equal(("not_supported", "current"), (listed.GetProperty("tier").GetString(), listed.GetProperty("assessment").GetString()));

        using var unseeded = await GetJsonAsync(client, Browser + Cards("commander", "?status=not_assessed"));
        Assert.Equal(UnseededId, Assert.Single(unseeded.RootElement.GetProperty("data").EnumerateArray()).GetProperty("oracle_card_id").GetGuid());

        using var unmatched = await GetJsonAsync(client, Browser + Cards("commander", $"?blocker={Uri.EscapeDataString(BlockerSecret)}"));
        Assert.Empty(unmatched.RootElement.GetProperty("data").EnumerateArray());
        Assert.Equal(0, unmatched.RootElement.GetProperty("meta").GetProperty("total_entries").GetInt32());
    }

    /// <summary>Twenty per page, with the page bound as search binds it.</summary>
    [Fact]
    public async Task TheCardListPagesByTwenty()
    {
        var unseeded = Enumerable.Range(1, 21)
            .Select(static index => RulesSupportCards.Card(
                Guid.Parse($"d2000000-0000-4000-8000-{index:D12}"), $"Unseeded {index:D2}", "Creature — Human", "{W}", "Vigilance", "commander"))
            .ToArray();
        var (host, _, _) = Host(source: new FixedRulesSupportCardSource(unseeded, DataAsOf));
        using var _ = host;
        using var client = host.CreateClient();

        using var first = await GetJsonAsync(client, Browser + Cards("commander", "?status=not_assessed&page=x"));
        using var second = await GetJsonAsync(client, Browser + Cards("commander", "?status=not_assessed&page=2"));
        using var beyond = await GetJsonAsync(client, Browser + Cards("commander", "?status=not_assessed&page=9"));

        Assert.Equal(20, first.RootElement.GetProperty("data").GetArrayLength());
        Assert.Equal((1, 20, 21, 2, true, 2), Meta(first));
        Assert.Equal(1, second.RootElement.GetProperty("data").GetArrayLength());
        Assert.Equal((2, 20, 21, 2, false, (int?)null), Meta(second));
        Assert.Equal(0, beyond.RootElement.GetProperty("data").GetArrayLength());
        Assert.Equal((9, 20, 21, 2, false, (int?)null), Meta(beyond));
        Assert.Equal(
            [.. unseeded.Select(static card => card.Name).Order(StringComparer.Ordinal)],
            first.RootElement.GetProperty("data").EnumerateArray().Concat(second.RootElement.GetProperty("data").EnumerateArray())
                .Select(static card => card.GetProperty("name").GetString()));

        static (int, int, int, int, bool, int?) Meta(JsonDocument document)
        {
            var meta = document.RootElement.GetProperty("meta");
            return (
                meta.GetProperty("page").GetInt32(),
                meta.GetProperty("page_size").GetInt32(),
                meta.GetProperty("total_entries").GetInt32(),
                meta.GetProperty("total_pages").GetInt32(),
                meta.GetProperty("has_more").GetBoolean(),
                meta.GetProperty("next_page").ValueKind == JsonValueKind.Null ? null : meta.GetProperty("next_page").GetInt32());
        }
    }

    /// <summary>
    /// Agreement for the catalog-blocked cards no fixture database holds: a card with a catalog
    /// blocker, under a current <c>not_supported</c> row or a <c>covered</c> row of another text,
    /// is covered or verified on the route exactly when <c>ICardCapabilitySupport</c> grants it.
    /// </summary>
    [Fact]
    public async Task ACatalogBlockedCardAgreesWithTheCapabilitySupportContract()
    {
        var coveredElsewhere = SupportManifest.FromRows([TestSupportManifests.RowOf(RulesSupportFacts.From(Bolt with { OracleCardId = TypelessId.ToString("D") }))]);
        foreach (var manifest in new[] { Manifest(), coveredElsewhere })
        {
            var (host, _, _) = Host(manifest: new InMemoryCatalogSupportManifest(manifest), cards: AllCards);
            using var _ = host;
            using var client = host.CreateClient();
            var decision = Assert.Single(TestSupportManifests.Support(new InMemoryCatalogSupportManifest(manifest)).Decide([RulesSupportFacts.From(Typeless)]));

            using var card = await GetJsonAsync(client, Browser + Card(TypelessId));
            var data = card.RootElement.GetProperty("data");
            var tier = data.GetProperty("tier").GetString();

            Assert.Equal("missing_type_line", decision.CatalogBlocker);
            Assert.False(decision.Granted);
            Assert.Equal(decision.Granted, tier is "covered" or "verified");
            Assert.Equal("not_supported", tier);
        }

        // The well-typed card is granted and covered.
        var (bolt, _, _) = Host(manifest: new InMemoryCatalogSupportManifest(Manifest()), cards: AllCards);
        using (bolt)
        {
            using var client = bolt.CreateClient();
            using var card = await GetJsonAsync(client, Browser + Card(BoltId));
            Assert.Equal("covered", card.RootElement.GetProperty("data").GetProperty("tier").GetString());
            Assert.True(Assert.Single(TestSupportManifests.Support(new InMemoryCatalogSupportManifest(Manifest())).Decide([RulesSupportFacts.From(Bolt)])).Granted);
        }
    }

    /// <summary>
    /// Literal rules support routes outrank the <c>/api/v1/{**path}</c> and <c>/app-api</c>
    /// fallbacks; an unknown path beside them is the fallback's answer and reads nothing.
    /// </summary>
    [Fact]
    public async Task LiteralRoutesOutrankTheFallbacks()
    {
        var (host, cards, source) = Host(cards: AllCards, source: new FixedRulesSupportCardSource(AllCards, DataAsOf));
        using var _ = host;
        using var client = host.CreateClient();

        using var literal = await SendBearerAsync(client, Public + FormatsTemplate);
        Assert.Equal(HttpStatusCode.OK, literal.StatusCode);

        foreach (var suffix in new[] { "/rules-support", "/rules-support/formats/commander/blockers", $"/cards/{BoltId:D}/rules-support/faces" })
        {
            using var unknownPublic = await SendBearerAsync(client, Public + suffix);
            Assert.Equal(HttpStatusCode.NotFound, unknownPublic.StatusCode);
            Assert.Equal("""{"errors":{"detail":"Not Found"}}""", await unknownPublic.Content.ReadAsStringAsync(Cancellation));

            using var unknownBrowser = await client.GetAsync(Browser + suffix, Cancellation);
            using var problem = await ReadProblemAsync(unknownBrowser);
            Assert.Equal(HttpStatusCode.NotFound, unknownBrowser.StatusCode);
            Assert.Equal("API endpoint not found", problem.RootElement.GetProperty("title").GetString());
        }

        Assert.Equal(1, host.Readiness.Calls);
        Assert.Equal((0, 1), (cards.Calls, source.Reads));
    }

    /// <summary>No blocker key, identifier, card name, or other caller input reaches the logs.</summary>
    [Fact]
    public async Task RulesSupportRequestsLogNoCallerInputOrData()
    {
        using var logs = new TestLogCollectorProvider();
        var (host, _, _) = Host(
            manifest: new InMemoryCatalogSupportManifest(Manifest()),
            cards: AllCards,
            source: new FixedRulesSupportCardSource(AllCards, DataAsOf),
            logs: logs);
        using var _ = host;
        using var client = host.CreateClient();

        using var list = await client.GetAsync(Browser + Cards("commander", $"?blocker={Uri.EscapeDataString(BlockerSecret)}"), Cancellation);
        using var card = await SendBearerAsync(client, Public + Card(RelicId));
        using var refused = await client.GetAsync(Browser + Cards("commander", $"?status={BlockerSecret}"), Cancellation);

        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.BadRequest), (list.StatusCode, card.StatusCode, refused.StatusCode));
        Assert.DoesNotContain(BlockerSecret, await refused.Content.ReadAsStringAsync(Cancellation), StringComparison.Ordinal);
        var completions = logs.Entries.Where(LogEvents.IsRequestCompleted).ToArray();
        Assert.Equal(3, completions.Length);
        Assert.Contains(completions, static entry => Equals(entry.Properties["route"], "/app-api/catalog/mtg/rules-support/formats/{format}/cards"));
        Assert.Contains(completions, static entry => Equals(entry.Properties["route"], "/api/v1/catalog/mtg/cards/{id}/rules-support"));

        var emitted = string.Join('\n', logs.Entries.Select(static entry => entry.SearchableText));
        Assert.DoesNotContain("secret-7b2d41", emitted, StringComparison.Ordinal);
        Assert.DoesNotContain(RelicId.ToString("D"), emitted, StringComparison.Ordinal);
        Assert.DoesNotContain("Unreadable Relic", emitted, StringComparison.Ordinal);
    }

    /// <summary>
    /// The blocker groups and the format order. Seven not-supported Commander cards carry seven
    /// capability keys and seven other keys with uneven card counts (key <c>k</c> of count
    /// <c>n</c> is on the first <c>n</c> cards), ties included, so the overview's top five, the
    /// one-format route's full lists, their rank order (cards descending, then key), and the
    /// split between the two groups are all observable.
    /// </summary>
    [Fact]
    public async Task TheFormatReadsRankBothBlockerGroupsAndListEveryFormatInOrder()
    {
        (string Key, int Cards, SupportManifestFaceReason Reason)[] capabilities =
        [
            .. new (string Id, int Cards)[] { ("cap.t-a", 5), ("cap.t-b", 7), ("cap.t-c", 3), ("cap.t-d", 3), ("cap.t-e", 1), ("cap.t-f", 6), ("cap.t-g", 2) }
                .Select(static capability => (
                    "capability:" + capability.Id,
                    capability.Cards,
                    new SupportManifestFaceReason { Code = CompilationReasons.NotLowerable, Capability = capability.Id, Start = 0, End = 8 })),
        ];
        (string Key, int Cards, SupportManifestFaceReason Reason)[] others =
        [
            ("keyword:kw-a", 2, new SupportManifestFaceReason { Code = CompilationReasons.NotLowerable, Detail = "keyword:kw-a" }),
            ("keyword:kw-b", 6, new SupportManifestFaceReason { Code = CompilationReasons.NotLowerable, Detail = "keyword:kw-b" }),
            ("keyword:kw-c", 4, new SupportManifestFaceReason { Code = CompilationReasons.NotLowerable, Detail = "keyword:kw-c" }),
            ("characteristic:card_shape", 4, new SupportManifestFaceReason { Code = CompilationReasons.CharacteristicNotModeled, Detail = "card_shape" }),
            ("characteristic:subtype:Vehicle", 1, new SupportManifestFaceReason { Code = CompilationReasons.CharacteristicNotModeled, Detail = "subtype:Vehicle" }),
            ("reason:unmapped_span", 7, new SupportManifestFaceReason { Code = CompilationReasons.UnmappedSpan, Start = 0, End = 8 }),
            ("reason:unsupported_layout", 3, new SupportManifestFaceReason { Code = CompilationReasons.UnsupportedLayout }),
        ];
        var cards = Enumerable.Range(0, 7)
            .Select(static index => RulesSupportCards.Card(
                Guid.Parse($"d3000000-0000-4000-8000-{index:D12}"), $"Blocked Relic {index}", "Artifact", "{1}", "Whenever the moon is full, ponder the void.", "commander"))
            .ToArray();
        var rows = cards.Select((card, index) =>
        {
            var row = SupportManifestRows.FromCompilation(RulesSupportFacts.From(card), TestSupportManifests.NotSupported);
            return row with
            {
                TierReasons = [],
                Faces = [row.Faces[0] with { Reasons = [.. capabilities.Concat(others).Where(blocker => index < blocker.Cards).Select(static blocker => blocker.Reason)] }],
            };
        });
        var (host, _, _) = Host(
            manifest: new InMemoryCatalogSupportManifest(SupportManifest.FromRows(rows)),
            source: new FixedRulesSupportCardSource(cards, DataAsOf));
        using var _ = host;
        using var client = host.CreateClient();
        var rankedCapabilities = Ranked(capabilities);
        var rankedOthers = Ranked(others);

        using var overview = await GetJsonAsync(client, Browser + FormatsTemplate);
        var formats = overview.RootElement.GetProperty("data").GetProperty("formats").EnumerateArray().ToArray();
        Assert.Equal(LegalityProductRule.Formats.Select(static format => format.Key), formats.Select(static format => format.GetProperty("key").GetString()));
        var commander = Assert.Single(formats, static format => format.GetProperty("key").GetString() == "commander");
        Assert.Equal(rankedCapabilities.Take(5), Blockers(commander, "top_capability_blockers"));
        Assert.Equal(rankedOthers.Take(5), Blockers(commander, "top_other_blockers"));
        Assert.All(commander.GetProperty("top_capability_blockers").EnumerateArray(), static blocker => Assert.Equal("capability", blocker.GetProperty("kind").GetString()));
        Assert.All(commander.GetProperty("top_other_blockers").EnumerateArray(), static blocker => Assert.NotEqual("capability", blocker.GetProperty("kind").GetString()));
        Assert.All(
            formats.Where(static format => format.GetProperty("key").GetString() != "commander"),
            static format => Assert.Empty(format.GetProperty("top_capability_blockers").EnumerateArray()));

        using var format = await GetJsonAsync(client, Browser + Format("commander"));
        var data = format.RootElement.GetProperty("data");
        Assert.Equal(rankedCapabilities, Blockers(data, "capability_blockers"));
        Assert.Equal(rankedOthers, Blockers(data, "other_blockers"));
        Assert.All(data.GetProperty("capability_blockers").EnumerateArray(), static blocker => Assert.Equal("capability", blocker.GetProperty("kind").GetString()));
        Assert.All(data.GetProperty("other_blockers").EnumerateArray(), static blocker => Assert.NotEqual("capability", blocker.GetProperty("kind").GetString()));

        static (string, int)[] Ranked(IEnumerable<(string Key, int Cards, SupportManifestFaceReason Reason)> blockers) =>
        [
            .. blockers
                .OrderByDescending(static blocker => blocker.Cards)
                .ThenBy(static blocker => blocker.Key, StringComparer.Ordinal)
                .Select(static blocker => (blocker.Key, blocker.Cards)),
        ];

        static (string, int)[] Blockers(JsonElement owner, string member) =>
        [
            .. owner.GetProperty(member).EnumerateArray()
                .Select(static blocker => (blocker.GetProperty("key").GetString()!, blocker.GetProperty("cards").GetInt32())),
        ];
    }

    /// <summary>On the card route a stale card shows no faces, and a current card lists every face in order.</summary>
    [Fact]
    public async Task TheCardRouteListsEveryFaceOfACurrentCardAndNoneOfAStaleOne()
    {
        var split = RulesSupportCards.Card(
            Guid.Parse("d1000000-0000-4000-8000-000000000005"), "Left // Right", "Instant // Sorcery", "{R} // {U}", "", "commander") with
        {
            Layout = "split",
            FaceNames = ["Left", "Right"],
            OracleText = null,
            CardFaces =
            [
                new DeckCatalogCardFace { Name = "Left", TypeLine = "Instant", ManaCost = "{R}", OracleText = "Left deals 2 damage to any target." },
                new DeckCatalogCardFace { Name = "Right", TypeLine = "Sorcery", ManaCost = "{U}", OracleText = "Draw a card." },
            ],
        };
        var reworded = Relic with { OracleText = Relic.OracleText + "\nDraw a card." };
        var manifest = SupportManifest.FromRows(
        [
            SupportManifestRows.FromCompilation(RulesSupportFacts.From(split), TestSupportManifests.NotSupported),
            SupportManifestRows.FromCompilation(RulesSupportFacts.From(reworded), TestSupportManifests.NotSupported),
        ]);
        var (host, _, _) = Host(manifest: new InMemoryCatalogSupportManifest(manifest), cards: [split, Relic]);
        using var _ = host;
        using var client = host.CreateClient();

        using var current = await GetJsonAsync(client, Browser + Card(Guid.Parse(split.OracleCardId)));
        using var stale = await GetJsonAsync(client, Browser + Card(RelicId));

        var currentData = current.RootElement.GetProperty("data");
        Assert.Equal("current", currentData.GetProperty("assessment").GetString());
        Assert.Equal(
            [(0, "Left"), (1, "Right")],
            currentData.GetProperty("faces").EnumerateArray().Select(static face => (face.GetProperty("index").GetInt32(), face.GetProperty("name").GetString())));
        var staleData = stale.RootElement.GetProperty("data");
        Assert.Equal("stale", staleData.GetProperty("assessment").GetString());
        Assert.Empty(staleData.GetProperty("faces").EnumerateArray());
        Assert.Empty(staleData.GetProperty("blockers").EnumerateArray());
    }

    /// <summary>
    /// catalog-management "Reading support changes nothing": capability bundles built after the
    /// manifest has served the card route and a snapshot build, through the deck contract and a
    /// playtest table, equal the ones built before, grant for grant and fingerprint for fingerprint.
    /// </summary>
    [Fact]
    public async Task ABundleBuiltAfterARulesSupportReadIsUnchanged()
    {
        var (host, _, source) = Host(
            manifest: new InMemoryCatalogSupportManifest(Manifest()),
            cards: AllCards,
            source: new FixedRulesSupportCardSource(AllCards, DataAsOf));
        using var _ = host;
        using var client = host.CreateClient();
        var services = host.Factory.Services;
        var facts = AllCards.Select(RulesSupportFacts.From).ToArray();
        var before = Capture(services, facts);

        foreach (var (_, suffix) in ReadOperations(BoltId))
        {
            using var browser = await client.GetAsync(Browser + suffix, Cancellation);
            using var bearer = await SendBearerAsync(client, Public + suffix);
            Assert.Equal((HttpStatusCode.OK, HttpStatusCode.OK), (browser.StatusCode, bearer.StatusCode));
        }

        var after = Capture(services, facts);

        Assert.Equal(1, source.Reads);
        Assert.Contains((Bolt.OracleCardId, "Supported"), before.DeckGrants);
        Assert.Equal(before.DeckVersion, after.DeckVersion);
        Assert.Equal(before.DeckGrants, after.DeckGrants);
        Assert.Equal(before.TableVersion, after.TableVersion);
        Assert.Equal(before.TableGrants, after.TableGrants);
        Assert.Equal(before.SessionFingerprint, after.SessionFingerprint);

        static (string DeckVersion, (string, string)[] DeckGrants, string TableVersion, (string, string)[] TableGrants, string SessionFingerprint) Capture(
            IServiceProvider services,
            Grimoire.GameRules.Snapshots.CatalogCardFacts[] facts)
        {
            var deck = services.GetRequiredService<ICardCapabilitySupport>().Build(facts, DateTimeOffset.UnixEpoch);
            var table = services.GetRequiredService<IPlaytestAdapter>().Build(PlaytestTableFixture.Input());
            var capabilities = table.Bundle.Capabilities!;
            return (
                deck.Version,
                [.. deck.CardsByOracleId.Select(static card => (card.Key, card.Value.SupportStatus.ToString()))],
                capabilities.Version,
                [.. capabilities.CardsByOracleId.Select(static card => (card.Key, card.Value.SupportStatus.ToString()))],
                table.SessionFingerprint);
        }
    }

    /// <summary>
    /// modern-dotnet-platform "Cancel a request that waits for a snapshot build", on the browser
    /// route: the cancelled request ends while the build is held, the build is not cancelled, and
    /// once released a later request is served from that one build, with a 1510 event carrying a
    /// non-negative <c>elapsedMs</c> and no 1511.
    /// </summary>
    [Fact]
    public async Task ACancelledFormatRequestLeavesTheBuildRunningForTheNextRequest()
    {
        using var logs = new TestLogCollectorProvider();
        var source = new RulesSupportSnapshotsTests.ScriptedSource { Latest = FixedRulesSupportCardSource.Import };
        var gate = source.GateNextRead();
        using var host = CatalogTransportTestHost.Create(
            signedIn: true,
            logs: logs,
            configureServices: services =>
            {
                services.AddSingleton<IRulesSupportCardReads>(new FakeRulesSupportCardReads());
                services.AddSingleton<IRulesSupportCardSource>(source);
            });
        using var client = host.CreateClient();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(Cancellation);

        var waiting = client.GetAsync(Browser + Format("commander"), cancellation.Token);
        await source.WaitForReadsAsync(1);
        Assert.False(waiting.IsCompleted);
        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
        Assert.False(source.ReadCancelled);

        gate.SetResult();
        using var later = await client.GetAsync(Browser + Format("commander"), Cancellation);

        Assert.Equal(HttpStatusCode.OK, later.StatusCode);
        Assert.Equal(1, source.Reads);
        Assert.False(source.ReadCancelled);
        Assert.DoesNotContain(logs.Entries, static entry => entry.EventId.Id == 1511);
        var built = Assert.Single(logs.Entries, static entry => entry.EventId.Id == 1510);
        Assert.Equal(FixedRulesSupportCardSource.Import.Id.ToString(), built.Properties["importId"]?.ToString());
        Assert.True(Convert.ToDouble(built.Properties["elapsedMs"], System.Globalization.CultureInfo.InvariantCulture) >= 0);
    }

    private static (CatalogTransportTestHost Host, FakeRulesSupportCardReads Cards, FixedRulesSupportCardSource Source) Host(
        bool signedIn = true,
        FakeCatalogReadiness? readiness = null,
        InMemoryCatalogSupportManifest? manifest = null,
        IEnumerable<DeckCatalogCardFacts>? cards = null,
        FixedRulesSupportCardSource? source = null,
        string bearerLocale = TestBearerHandler.DefaultLocale,
        ILoggerProvider? logs = null)
    {
        var reads = new FakeRulesSupportCardReads(cards, DataAsOf);
        source ??= new FixedRulesSupportCardSource();
        var host = CatalogTransportTestHost.Create(
            signedIn,
            readiness,
            logs: logs,
            bearerLocale: bearerLocale,
            configureServices: services =>
            {
                services.AddSingleton<IRulesSupportCardReads>(reads);
                services.AddSingleton<IRulesSupportCardSource>(source);
                if (manifest is not null)
                {
                    services.AddSingleton<ICatalogSupportManifest>(manifest);
                }
            });
        return (host, reads, source);
    }

    private static void AssertNothingRead(CatalogTransportTestHost host, FakeRulesSupportCardReads cards, FixedRulesSupportCardSource source)
    {
        Assert.Equal(0, host.Readiness.Calls);
        Assert.Equal((0, 0, 0), (cards.Calls, source.Observations, source.Reads));
    }

    private static async Task AssertRulesSupportUnavailableAsync(HttpClient client, string template, string suffix, string reason)
    {
        using var browser = await client.GetAsync(Browser + suffix, Cancellation);
        using var problem = await ReadProblemAsync(browser);
        var root = problem.RootElement;
        Assert.Equal(HttpStatusCode.ServiceUnavailable, browser.StatusCode);
        Assert.Equal(CatalogProblemTypes.RulesSupportUnavailable, root.GetProperty("type").GetString());
        Assert.Equal(CatalogFailureText.RulesSupportUnavailableTitle, root.GetProperty("title").GetString());
        Assert.Equal(reason, root.GetProperty("reason").GetString());
        Assert.False(root.TryGetProperty("catalogState", out var _));
        AppOpenApiDocument.AssertConformsDeeply(Browser + template, 503, ProblemJson, root);

        using var bearer = await SendBearerAsync(client, Public + suffix);
        using var envelope = await ReadEnvelopeAsync(bearer);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, bearer.StatusCode);
        Assert.Equal(
            JsonSerializer.Serialize(new { errors = new { detail = CatalogFailureText.RulesSupportUnavailableDetail, reason } }),
            envelope.RootElement.GetRawText());
        PublicOpenApiDocument.AssertConformsDeeply(Public + template, 503, Json, envelope.RootElement);
    }

    private static async Task<JsonDocument> GetJsonAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(path, Cancellation);
        var text = await response.Content.ReadAsStringAsync(Cancellation);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{path}: {response.StatusCode} {text}");
        return JsonDocument.Parse(text);
    }
}
