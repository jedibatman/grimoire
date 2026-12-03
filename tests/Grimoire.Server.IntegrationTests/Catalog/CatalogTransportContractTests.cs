using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.Http;
using Grimoire.Server.Features.Catalog.Internal.Reading;
using Grimoire.Server.IntegrationTests.Diagnostics;
using Grimoire.Server.IntegrationTests.OpenApi;

namespace Grimoire.Server.IntegrationTests.Catalog;

/// <summary>
/// The two catalog transports against a read-service double, with no database (public-api
/// <c>MTG Catalog Search Contract</c> and <c>MTG Catalog Detail and Print Contracts</c>). The order is scope (by policy), then readiness, then the
/// search-text bound or identifier; the read service runs only when all pass.
/// </summary>
public sealed class CatalogTransportContractTests
{
    private const string ProblemJson = "application/problem+json";
    private const string Json = "application/json";
    private const string WellFormedId = "20000000-0000-0000-0000-000000000001";
    private const string QuerySecret = "query-secret-7b2d41";
    private const string IdentifierSecret = "21111111-2222-3333-4444-555555555555";
    private const string TraceIdHeader = "X-Trace-Id";

    private static readonly string[] PublicPathList =
    [
        "/api/v1/catalog/mtg/cards",
        $"/api/v1/catalog/mtg/cards/{WellFormedId}",
        $"/api/v1/catalog/mtg/cards/{WellFormedId}/prints",
        $"/api/v1/catalog/mtg/prints/{WellFormedId}"
    ];

    private static readonly string[] BrowserPathList =
    [
        "/app-api/catalog/mtg/cards",
        $"/app-api/catalog/mtg/cards/{WellFormedId}",
        $"/app-api/catalog/mtg/cards/{WellFormedId}/prints",
        $"/app-api/catalog/mtg/prints/{WellFormedId}",
        "/app-api/catalog/mtg/filter-options"
    ];

    public static TheoryData<string> PublicPaths() => [.. PublicPathList];

    public static TheoryData<string> BrowserPaths() => [.. BrowserPathList];

    [Theory]
    [MemberData(nameof(BrowserPaths))]
    public async Task BrowserTransportRefusesARequestWithNoSessionBeforeReadiness(string path)
    {
        using var host = CatalogTransportTestHost.Create(signedIn: false);
        using var client = host.CreateClient();

        using var response = await client.GetAsync(path, TestContext.Current.CancellationToken);
        using var problem = await ReadProblemAsync(response);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("urn:grimoire:problem:unauthenticated", problem.RootElement.GetProperty("type").GetString());
        Assert.Equal(0, host.Readiness.Calls);
        Assert.Equal(0, host.Reads.Calls);
    }

    /// <summary>A bearer token, even one granting <c>catalog:read</c>, never authenticates <c>/app-api</c>.</summary>
    [Theory]
    [MemberData(nameof(BrowserPaths))]
    public async Task BrowserTransportRefusesABearerToken(string path)
    {
        using var host = CatalogTransportTestHost.Create(signedIn: false);
        using var client = host.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", TestBearerHandler.Token(ApiScopes.CatalogRead));

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        using var problem = await ReadProblemAsync(response);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("urn:grimoire:problem:unauthenticated", problem.RootElement.GetProperty("type").GetString());
        Assert.Equal(0, host.Readiness.Calls);
        Assert.Equal(0, host.Reads.Calls);
    }

    [Theory]
    [MemberData(nameof(PublicPaths))]
    public async Task PublicTransportRefusesARequestWithNoTokenBeforeReadiness(string path)
    {
        // A signed-in browser session does not authenticate /api/v1 either.
        using var host = CatalogTransportTestHost.Create(signedIn: true);
        using var client = host.CreateClient();

        using var response = await client.GetAsync(path, TestContext.Current.CancellationToken);
        using var body = await ReadEnvelopeAsync(response);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(PublicApiFailures.InvalidTokenChallenge, Assert.Single(response.Headers.GetValues("WWW-Authenticate")));
        Assert.Equal(PublicApiFailures.InvalidTokenDetail, body.RootElement.GetProperty("errors").GetProperty("detail").GetString());
        Assert.Equal(0, host.Readiness.Calls);
        Assert.Equal(0, host.Reads.Calls);
    }

    [Theory]
    [MemberData(nameof(PublicPaths))]
    public async Task PublicTransportRefusesATokenWithoutCatalogReadBeforeReadiness(string path)
    {
        using var host = CatalogTransportTestHost.Create(signedIn: false);
        using var client = host.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            TestBearerHandler.Token(ApiScopes.OpenId, ApiScopes.CardsRead, ApiScopes.CatalogAdmin));

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        using var body = await ReadEnvelopeAsync(response);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(PublicApiFailures.InsufficientScopeChallenge, Assert.Single(response.Headers.GetValues("WWW-Authenticate")));
        var errors = body.RootElement.GetProperty("errors");
        Assert.Equal(PublicApiFailures.InsufficientScopeDetail, errors.GetProperty("detail").GetString());
        Assert.Equal([ApiScopes.CatalogRead], errors.GetProperty("required_scopes").EnumerateArray().Select(static scope => scope.GetString()));
        Assert.Equal(0, host.Readiness.Calls);
        Assert.Equal(0, host.Reads.Calls);
    }

    public static TheoryData<CatalogState, string, string> UnavailableStates() => new()
    {
        { CatalogState.Absent, "absent", "catalog_shape_absent" },
        { CatalogState.Incompatible, "incompatible", "catalog_probe_failed" },
        { CatalogState.NotReady, "not_ready", "catalog_import_not_ready" }
    };

    /// <summary>
    /// Readiness runs before input checks: a malformed identifier or overlong search text
    /// on an unavailable catalog is still the <c>503</c>, and nothing is read.
    /// </summary>
    [Theory]
    [MemberData(nameof(UnavailableStates))]
    public async Task BrowserTransportAnswersUnavailableForEveryNonAvailableState(CatalogState state, string token, string reason)
    {
        using var logs = new TestLogCollectorProvider();
        using var host = CatalogTransportTestHost.Create(signedIn: true, new FakeCatalogReadiness(state, reason), logs: logs);
        using var client = host.CreateClient();
        string[] paths =
        [
            .. BrowserPathList,
            "/app-api/catalog/mtg/cards/not-a-uuid",
            $"/app-api/catalog/mtg/cards?q={new string('a', 201)}"
        ];

        foreach (var path in paths)
        {
            using var response = await client.GetAsync(path, TestContext.Current.CancellationToken);
            using var problem = await ReadProblemAsync(response);
            var root = problem.RootElement;

            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            Assert.Equal("urn:grimoire:problem:catalog-unavailable", root.GetProperty("type").GetString());
            Assert.Equal(503, root.GetProperty("status").GetInt32());
            Assert.Equal("urn:grimoire:problem:app-api", root.GetProperty("instance").GetString());
            Assert.Equal(token, root.GetProperty("catalogState").GetString());
            Assert.Equal(reason, root.GetProperty("catalogReason").GetString());
            AppOpenApiDocument.AssertConformsDeeply("/app-api/catalog/mtg/cards", 503, ProblemJson, root);
        }

        Assert.Equal(paths.Length, host.Readiness.Calls);
        Assert.Equal(0, host.Reads.Calls);
        Assert.All(
            logs.Entries.Where(LogEvents.IsRequestFailed),
            entry => Assert.Equal(token, entry.Properties["catalogState"]));
        Assert.Equal(paths.Length, logs.Entries.Count(LogEvents.IsRequestFailed));
    }

    [Theory]
    [MemberData(nameof(UnavailableStates))]
    public async Task PublicTransportAnswersUnavailableForEveryNonAvailableState(CatalogState state, string token, string reason)
    {
        using var host = CatalogTransportTestHost.Create(signedIn: false, new FakeCatalogReadiness(state, reason));
        using var client = host.CreateClient();
        string[] paths =
        [
            .. PublicPathList,
            "/api/v1/catalog/mtg/prints/not-a-uuid",
            $"/api/v1/catalog/mtg/cards?q={new string('a', 201)}"
        ];

        foreach (var path in paths)
        {
            using var response = await SendBearerAsync(client, path);
            var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            Assert.Equal(Json, response.Content.Headers.ContentType?.MediaType);
            Assert.Equal(
                JsonSerializer.Serialize(new { errors = new { detail = CatalogFailureText.UnavailableDetail } }),
                text);
            Assert.DoesNotContain(token, text, StringComparison.Ordinal);
            Assert.DoesNotContain(reason, text, StringComparison.Ordinal);
            Assert.DoesNotContain("mix ", text, StringComparison.Ordinal);
            using var body = JsonDocument.Parse(text);
            PublicOpenApiDocument.AssertConformsDeeply("/api/v1/catalog/mtg/cards", 503, Json, body.RootElement);
        }

        Assert.Equal(paths.Length, host.Readiness.Calls);
        Assert.Equal(0, host.Reads.Calls);
    }

    public static TheoryData<string> MalformedIdentifiers() =>
    [
        "not-a-uuid",
        "20000000000000000000000000000001",
        "%7B20000000-0000-0000-0000-000000000001%7D",
        "20000000-0000-0000-0000-00000000000g",
        "20000000-0000-0000-0000-0000000000011",
        "1"
    ];

    [Theory]
    [MemberData(nameof(MalformedIdentifiers))]
    public async Task MalformedIdentifiersAreValidationFailuresAfterReadiness(string id)
    {
        using var host = CatalogTransportTestHost.Create(signedIn: true);
        using var client = host.CreateClient();

        foreach (var suffix in new[] { $"cards/{id}", $"cards/{id}/prints", $"prints/{id}" })
        {
            using var browser = await client.GetAsync($"/app-api/catalog/mtg/{suffix}", TestContext.Current.CancellationToken);
            using var problem = await ReadProblemAsync(browser);
            Assert.Equal(HttpStatusCode.BadRequest, browser.StatusCode);
            Assert.Equal("urn:grimoire:problem:validation", problem.RootElement.GetProperty("type").GetString());
            Assert.Equal(
                [CatalogFailureText.MalformedIdentifier],
                problem.RootElement.GetProperty("errors").GetProperty("id").EnumerateArray().Select(static message => message.GetString()));
            AppOpenApiDocument.AssertConformsDeeply("/app-api/catalog/mtg/cards/{id}", 400, ProblemJson, problem.RootElement);

            using var bearer = await SendBearerAsync(client, $"/api/v1/catalog/mtg/{suffix}");
            using var envelope = await ReadEnvelopeAsync(bearer);
            Assert.Equal(HttpStatusCode.BadRequest, bearer.StatusCode);
            Assert.Equal(
                CatalogFailureText.MalformedIdentifier,
                envelope.RootElement.GetProperty("errors").GetProperty("detail").GetString());
        }

        Assert.Equal(6, host.Readiness.Calls);
        Assert.Equal(0, host.Reads.Calls);
    }

    [Fact]
    public async Task OverlongSearchTextIsAValidationFailureAfterReadiness()
    {
        using var host = CatalogTransportTestHost.Create(signedIn: true);
        using var client = host.CreateClient();
        var overlong = Uri.EscapeDataString(string.Concat(Enumerable.Repeat("\U0001D538", 201)));

        using var browser = await client.GetAsync($"/app-api/catalog/mtg/cards?q={overlong}", TestContext.Current.CancellationToken);
        using var problem = await ReadProblemAsync(browser);
        Assert.Equal(HttpStatusCode.BadRequest, browser.StatusCode);
        Assert.Equal(
            [CatalogFailureText.QueryTooLong],
            problem.RootElement.GetProperty("errors").GetProperty("q").EnumerateArray().Select(static message => message.GetString()));
        Assert.DoesNotContain("\U0001D538", problem.RootElement.GetRawText(), StringComparison.Ordinal);

        using var bearer = await SendBearerAsync(client, $"/api/v1/catalog/mtg/cards?q={overlong}");
        using var envelope = await ReadEnvelopeAsync(bearer);
        Assert.Equal(HttpStatusCode.BadRequest, bearer.StatusCode);
        Assert.Equal(CatalogFailureText.QueryTooLong, envelope.RootElement.GetProperty("errors").GetProperty("detail").GetString());
        PublicOpenApiDocument.AssertConformsDeeply("/api/v1/catalog/mtg/cards", 400, Json, envelope.RootElement);

        Assert.Equal(2, host.Readiness.Calls);
        Assert.Equal(0, host.Reads.Calls);

        // Two hundred astral characters are within the bound.
        var atBound = Uri.EscapeDataString(string.Concat(Enumerable.Repeat("\U0001D538", 200)));
        using var accepted = await SendBearerAsync(client, $"/api/v1/catalog/mtg/cards?q={atBound}");
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
    }

    [Fact]
    public async Task MissingCardsAndPrintsAreNotFoundOnBothTransports()
    {
        using var host = CatalogTransportTestHost.Create(signedIn: true);
        using var client = host.CreateClient();
        var expected = new (string Suffix, string Type, string DocumentedPath)[]
        {
            ($"cards/{WellFormedId}", "urn:grimoire:problem:catalog-card-not-found", "/app-api/catalog/mtg/cards/{id}"),
            ($"cards/{WellFormedId}/prints", "urn:grimoire:problem:catalog-card-not-found", "/app-api/catalog/mtg/cards/{id}/prints"),
            ($"prints/{WellFormedId}", "urn:grimoire:problem:catalog-print-not-found", "/app-api/catalog/mtg/prints/{id}")
        };

        foreach (var (suffix, type, documentedPath) in expected)
        {
            using var browser = await client.GetAsync($"/app-api/catalog/mtg/{suffix}", TestContext.Current.CancellationToken);
            using var problem = await ReadProblemAsync(browser);
            Assert.Equal(HttpStatusCode.NotFound, browser.StatusCode);
            Assert.Equal(type, problem.RootElement.GetProperty("type").GetString());
            AppOpenApiDocument.AssertConformsDeeply(documentedPath, 404, ProblemJson, problem.RootElement);

            using var bearer = await SendBearerAsync(client, $"/api/v1/catalog/mtg/{suffix}");
            Assert.Equal(HttpStatusCode.NotFound, bearer.StatusCode);
            Assert.Equal(
                """{"errors":{"detail":"Not Found"}}""",
                await bearer.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        }

        Assert.Equal(Guid.Parse(WellFormedId), host.Reads.LastIdentifier?.Value);
    }

    /// <summary>
    /// The read service receives the bound request and the resolved display locale; the
    /// resolver receives the session's saved locale and the request's Accept-Language.
    /// </summary>
    [Fact]
    public async Task ReadsReceiveTheBoundRequestAndResolvedLocale()
    {
        using var host = CatalogTransportTestHost.Create(signedIn: true);
        using var client = host.CreateClient();
        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            "/app-api/catalog/mtg/cards?q=%20bolt%20&page=3&sets[]=neo&sets=mom&rarities=Rare&colors[]=w&types=Creature&ignored=1");
        request.Headers.AcceptLanguage.ParseAdd("en-GB");

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var search = Assert.IsType<CatalogSearchRequest>(host.Reads.LastSearch);
        Assert.Equal("bolt", search.Query);
        Assert.Equal(3, search.Page);
        Assert.Equal(["NEO", "MOM"], search.Sets);
        Assert.Equal(["rare"], search.Rarities);
        Assert.Equal(["W"], search.Colors);
        Assert.Equal(["creature"], search.Types);
        Assert.Equal<(string?, string?)?>(("en-US", "en-GB"), host.Locales.LastInput);
        Assert.Equal(DisplayLocales.EnglishGreatBritain, host.Reads.LastLocale);
    }

    /// <summary>
    /// public-api <c>Prefer the saved actor locale</c>, catalog part: a bearer user whose
    /// saved locale is <c>en-GB</c> asks with <c>Accept-Language: en-US</c>, and the
    /// production rule hands the read the saved locale. Without a saved locale the same
    /// header decides.
    /// </summary>
    [Theory]
    [InlineData(TestBearerHandler.DefaultLocale, DisplayLocales.EnglishGreatBritain)]
    [InlineData("", DisplayLocales.EnglishUnitedStates)]
    public async Task ABearerUsersSavedLocaleWinsOverAcceptLanguage(string savedLocale, string expected)
    {
        using var host = CatalogTransportTestHost.Create(
            signedIn: false,
            reads: new RecordingCatalogReadService { ReturnSamples = true },
            productLocaleRule: true,
            bearerLocale: savedLocale);
        using var client = host.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/catalog/mtg/prints/{WellFormedId}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", TestBearerHandler.Token(ApiScopes.CatalogRead));
        request.Headers.AcceptLanguage.ParseAdd("en-US");

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal<(string?, string?)?>((savedLocale, "en-US"), host.Locales.LastInput);
        Assert.Equal(expected, host.Reads.LastLocale);
        Assert.Equal(Guid.Parse(WellFormedId), host.Reads.LastIdentifier?.Value);
    }

    /// <summary>
    /// Every success body, serialized by the running app, conforms at every depth to the
    /// schema its document declares: the browser shapes to the application document and
    /// the bearer shapes to the public document.
    /// </summary>
    [Fact]
    public async Task SerializedResponsesConformToTheirDocumentedSchemas()
    {
        using var host = CatalogTransportTestHost.Create(
            signedIn: true,
            reads: new RecordingCatalogReadService { ReturnSamples = true });
        using var client = host.CreateClient();
        var operations = new (string Suffix, string DocumentedSuffix)[]
        {
            ("cards?q=sample", "cards"),
            ($"cards/{WellFormedId}", "cards/{id}"),
            ($"cards/{WellFormedId}/prints", "cards/{id}/prints"),
            ($"prints/{WellFormedId}", "prints/{id}")
        };

        foreach (var (suffix, documentedSuffix) in operations)
        {
            using var browser = await client.GetAsync($"/app-api/catalog/mtg/{suffix}", TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.OK, browser.StatusCode);
            Assert.Equal(Json, browser.Content.Headers.ContentType?.MediaType);
            var browserText = await browser.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
            using var browserBody = JsonDocument.Parse(browserText);
            AppOpenApiDocument.AssertConformsDeeply($"/app-api/catalog/mtg/{documentedSuffix}", 200, Json, browserBody.RootElement);

            using var bearer = await SendBearerAsync(client, $"/api/v1/catalog/mtg/{suffix}");
            Assert.Equal(HttpStatusCode.OK, bearer.StatusCode);
            var bearerText = await bearer.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
            using var bearerBody = JsonDocument.Parse(bearerText);
            PublicOpenApiDocument.AssertConformsDeeply($"/api/v1/catalog/mtg/{documentedSuffix}", 200, Json, bearerBody.RootElement);

            // One read service: both transports serialize the same representation.
            Assert.Equal(browserText, bearerText);
        }

        using var options = await client.GetAsync("/app-api/catalog/mtg/filter-options", TestContext.Current.CancellationToken);
        using var optionsBody = JsonDocument.Parse(await options.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        AppOpenApiDocument.AssertConformsDeeply("/app-api/catalog/mtg/filter-options", 200, Json, optionsBody.RootElement);
        Assert.Equal("2022-02-18", optionsBody.RootElement.GetProperty("data").GetProperty("sets")[0].GetProperty("released_at").GetString());
    }

    public static TheoryData<string, int> PageValues() => new()
    {
        { "1", 1 },
        { "2", 2 },
        { "02", 2 },
        { "2147483647", int.MaxValue },
        { "2147483648", 1 },
        { "99999999999999999999", 1 },
        { "0", 1 },
        { "-1", 1 },
        { "+2", 1 },
        { "2junk", 1 },
        { "%202", 1 },
        { "2.0", 1 },
        { "", 1 }
    };

    /// <summary>
    /// Only digits from 1 to 2,147,483,647 select a page, on both transports; anything
    /// else selects page 1 and is never a refusal. The page reaches the read and its meta.
    /// </summary>
    [Theory]
    [MemberData(nameof(PageValues))]
    public async Task PageNormalizationReachesTheReadOnBothTransports(string page, int expected)
    {
        using var host = CatalogTransportTestHost.Create(signedIn: true);
        using var client = host.CreateClient();

        using var browser = await client.GetAsync($"/app-api/catalog/mtg/cards?page={page}", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, browser.StatusCode);
        Assert.Equal(expected, host.Reads.LastSearch?.Page);
        using var browserBody = JsonDocument.Parse(await browser.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal(expected, browserBody.RootElement.GetProperty("meta").GetProperty("page").GetInt32());

        using var bearer = await SendBearerAsync(client, $"/api/v1/catalog/mtg/cards?page={page}");
        Assert.Equal(HttpStatusCode.OK, bearer.StatusCode);
        Assert.Equal(expected, host.Reads.LastSearch?.Page);
        Assert.Equal(((long)expected - 1) * CatalogSearchRequest.PageSize, host.Reads.LastSearch?.Offset);
    }

    public static TheoryData<string, string?, string> QueryModes() => new()
    {
        { "", null, "browse" },
        { "?q=", null, "browse" },
        { "?q=%20%20", null, "browse" },
        { "?q=*", null, "browse" },
        { "?q=%20*%20", null, "browse" },
        { "?q=**", "**", "search" },
        { "?q=%20Bolt%20", "Bolt", "search" },
        { "?q=a&q=b", "b", "search" }
    };

    /// <summary>
    /// Absent, blank, and <c>*</c> search text browse; anything else searches with the
    /// trimmed text. A repeated scalar keeps its last value. <c>meta.mode</c> reports it.
    /// </summary>
    [Theory]
    [MemberData(nameof(QueryModes))]
    public async Task SearchTextSelectsTheModeOnBothTransports(string query, string? expectedQuery, string mode)
    {
        using var host = CatalogTransportTestHost.Create(signedIn: true);
        using var client = host.CreateClient();

        foreach (var send in new Func<Task<HttpResponseMessage>>[]
                 {
                     () => client.GetAsync($"/app-api/catalog/mtg/cards{query}", TestContext.Current.CancellationToken),
                     () => SendBearerAsync(client, $"/api/v1/catalog/mtg/cards{query}")
                 })
        {
            using var response = await send();
            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(expectedQuery, host.Reads.LastSearch?.Query);
            Assert.Equal(mode, body.RootElement.GetProperty("meta").GetProperty("mode").GetString());
        }
    }

    /// <summary>
    /// Bracket keys and plain repeated keys bind into one array in request order, on both
    /// transports: trimmed, blanks dropped, case-normalized, and deduplicated after the case
    /// transform keeping the first occurrence. Unknown keys such as <c>limit</c> are ignored.
    /// </summary>
    [Fact]
    public async Task ArrayKeysBindInRequestOrderOnBothTransports()
    {
        using var host = CatalogTransportTestHost.Create(signedIn: true);
        using var client = host.CreateClient();
        const string query =
            "?sets=mom&sets[]=%20neo%20&sets=MOM&sets[]=&sets=Dmu" +
            "&rarities[]=Mythic&rarities=RARE&rarities[]=mythic" +
            "&colors=g&colors[]=W&colors=%20&colors[]=g" +
            "&types[]=Legendary%20Creature&types=Artifact&types[]=legendary%20creature" +
            "&keywords[]=%20Swampwalk%20&keywords=Islandwalk&keywords[]=SWAMPWALK&keywords[]=" +
            "&limit=5&sets%5B%5D=khm&sets[0]=ignored";

        foreach (var send in new Func<Task<HttpResponseMessage>>[]
                 {
                     () => client.GetAsync($"/app-api/catalog/mtg/cards{query}", TestContext.Current.CancellationToken),
                     () => SendBearerAsync(client, $"/api/v1/catalog/mtg/cards{query}")
                 })
        {
            using var response = await send();

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var search = Assert.IsType<CatalogSearchRequest>(host.Reads.LastSearch);
            Assert.Equal(["MOM", "NEO", "DMU", "KHM"], search.Sets);
            Assert.Equal(["mythic", "rare"], search.Rarities);
            Assert.Equal(["G", "W"], search.Colors);
            Assert.Equal(["legendary creature", "artifact"], search.Types);
            Assert.Equal(["swampwalk", "islandwalk"], search.Keywords);
            Assert.Equal(1, search.Page);
            Assert.Null(search.Query);
        }
    }

    /// <summary>
    /// One structured completion event per catalog request, refused or not, on both
    /// transports: the route template, outcome, elapsed time, and the catalog state where
    /// readiness was consulted, and never the search text, a filter value, an identifier,
    /// a bearer token, the Accept-Language value, or a payload.
    /// </summary>
    [Fact]
    public async Task EveryCatalogOutcomeLogsOneRedactedEvent()
    {
        const string filterSecret = "filter-secret-5a2c90";
        const string languageSecret = "x-secret-language";
        using var logs = new TestLogCollectorProvider();
        using var host = CatalogTransportTestHost.Create(
            signedIn: true,
            reads: new RecordingCatalogReadService { ReturnSamples = true },
            logs: logs);
        using var client = host.CreateClient();
        var requests = new (Func<Task<HttpResponseMessage>> Send, string Route, string Outcome, string? State)[]
        {
            (() => client.GetAsync($"/app-api/catalog/mtg/cards?q={QuerySecret}&types[]={filterSecret}", TestContext.Current.CancellationToken),
                "/app-api/catalog/mtg/cards", "success", "available"),
            (() => client.GetAsync($"/app-api/catalog/mtg/cards?q={new string('x', 201)}{QuerySecret}", TestContext.Current.CancellationToken),
                "/app-api/catalog/mtg/cards", "client_error", "available"),
            (() => client.GetAsync($"/app-api/catalog/mtg/prints/{QuerySecret}", TestContext.Current.CancellationToken),
                "/app-api/catalog/mtg/prints/{id}", "client_error", "available"),
            (() => SendBearerAsync(client, $"/api/v1/catalog/mtg/cards/{IdentifierSecret}/prints"),
                "/api/v1/catalog/mtg/cards/{id}/prints", "success", "available"),
            (() => SendWithAsync(client, $"/api/v1/catalog/mtg/cards?sets[]={filterSecret}", TestBearerHandler.Token(ApiScopes.CardsRead)),
                "/api/v1/catalog/mtg/cards", "client_error", null),
            (() => SendWithAsync(client, $"/api/v1/catalog/mtg/prints/{IdentifierSecret}", null),
                "/api/v1/catalog/mtg/prints/{id}", "client_error", null)
        };

        foreach (var (send, route, outcome, state) in requests)
        {
            var before = logs.Entries.Count(IsCompletion);
            using var response = await send();
            var events = logs.Entries.Where(IsCompletion).Skip(before).ToArray();

            var completion = Assert.Single(events);
            Assert.Equal(route, completion.Properties["route"]);
            Assert.Equal(outcome, completion.Properties["outcome"]);
            Assert.IsType<double>(completion.Properties["elapsedMs"]);
            Assert.Equal(state, completion.Properties["catalogState"]);
        }

        var emitted = string.Join('\n', logs.Entries.Select(static entry => entry.SearchableText));
        foreach (var secret in new[] { QuerySecret, IdentifierSecret, filterSecret, languageSecret, TestBearerHandler.Prefix, "Sample Card", "tcgplayer" })
        {
            Assert.DoesNotContain(secret, emitted, StringComparison.Ordinal);
        }

        static bool IsCompletion(CapturedLogEntry entry) =>
            LogEvents.IsRequestCompleted(entry) || LogEvents.IsRequestFailed(entry);

        async Task<HttpResponseMessage> SendWithAsync(HttpClient http, string path, string? token)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, path);
            if (token is not null)
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            }

            request.Headers.TryAddWithoutValidation("Accept-Language", languageSecret);
            request.Headers.TryAddWithoutValidation("Cookie", "unrelated=1");
            return await http.SendAsync(request, TestContext.Current.CancellationToken);
        }
    }

    /// <summary>The wire details the schemas cannot express on their own.</summary>
    [Fact]
    public async Task SerializedRepresentationsKeepTheirWireDetails()
    {
        using var host = CatalogTransportTestHost.Create(
            signedIn: false,
            reads: new RecordingCatalogReadService { ReturnSamples = true });
        using var client = host.CreateClient();

        using var search = await SendBearerAsync(client, "/api/v1/catalog/mtg/cards?page=1");
        using var searchBody = JsonDocument.Parse(await search.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        var meta = searchBody.RootElement.GetProperty("meta");
        Assert.Equal(2, meta.GetProperty("next_page").GetInt32());
        Assert.Equal("browse", meta.GetProperty("mode").GetString());
        var summary = searchBody.RootElement.GetProperty("data")[0];

        // A summary's display print is a print summary: no detail-only members.
        var displayPrint = summary.GetProperty("display_print");
        Assert.False(displayPrint.TryGetProperty("payload", out _));
        Assert.False(displayPrint.TryGetProperty("purchase_links", out _));

        // Prices are decimal strings that keep their scale; display prices omit absent keys.
        var prices = displayPrint.GetProperty("prices");
        Assert.Equal("1.50", prices.GetProperty("usd").GetString());
        Assert.Equal("0.90", prices.GetProperty("eur").GetString());
        Assert.Equal("0.02", prices.GetProperty("tix").GetString());
        Assert.Equal(JsonValueKind.Null, prices.GetProperty("usd_foil").ValueKind);
        Assert.Equal(["usd"], displayPrint.GetProperty("prices_display").EnumerateObject().Select(static entry => entry.Name));

        // Known tokens carry every seed key, null or not; unknown tokens carry exactly five.
        var symbols = summary.GetProperty("mana_symbols");
        Assert.Equal(15, symbols[0].EnumerateObject().Count());
        Assert.Equal(JsonValueKind.Null, symbols[0].GetProperty("loose_variant").ValueKind);
        Assert.Equal(JsonValueKind.Null, symbols[0].GetProperty("gatherer_alternates").ValueKind);
        Assert.Equal(1.0, symbols[0].GetProperty("cmc").GetDouble());
        Assert.Equal(
            ["symbol", "svg_uri", "english", "represents_mana", "cmc"],
            symbols[1].EnumerateObject().Select(static entry => entry.Name));
        Assert.Equal("{Z}", symbols[1].GetProperty("english").GetString());
        Assert.Equal(JsonValueKind.Null, symbols[1].GetProperty("cmc").ValueKind);

        // Oracle-text lines keep blank?, and segments carry only their kind's member.
        var lines = summary.GetProperty("oracle_text_lines");
        Assert.True(lines[1].GetProperty("blank?").GetBoolean());
        Assert.Equal(["kind", "token"], lines[0].GetProperty("segments")[0].EnumerateObject().Select(static entry => entry.Name));
        Assert.Equal(["kind", "text"], lines[0].GetProperty("segments")[1].EnumerateObject().Select(static entry => entry.Name));
        Assert.Equal("2024-02-09", summary.GetProperty("released_at").GetString());
        Assert.Equal("released", summary.GetProperty("release_status").GetString());

        using var print = await SendBearerAsync(client, $"/api/v1/catalog/mtg/prints/{WellFormedId}");
        using var printBody = JsonDocument.Parse(await print.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        var data = printBody.RootElement.GetProperty("data");
        Assert.Equal(
            """{"object":"card","prices":{"usd":"1.50"},"nested":[1,null]}""",
            data.GetProperty("payload").GetRawText());
        Assert.Equal("https://shop.example.test/1", data.GetProperty("purchase_links").GetProperty("tcgplayer").GetString());
    }

    /// <summary>A read that finds the catalog unavailable mid-request answers like a readiness refusal.</summary>
    [Fact]
    public async Task ReadTimeUnavailabilityIsTheUnavailableAnswer()
    {
        using var logs = new TestLogCollectorProvider();
        using var host = CatalogTransportTestHost.Create(
            signedIn: true,
            reads: new RecordingCatalogReadService
            {
                Failure = new CatalogReadUnavailableException(CatalogState.Incompatible, "catalog_privilege_missing")
            },
            logs: logs);
        using var client = host.CreateClient();

        using var browser = await client.GetAsync("/app-api/catalog/mtg/cards", TestContext.Current.CancellationToken);
        using var problem = await ReadProblemAsync(browser);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, browser.StatusCode);
        Assert.Equal("incompatible", problem.RootElement.GetProperty("catalogState").GetString());
        Assert.Equal("catalog_privilege_missing", problem.RootElement.GetProperty("catalogReason").GetString());

        using var bearer = await SendBearerAsync(client, "/api/v1/catalog/mtg/cards");
        using var envelope = await ReadEnvelopeAsync(bearer);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, bearer.StatusCode);
        Assert.Equal(CatalogFailureText.UnavailableDetail, envelope.RootElement.GetProperty("errors").GetProperty("detail").GetString());

        Assert.All(
            logs.Entries.Where(LogEvents.IsRequestFailed),
            static entry => Assert.Equal("incompatible", entry.Properties["catalogState"]));
        Assert.Equal(2, host.Invalidations.Calls);
    }

    /// <summary>
    /// A raw <c>42501</c> that a read did not translate is still the unavailable answer on
    /// every operation of both transports, never a <c>500</c>, and it drops the cached
    /// readiness.
    /// </summary>
    [Fact]
    public async Task RawPrivilegeDenialDuringAReadIsTheUnavailableAnswer()
    {
        var denied = new Npgsql.PostgresException(
            "permission denied for table catalog_prints",
            "ERROR",
            "ERROR",
            Npgsql.PostgresErrorCodes.InsufficientPrivilege);
        using var host = CatalogTransportTestHost.Create(
            signedIn: true,
            reads: new RecordingCatalogReadService { Failure = new InvalidOperationException("wrapped", denied) });
        using var client = host.CreateClient();

        foreach (var path in BrowserPathList)
        {
            using var response = await client.GetAsync(path, TestContext.Current.CancellationToken);
            using var problem = await ReadProblemAsync(response);
            var root = problem.RootElement;

            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            Assert.Equal("urn:grimoire:problem:catalog-unavailable", root.GetProperty("type").GetString());
            Assert.Equal("incompatible", root.GetProperty("catalogState").GetString());
            Assert.Equal("catalog_privilege_denied", root.GetProperty("catalogReason").GetString());
            AppOpenApiDocument.AssertConformsDeeply("/app-api/catalog/mtg/cards", 503, ProblemJson, root);
        }

        foreach (var path in PublicPathList)
        {
            using var response = await SendBearerAsync(client, path);
            var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            Assert.Equal(
                JsonSerializer.Serialize(new { errors = new { detail = CatalogFailureText.UnavailableDetail } }),
                text);
            Assert.DoesNotContain("permission denied", text, StringComparison.Ordinal);
        }

        var operations = BrowserPathList.Length + PublicPathList.Length;
        Assert.Equal(operations, host.Reads.Calls);
        Assert.Equal(operations, host.Invalidations.Calls);
    }

    /// <summary>
    /// An unexpected read failure is the <c>500</c> <c>errors</c> envelope on
    /// <c>/api/v1</c> and the Problem Details <c>500</c> with <c>traceId</c> on
    /// <c>/app-api</c>. Each logs one failure event whose trace identifier the response
    /// carries, and neither the response nor the log carries the exception text or input.
    /// </summary>
    [Fact]
    public async Task UnexpectedReadFailureIsTheEnvelopeOnV1AndProblemDetailsOnAppApi()
    {
        const string exceptionSecret = "exception-secret-31c7d0";
        using var logs = new TestLogCollectorProvider();
        using var host = CatalogTransportTestHost.Create(
            signedIn: true,
            reads: new RecordingCatalogReadService { Failure = new InvalidOperationException(exceptionSecret) },
            logs: logs);
        using var client = host.CreateClient();
        var bodies = new List<string>();

        foreach (var path in PublicPathList)
        {
            var before = logs.Entries.Count(LogEvents.IsRequestFailed);
            using var response = await SendBearerAsync(client, path);
            var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
            bodies.Add(text);

            Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
            Assert.Equal(Json, response.Content.Headers.ContentType?.MediaType);
            Assert.Equal("""{"errors":{"detail":"Internal Server Error"}}""", text);
            var failure = Assert.Single(logs.Entries.Where(LogEvents.IsRequestFailed).Skip(before));
            Assert.Equal("server_error", failure.Properties["outcome"]);
            Assert.Equal("available", failure.Properties["catalogState"]);
            Assert.Equal(Assert.Single(response.Headers.GetValues(TraceIdHeader)), failure.Properties["traceId"]);
        }

        foreach (var path in BrowserPathList)
        {
            var before = logs.Entries.Count(LogEvents.IsRequestFailed);
            using var response = await client.GetAsync(path, TestContext.Current.CancellationToken);
            using var problem = await ReadProblemAsync(response);
            bodies.Add(problem.RootElement.GetRawText());

            Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
            Assert.Equal(500, problem.RootElement.GetProperty("status").GetInt32());
            Assert.False(problem.RootElement.TryGetProperty("errors", out _));
            Assert.False(response.Headers.Contains(TraceIdHeader));
            var failure = Assert.Single(logs.Entries.Where(LogEvents.IsRequestFailed).Skip(before));
            Assert.Equal("server_error", failure.Properties["outcome"]);
            Assert.Equal(problem.RootElement.GetProperty("traceId").GetString(), failure.Properties["traceId"]);
        }

        // The host has no platform database, so unrelated key-ring read failures are logged
        // with their own exceptions; none of them is the read failure.
        var emitted = string.Join('\n', logs.Entries.Select(static entry => entry.SearchableText));
        foreach (var secret in new[] { exceptionSecret, WellFormedId, TestBearerHandler.Prefix })
        {
            Assert.DoesNotContain(secret, emitted, StringComparison.Ordinal);
        }

        foreach (var secret in new[] { exceptionSecret, WellFormedId, "InvalidOperationException", "   at " })
        {
            Assert.All(bodies, body => Assert.DoesNotContain(secret, body, StringComparison.Ordinal));
        }

        Assert.DoesNotContain(logs.Entries, static entry => entry.Exception?.Contains(exceptionSecret, StringComparison.Ordinal) == true);
        Assert.Equal(PublicPathList.Length + BrowserPathList.Length, host.Reads.Calls);
        Assert.Equal(0, host.Invalidations.Calls);
    }

    /// <summary>
    /// Every <c>/api/v1</c> answer, and <c>/api/health</c>, carries <c>X-Trace-Id</c> with the
    /// trace identifier of its single completion event: success, <c>400</c>, <c>401</c>,
    /// <c>403</c>, <c>404</c> (absent and unknown path), <c>500</c>, and <c>503</c>.
    /// </summary>
    [Fact]
    public async Task PublicAnswersCarryTheLoggedTraceIdentifier()
    {
        using var logs = new TestLogCollectorProvider();
        using (var available = CatalogTransportTestHost.Create(signedIn: false, logs: logs))
        {
            using var client = available.CreateClient();
            await AssertCorrelatedAsync(logs, HttpStatusCode.OK, () => SendBearerAsync(client, "/api/v1/catalog/mtg/cards"));
            await AssertCorrelatedAsync(logs, HttpStatusCode.OK, () => client.GetAsync("/api/health", TestContext.Current.CancellationToken));
            await AssertCorrelatedAsync(logs, HttpStatusCode.BadRequest, () => SendBearerAsync(client, "/api/v1/catalog/mtg/prints/not-a-uuid"));
            await AssertCorrelatedAsync(logs, HttpStatusCode.Unauthorized, () => client.GetAsync("/api/v1/catalog/mtg/cards", TestContext.Current.CancellationToken));
            await AssertCorrelatedAsync(logs, HttpStatusCode.Forbidden, async () =>
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/catalog/mtg/cards");
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", TestBearerHandler.Token(ApiScopes.CardsRead));
                return await client.SendAsync(request, TestContext.Current.CancellationToken);
            });
            await AssertCorrelatedAsync(logs, HttpStatusCode.NotFound, () => SendBearerAsync(client, $"/api/v1/catalog/mtg/cards/{WellFormedId}"));
            await AssertCorrelatedAsync(logs, HttpStatusCode.NotFound, () => SendBearerAsync(client, "/api/v1/catalog/mtg/sets"));
        }

        using (var failing = CatalogTransportTestHost.Create(
                   signedIn: false,
                   reads: new RecordingCatalogReadService { Failure = new InvalidOperationException() },
                   logs: logs))
        {
            using var client = failing.CreateClient();
            await AssertCorrelatedAsync(logs, HttpStatusCode.InternalServerError, () => SendBearerAsync(client, "/api/v1/catalog/mtg/cards"));
        }

        using (var unavailable = CatalogTransportTestHost.Create(
                   signedIn: false,
                   new FakeCatalogReadiness(CatalogState.NotReady, "catalog_import_not_ready"),
                   logs: logs))
        {
            using var client = unavailable.CreateClient();
            await AssertCorrelatedAsync(logs, HttpStatusCode.ServiceUnavailable, () => SendBearerAsync(client, "/api/v1/catalog/mtg/cards"));
        }

        static async Task AssertCorrelatedAsync(
            TestLogCollectorProvider logs,
            HttpStatusCode expected,
            Func<Task<HttpResponseMessage>> send)
        {
            var before = logs.Entries.Count(IsCompletion);
            using var response = await send();

            Assert.Equal(expected, response.StatusCode);
            var completion = Assert.Single(logs.Entries.Where(IsCompletion).Skip(before));
            var header = Assert.Single(response.Headers.GetValues(TraceIdHeader));
            Assert.False(string.IsNullOrWhiteSpace(header));
            Assert.Equal(header, completion.Properties["traceId"]);
        }

        static bool IsCompletion(CapturedLogEntry entry) =>
            LogEvents.IsRequestCompleted(entry) || LogEvents.IsRequestFailed(entry);
    }

    /// <summary>No search text, filter value, identifier, or payload reaches the logs.</summary>
    [Fact]
    public async Task CatalogRequestsLogNoCallerInputOrData()
    {
        using var logs = new TestLogCollectorProvider();
        using var host = CatalogTransportTestHost.Create(
            signedIn: true,
            reads: new RecordingCatalogReadService { ReturnSamples = true },
            logs: logs);
        using var client = host.CreateClient();

        using var search = await client.GetAsync(
            $"/app-api/catalog/mtg/cards?q={QuerySecret}&sets[]={QuerySecret}",
            TestContext.Current.CancellationToken);
        using var detail = await SendBearerAsync(client, $"/api/v1/catalog/mtg/cards/{IdentifierSecret}");
        using var malformed = await client.GetAsync($"/app-api/catalog/mtg/prints/{QuerySecret}", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, search.StatusCode);
        Assert.Equal(HttpStatusCode.OK, detail.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, malformed.StatusCode);
        Assert.DoesNotContain(QuerySecret, await malformed.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);

        var completions = logs.Entries.Where(LogEvents.IsRequestCompleted).ToArray();
        Assert.Equal(3, completions.Length);
        Assert.All(completions, static entry => Assert.Equal("available", entry.Properties["catalogState"]));
        Assert.Contains(completions, static entry => Equals(entry.Properties["route"], "/app-api/catalog/mtg/cards"));
        Assert.Contains(completions, static entry => Equals(entry.Properties["route"], "/api/v1/catalog/mtg/cards/{id}"));

        var emitted = string.Join('\n', logs.Entries.Select(static entry => entry.SearchableText));
        Assert.DoesNotContain(QuerySecret, emitted, StringComparison.Ordinal);
        Assert.DoesNotContain(IdentifierSecret, emitted, StringComparison.Ordinal);
        Assert.DoesNotContain("Sample Card", emitted, StringComparison.Ordinal);
    }

    /// <summary>
    /// Literal catalog routes outrank the boundary fallbacks; an unknown catalog path is
    /// the fallback's answer, read nothing, and ask nothing of readiness.
    /// </summary>
    [Fact]
    public async Task LiteralRoutesOutrankTheFallbacks()
    {
        using var host = CatalogTransportTestHost.Create(signedIn: true);
        using var client = host.CreateClient();

        using var literal = await SendBearerAsync(client, "/api/v1/catalog/mtg/cards");
        Assert.Equal(HttpStatusCode.OK, literal.StatusCode);

        using var unknownPublic = await SendBearerAsync(client, "/api/v1/catalog/mtg/sets");
        Assert.Equal(HttpStatusCode.NotFound, unknownPublic.StatusCode);
        Assert.Equal(
            """{"errors":{"detail":"Not Found"}}""",
            await unknownPublic.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));

        using var unknownBrowser = await client.GetAsync("/app-api/catalog/mtg/sets", TestContext.Current.CancellationToken);
        using var problem = await ReadProblemAsync(unknownBrowser);
        Assert.Equal(HttpStatusCode.NotFound, unknownBrowser.StatusCode);
        Assert.Equal("API endpoint not found", problem.RootElement.GetProperty("title").GetString());

        // An unsupported method on a literal path is not a catalog read.
        using var post = new HttpRequestMessage(HttpMethod.Post, "/api/v1/catalog/mtg/cards");
        post.Headers.Authorization = new AuthenticationHeaderValue("Bearer", TestBearerHandler.Token(ApiScopes.CatalogRead));
        using var posted = await client.SendAsync(post, TestContext.Current.CancellationToken);
        Assert.NotEqual(HttpStatusCode.OK, posted.StatusCode);

        Assert.Equal(1, host.Readiness.Calls);
        Assert.Equal(1, host.Reads.Calls);
    }

    private static async Task<HttpResponseMessage> SendBearerAsync(HttpClient client, string path)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", TestBearerHandler.Token(ApiScopes.CatalogRead));

        // The session cookie is injected only when no Cookie header is present; an empty
        // one keeps the bearer request cookie-free.
        request.Headers.TryAddWithoutValidation("Cookie", "unrelated=1");
        return await client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    private static async Task<JsonDocument> ReadProblemAsync(HttpResponseMessage response)
    {
        Assert.Equal(ProblemJson, response.Content.Headers.ContentType?.MediaType);
        var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.False(string.IsNullOrWhiteSpace(document.RootElement.GetProperty("traceId").GetString()));
        return document;
    }

    private static async Task<JsonDocument> ReadEnvelopeAsync(HttpResponseMessage response)
    {
        Assert.Equal(Json, response.Content.Headers.ContentType?.MediaType);
        var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal(["errors"], document.RootElement.EnumerateObject().Select(static entry => entry.Name));
        return document;
    }
}
