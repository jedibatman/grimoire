using System.Net;
using System.Text.Json;
using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Features.Collection.Contracts;
using Grimoire.Server.Features.Collection.Internal.Http;
using Grimoire.Server.Features.Collection.Internal.Mutation;
using Grimoire.Server.Features.Collection.Internal.Reading;
using Grimoire.Server.IntegrationTests.Accounts;
using Grimoire.Server.IntegrationTests.Catalog;
using Grimoire.Server.IntegrationTests.Diagnostics;
using Grimoire.Server.IntegrationTests.OpenApi;
using static Grimoire.Server.IntegrationTests.Collection.CollectionHttp;

namespace Grimoire.Server.IntegrationTests.Collection;

/// <summary>
/// Every collection service outcome through both transports, driven by scripted service
/// doubles: the envelope or Problem,
/// status, <c>Location</c>, and empty <c>204</c> of each outcome; the summary, list
/// <c>meta</c>, and item <c>print</c> field by field; what the endpoints pass the services;
/// the <c>500</c> envelope with <c>X-Trace-Id</c>; literal routes over the fallbacks; and
/// diagnostics that carry the collection state and never a card field, id, or body.
/// </summary>
public sealed class CollectionTransportOutcomeTests
{
    private const string WellFormedId = "60000000-0000-4000-8000-0000000000b1";
    private const string CardBody = """{"card":{"quantity":2,"finish":"foil"}}""";

    private static readonly string ReadToken = TestBearerHandler.Token(ApiScopes.CardsRead);
    private static readonly string WriteToken = TestBearerHandler.Token(ApiScopes.CardsWrite);

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    // Outcome mapping.

    /// <summary>
    /// A create answers <c>201</c> with the group: the public <c>data</c> envelope and
    /// <c>Location: /api/v1/cards/{id}</c>, and the browser's <c>data</c> with the added copy
    /// identifiers and its own <c>Location</c>. An update answers <c>200</c> with no
    /// <c>Location</c>, and the browser's bare summary.
    /// </summary>
    [Fact]
    public async Task SucceededAnswers201OnCreateAnd200OnUpdate()
    {
        var mutations = new ScriptedCollectionMutationService();
        using var host = CollectionTransportTestHost.Create(mutationService: mutations);
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, Cancellation);
        var summary = JsonSerializer.Serialize(CollectionSamples.Priced());

        using (var response = await SendPublicAsync(client, "POST", PublicCards, WriteToken, CardBody))
        {
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            Assert.Equal($"{PublicCards}/{CollectionSamples.CardId:D}", response.Headers.Location?.OriginalString);
            Assert.Equal($$"""{"data":{{summary}}}""", await response.Content.ReadAsStringAsync(Cancellation));
        }

        using (var response = await SendBrowserAsync(browser, "POST", BrowserCards, CardBody))
        {
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            Assert.Equal($"{BrowserCards}/{CollectionSamples.CardId:D}", response.Headers.Location?.OriginalString);
            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Cancellation));
            Assert.Equal(["data", "added_copy_ids", "print_copy_count"], body.RootElement.EnumerateObject().Select(static member => member.Name));
            Assert.Equal(summary, body.RootElement.GetProperty("data").GetRawText());
            Assert.Equal(2, body.RootElement.GetProperty("added_copy_ids").GetArrayLength());
        }

        foreach (var method in new[] { "PATCH", "PUT" })
        {
            using var response = await SendPublicAsync(client, method, $"{PublicCards}/{WellFormedId}", WriteToken, CardBody);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Null(response.Headers.Location);
            Assert.Equal($$"""{"data":{{summary}}}""", await response.Content.ReadAsStringAsync(Cancellation));
        }

        using (var response = await SendBrowserAsync(browser, "PATCH", $"{BrowserCards}/{WellFormedId}", CardBody))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Null(response.Headers.Location);
            Assert.Equal(summary, await response.Content.ReadAsStringAsync(Cancellation));
        }
    }

    [Fact]
    public async Task DeletedAnswersAnEmpty204()
    {
        using var host = CollectionTransportTestHost.Create(mutationService: new ScriptedCollectionMutationService());
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, Cancellation);

        using var publicDelete = await SendPublicAsync(client, "DELETE", $"{PublicCards}/{WellFormedId}", WriteToken);
        using var browserDelete = await SendBrowserAsync(browser, "DELETE", $"{BrowserCards}/{WellFormedId}");

        foreach (var response in new[] { publicDelete, browserDelete })
        {
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
            Assert.Empty(await response.Content.ReadAsByteArrayAsync(Cancellation));
            Assert.Null(response.Content.Headers.ContentType);
            Assert.Null(response.Headers.Location);
        }

        Assert.Single(publicDelete.Headers.GetValues(TraceIdHeader));
    }

    /// <summary>
    /// Field errors are <c>422</c> <c>{"errors": {field: [message, …]}}</c> on
    /// <c>/api/v1</c> and the <c>400</c> validation Problem with the same keys and messages
    /// on the browser, each field's messages in the service's order.
    /// </summary>
    [Fact]
    public async Task InvalidAnswers422OnPublicAndAValidationProblemOnBrowser()
    {
        var errors = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
        {
            ["catalog_print_id"] = ["must reference a catalog print for Magic entries"],
            ["finish"] = ["can't be blank", "must be selected for new collection entries"],
            ["quantity"] = ["is invalid"]
        };
        using var host = CollectionTransportTestHost.Create(
            mutationService: new ScriptedCollectionMutationService { Outcome = _ => new CollectionMutationOutcome.Invalid(errors) });
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, Cancellation);

        foreach (var (method, path, documented) in new[]
                 {
                     ("POST", PublicCards, PublicCards),
                     ("PATCH", $"{PublicCards}/{WellFormedId}", $"{PublicCards}/{{id}}"),
                     ("PUT", $"{PublicCards}/{WellFormedId}", $"{PublicCards}/{{id}}")
                 })
        {
            using var response = await SendPublicAsync(client, method, path, WriteToken, CardBody);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
            using var envelope = await ReadEnvelopeAsync(response);
            AssertErrors(errors, envelope.RootElement.GetProperty("errors"));
            PublicOpenApiDocument.AssertConformsDeeply(documented, 422, Json, envelope.RootElement, method.ToLowerInvariant());
        }

        foreach (var (method, path, documented) in new[]
                 {
                     ("POST", BrowserCards, BrowserCards),
                     ("PATCH", $"{BrowserCards}/{WellFormedId}", $"{BrowserCards}/{{id}}")
                 })
        {
            using var response = await SendBrowserAsync(browser, method, path, CardBody);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            using var problem = await ReadProblemAsync(response);
            Assert.Equal("urn:grimoire:problem:validation", problem.RootElement.GetProperty("type").GetString());
            AssertErrors(errors, problem.RootElement.GetProperty("errors"));
            AppOpenApiDocument.AssertConformsDeeply(documented, 400, ProblemJson, problem.RootElement, method.ToLowerInvariant());
        }

        static void AssertErrors(IReadOnlyDictionary<string, IReadOnlyList<string>> expected, JsonElement actual)
        {
            Assert.Equal(expected.Keys.Order(StringComparer.Ordinal), actual.EnumerateObject().Select(static entry => entry.Name).Order(StringComparer.Ordinal));
            foreach (var (field, messages) in expected)
            {
                Assert.Equal(messages, actual.GetProperty(field).EnumerateArray().Select(static message => message.GetString()));
            }
        }
    }

    /// <summary>
    /// An owned copy with a <c>card</c> that is not an object is the bad-body <c>400</c>:
    /// <c>Bad Request</c> on <c>/api/v1</c>, the <c>card</c> validation Problem on the browser.
    /// </summary>
    [Fact]
    public async Task MalformedCardAnswersTheBadBody400()
    {
        using var host = CollectionTransportTestHost.Create(
            mutationService: new ScriptedCollectionMutationService { Outcome = _ => new CollectionMutationOutcome.MalformedCard() });
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, Cancellation);

        foreach (var method in new[] { "PATCH", "PUT" })
        {
            using var response = await SendPublicAsync(client, method, $"{PublicCards}/{WellFormedId}", WriteToken, """{"card":null}""");
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal(CollectionFailureText.BadRequestDetail, await DetailAsync(response));
        }

        using (var response = await SendBrowserAsync(browser, "PATCH", $"{BrowserCards}/{WellFormedId}", """{"card":"x"}"""))
        {
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            using var problem = await ReadProblemAsync(response);
            Assert.Equal(
                CollectionFailureText.InvalidCardMessage,
                Assert.Single(problem.RootElement.GetProperty("errors").GetProperty("card").EnumerateArray()).GetString());
        }
    }

    /// <summary>
    /// An exhausted deadlock retry is <c>409</c>: <c>errors.detail</c> <c>Conflict</c> on
    /// <c>/api/v1</c>, the collection-conflict Problem on the browser, on every write.
    /// </summary>
    [Fact]
    public async Task ConflictAnswers409OnEveryWrite()
    {
        using var host = CollectionTransportTestHost.Create(
            mutationService: new ScriptedCollectionMutationService { Outcome = _ => new CollectionMutationOutcome.Conflict() });
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, Cancellation);

        foreach (var (method, path) in new[]
                 {
                     ("POST", PublicCards), ("PATCH", $"{PublicCards}/{WellFormedId}"),
                     ("PUT", $"{PublicCards}/{WellFormedId}"), ("DELETE", $"{PublicCards}/{WellFormedId}")
                 })
        {
            using var response = await SendPublicAsync(client, method, path, WriteToken, CardBody);
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Equal(PublicApiFailures.ConflictDetail, await DetailAsync(response));
        }

        foreach (var (method, path, documented) in new[]
                 {
                     ("POST", BrowserCards, BrowserCards), ("PATCH", $"{BrowserCards}/{WellFormedId}", $"{BrowserCards}/{{id}}"),
                     ("DELETE", $"{BrowserCards}/{WellFormedId}", $"{BrowserCards}/{{id}}")
                 })
        {
            using var response = await SendBrowserAsync(browser, method, path, CardBody);
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            using var problem = await ReadProblemAsync(response);
            Assert.Equal(CollectionProblemTypes.Conflict, problem.RootElement.GetProperty("type").GetString());
            AppOpenApiDocument.AssertConformsToResponse(documented, 409, ProblemJson, problem.RootElement, method.ToLowerInvariant());
        }
    }

    [Fact]
    public async Task NotFoundAnswersTheOwnerHidden404()
    {
        using var host = CollectionTransportTestHost.Create(
            reads: new ScriptedCollectionReadService { Item = null },
            mutationService: new ScriptedCollectionMutationService { Outcome = _ => new CollectionMutationOutcome.NotFound() });
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, Cancellation);

        foreach (var (method, token) in new[] { ("GET", ReadToken), ("PATCH", WriteToken), ("PUT", WriteToken), ("DELETE", WriteToken) })
        {
            using var response = await SendPublicAsync(client, method, $"{PublicCards}/{WellFormedId}", token, CardBody);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Equal("""{"errors":{"detail":"Not Found"}}""", await response.Content.ReadAsStringAsync(Cancellation));
        }

        foreach (var method in new[] { "GET", "PATCH", "DELETE" })
        {
            using var response = await SendBrowserAsync(browser, method, $"{BrowserCards}/{WellFormedId}", CardBody);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            using var problem = await ReadProblemAsync(response);
            // No extension member could name the id.
            Assert.Equal(
                ["instance", "status", "title", "traceId", "type"],
                problem.RootElement.EnumerateObject().Select(static member => member.Name).Order(StringComparer.Ordinal));
            Assert.Equal(CollectionProblemTypes.CardNotFound, problem.RootElement.GetProperty("type").GetString());
            Assert.DoesNotContain(WellFormedId, problem.RootElement.GetRawText(), StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>
    /// A service that finds the collection unavailable mid-request answers the same
    /// <c>503</c> as the gate, logs the <c>1720</c>/<c>1721</c> event, and the request event
    /// carries the state token, not <c>available</c>.
    /// </summary>
    [Theory]
    [InlineData(CollectionState.Absent, "absent", 1720)]
    [InlineData(CollectionState.Incompatible, "incompatible", 1721)]
    public async Task UnavailableFromTheServiceAnswers503(CollectionState state, string token, int eventId)
    {
        using var logs = new TestLogCollectorProvider();
        using var host = CollectionTransportTestHost.Create(
            logs: logs,
            mutationService: new ScriptedCollectionMutationService { Outcome = _ => new CollectionMutationOutcome.Unavailable(state) });
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, Cancellation);

        using (var response = await SendPublicAsync(client, "DELETE", $"{PublicCards}/{WellFormedId}", WriteToken))
        {
            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            Assert.Equal(CollectionFailureText.UnavailableDetail, await DetailAsync(response));
        }

        using (var response = await SendBrowserAsync(browser, "POST", BrowserCards, CardBody))
        {
            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            using var problem = await ReadProblemAsync(response);
            Assert.Equal(token, problem.RootElement.GetProperty(CollectionProblemTypes.StateMember).GetString());
        }

        Assert.Equal(2, logs.Entries.Count(entry => entry.EventId.Id == eventId));
        var completions = logs.Entries.Where(IsCompletion).Where(static entry => entry.Properties["route"] is string route && route.Contains("cards", StringComparison.Ordinal)).ToList();
        Assert.Equal(2, completions.Count);
        Assert.All(completions, completion => Assert.Equal(token, completion.Properties["collectionState"]));
    }

    // Representations.

    /// <summary>
    /// One summary record serializes to the same bytes in every answer of both transports:
    /// the sixteen members in order, null members present, decimal strings with their scale,
    /// and lowercase tokens.
    /// </summary>
    [Fact]
    public async Task TheSummaryIsTheSameBytesEverywhere()
    {
        var reads = new ScriptedCollectionReadService();
        using var host = CollectionTransportTestHost.Create(reads: reads, mutationService: new ScriptedCollectionMutationService());
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, Cancellation);
        var summaries = new List<string>();

        using (var body = await JsonAsync(await SendPublicAsync(client, "GET", PublicCards, ReadToken)))
        {
            var data = body.RootElement.GetProperty("data");
            Assert.Equal(2, data.GetArrayLength());
            summaries.Add(data[0].GetRawText());
            AssertManualWire(data[1]);
            PublicOpenApiDocument.AssertConformsDeeply(PublicCards, 200, Json, body.RootElement);
        }

        using (var body = await JsonAsync(await SendPublicAsync(client, "GET", $"{PublicCards}/{WellFormedId}", ReadToken)))
        {
            summaries.Add(body.RootElement.GetProperty("data").GetRawText());
        }

        using (var body = await JsonAsync(await SendPublicAsync(client, "POST", PublicCards, WriteToken, CardBody)))
        {
            summaries.Add(body.RootElement.GetProperty("data").GetRawText());
        }

        using (var body = await JsonAsync(await SendBrowserAsync(browser, "GET", BrowserCards)))
        {
            summaries.Add(body.RootElement.GetProperty("data")[0].GetRawText());
            AssertManualWire(body.RootElement.GetProperty("data")[1]);
        }

        using (var body = await JsonAsync(await SendBrowserAsync(browser, "GET", $"{BrowserCards}/{WellFormedId}")))
        {
            summaries.Add(body.RootElement.GetProperty("data").GetRawText());
        }

        using (var body = await JsonAsync(await SendBrowserAsync(browser, "PATCH", $"{BrowserCards}/{WellFormedId}", CardBody)))
        {
            summaries.Add(body.RootElement.GetRawText());
        }

        Assert.Single(summaries.Distinct());
        using var priced = JsonDocument.Parse(summaries[0]);
        var card = priced.RootElement;
        Assert.Equal(CollectionSamples.SummaryMembers, card.EnumerateObject().Select(static member => member.Name));
        Assert.Equal(CollectionSamples.CardId.ToString("D"), card.GetProperty("id").GetString());
        Assert.Equal(CollectionSamples.PrintId.ToString("D"), card.GetProperty("catalog_print_id").GetString());
        Assert.Equal("mtg", card.GetProperty("game").GetString());
        Assert.Equal("12a", card.GetProperty("collector_number").GetString());
        Assert.Equal(3, card.GetProperty("copy_count").GetInt32());
        Assert.Equal(3, card.GetProperty("quantity").GetInt32());
        Assert.Equal("foil", card.GetProperty("finish").GetString());
        Assert.Equal("light_played", card.GetProperty("condition").GetString());
        Assert.Equal("1.50", card.GetProperty("unit_price_usd").GetString());
        Assert.Equal("4.9500", card.GetProperty("estimated_value_usd").GetString());
        Assert.Equal("$4.95", card.GetProperty("estimated_value_usd_display").GetString());
        Assert.Equal("priced", card.GetProperty("valuation_status").GetString());

        static void AssertManualWire(JsonElement manual)
        {
            Assert.Equal(CollectionSamples.SummaryMembers, manual.EnumerateObject().Select(static member => member.Name));
            Assert.Equal("unknown", manual.GetProperty("finish").GetString());
            Assert.Equal("missing_price", manual.GetProperty("valuation_status").GetString());
            foreach (var member in new[] { "catalog_print_id", "set_code", "collector_number", "notes", "unit_price_usd", "unit_price_usd_display", "estimated_value_usd", "estimated_value_usd_display" })
            {
                Assert.Equal(JsonValueKind.Null, manual.GetProperty(member).ValueKind);
            }
        }
    }

    /// <summary>
    /// The browser list's <c>meta</c> (<c>sort</c>, <c>stats</c>, <c>pricing</c>) and the
    /// browser item's <c>print</c>, member by member in snake_case, against the application
    /// document; <c>/api/v1</c> carries neither.
    /// </summary>
    [Fact]
    public async Task TheBrowserListMetaAndItemPrintCarryTheirMembers()
    {
        using var host = CollectionTransportTestHost.Create(reads: new ScriptedCollectionReadService());
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, Cancellation);

        using (var body = await JsonAsync(await SendBrowserAsync(browser, "GET", $"{BrowserCards}?sort=value_desc")))
        {
            var meta = body.RootElement.GetProperty("meta");
            Assert.Equal("value_desc", meta.GetProperty("sort").GetString());
            var stats = meta.GetProperty("stats");
            Assert.Equal("4.9500", stats.GetProperty("total_value_usd").GetString());
            Assert.Equal("$4.95", stats.GetProperty("total_value_usd_display").GetString());
            Assert.Equal(4, stats.GetProperty("total_copies").GetInt32());
            Assert.Equal(2, stats.GetProperty("unique_cards").GetInt32());
            Assert.Equal(2, stats.GetProperty("different_cards").GetInt32());
            Assert.Equal(1, stats.GetProperty("priced_groups").GetInt32());
            Assert.Equal(0, stats.GetProperty("missing_finish_groups").GetInt32());
            Assert.Equal(1, stats.GetProperty("missing_price_groups").GetInt32());
            var pricing = meta.GetProperty("pricing");
            Assert.Equal("stale", pricing.GetProperty("status").GetString());
            Assert.Equal(
                new DateTimeOffset(2026, 11, 20, 8, 30, 0, TimeSpan.Zero),
                pricing.GetProperty("refreshed_at").GetDateTimeOffset());
            Assert.Equal("Nov 20, 2026, 8:30 AM", pricing.GetProperty("refreshed_at_display").GetString());
            AppOpenApiDocument.AssertConformsDeeply(BrowserCards, 200, Json, body.RootElement);
        }

        using (var body = await JsonAsync(await SendBrowserAsync(browser, "GET", $"{BrowserCards}/{WellFormedId}")))
        {
            Assert.Equal(["data", "print"], body.RootElement.EnumerateObject().Select(static member => member.Name));
            var print = body.RootElement.GetProperty("print");
            Assert.Equal(["oracle_card_id", "set_name", "available_finishes", "default_finish"], print.EnumerateObject().Select(static member => member.Name));
            Assert.Equal(CollectionSamples.OracleCardId.ToString("D"), print.GetProperty("oracle_card_id").GetString());
            Assert.Equal("Sample Set", print.GetProperty("set_name").GetString());
            Assert.Equal(["nonfoil", "foil", "etched"], print.GetProperty("available_finishes").EnumerateArray().Select(static finish => finish.GetString()));
            Assert.Equal("nonfoil", print.GetProperty("default_finish").GetString());
            AppOpenApiDocument.AssertConformsDeeply($"{BrowserCards}/{{id}}", 200, Json, body.RootElement);
        }

        using (var body = await JsonAsync(await SendPublicAsync(client, "GET", $"{PublicCards}/{WellFormedId}", ReadToken)))
        {
            Assert.Equal(["data"], body.RootElement.EnumerateObject().Select(static member => member.Name));
            PublicOpenApiDocument.AssertConformsDeeply($"{PublicCards}/{{id}}", 200, Json, body.RootElement);
        }
    }

    // What the endpoints pass the services.

    /// <summary>
    /// Each transport passes its authenticated user as the owner, the order (always the
    /// default on <c>/api/v1</c>), the bound id, the display locale (a bearer actor's saved
    /// locale over <c>Accept-Language</c>), the transport token, and the raw <c>card</c>.
    /// </summary>
    [Fact]
    public async Task TheEndpointsPassTheAuthenticatedOwnerAndTheRequest()
    {
        var reads = new ScriptedCollectionReadService();
        var mutations = new ScriptedCollectionMutationService();
        using var host = CollectionTransportTestHost.Create(reads: reads, mutationService: mutations, bearerLocale: "en-GB");
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, Cancellation);
        const string Card = """{"quantity":"+3","user_id":"40000000-0000-0000-0000-0000000000f0","unknown":[1,{"a":null}]}""";

        using (var request = new HttpRequestMessage(HttpMethod.Get, $"{PublicCards}?sort=value_desc"))
        {
            request.Headers.Authorization = new("Bearer", ReadToken);
            request.Headers.TryAddWithoutValidation("Accept-Language", "fr-FR");
            using var response = await client.SendAsync(request, Cancellation);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        using (await SendPublicAsync(client, "PUT", $"{PublicCards}/{WellFormedId.ToUpperInvariant()}", WriteToken, $$"""{"card":{{Card}},"other":1}"""))
        {
        }

        using (await SendBrowserAsync(browser, "GET", $"{BrowserCards}?sort=value_desc"))
        {
        }

        using (await SendBrowserAsync(browser, "POST", BrowserCards, $$"""{"card":{{Card}}}"""))
        {
        }

        var received = reads.Received.ToArray();
        Assert.Equal((TestBearerHandler.UserId, CollectionSort.NameIdentity, "en-GB"), (received[0].Owner, received[0].Sort, received[0].Locale));
        Assert.Equal((CollectionTransportTestHost.SessionUserId, CollectionSort.ValueDesc), (received[1].Owner, received[1].Sort));

        var writes = mutations.Received.ToArray();
        Assert.Equal(("update", TestBearerHandler.UserId, Guid.Parse(WellFormedId), Card, "api_v1", "en-GB"), writes[0]);
        Assert.Equal(("create", CollectionTransportTestHost.SessionUserId, (Guid?)null, Card, "app_api"), (writes[1].Kind, writes[1].Owner, writes[1].CardId, writes[1].Card, writes[1].Transport));
    }

    /// <summary>
    /// A duplicated top-level <c>card</c> member keeps the last one when the parameter map
    /// is built.
    /// </summary>
    [Fact]
    public async Task ADuplicatedCardMemberKeepsTheLastOne()
    {
        var mutations = new ScriptedCollectionMutationService();
        using var host = CollectionTransportTestHost.Create(mutationService: mutations);
        using var client = host.CreateClient();

        using var response = await SendPublicAsync(client, "POST", PublicCards, WriteToken, """{"card":"x","card":{"quantity":1}}""");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal("""{"quantity":1}""", Assert.Single(mutations.Received).Card);
    }

    /// <summary>A streamed body over 16 KiB with no <c>Content-Length</c> is malformed too.</summary>
    [Fact]
    public async Task AStreamedBodyOverTheCapIsMalformed()
    {
        var mutations = new ScriptedCollectionMutationService();
        using var host = CollectionTransportTestHost.Create(mutationService: mutations);
        using var client = host.CreateClient();
        var bytes = System.Text.Encoding.UTF8.GetBytes($$$"""{"card":{"notes":"{{{new string('a', CollectionCardBody.MaxBodyBytes)}}}"}}""");
        using var request = new HttpRequestMessage(HttpMethod.Post, PublicCards)
        {
            Content = new StreamContent(new UnseekableStream(bytes))
        };
        request.Content.Headers.ContentType = new("application/json");
        request.Headers.Authorization = new("Bearer", WriteToken);

        using var response = await client.SendAsync(request, Cancellation);

        Assert.Null(request.Content.Headers.ContentLength);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(CollectionFailureText.BadRequestDetail, await DetailAsync(response));
        Assert.Equal(0, mutations.Calls);
    }

    // Failures and routing.

    /// <summary>
    /// An unhandled exception on <c>/api/v1/cards/**</c> is the existing <c>500</c>
    /// <c>errors</c> envelope with <c>X-Trace-Id</c> naming the failure event; on the
    /// browser it is the <c>500</c> Problem with <c>traceId</c>. Neither carries the
    /// exception, and the event carries the collection state.
    /// </summary>
    [Fact]
    public async Task AnUnhandledExceptionIsThe500EnvelopeWithItsTraceIdentifier()
    {
        const string Secret = "collection-exception-secret-5e1f";
        using var logs = new TestLogCollectorProvider();
        using var host = CollectionTransportTestHost.Create(
            logs: logs,
            reads: new ScriptedCollectionReadService { Failure = new InvalidOperationException(Secret) },
            mutationService: new ScriptedCollectionMutationService { Failure = new InvalidOperationException(Secret) });
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, Cancellation);

        foreach (var (method, path, token) in new[]
                 {
                     ("GET", PublicCards, ReadToken), ("POST", PublicCards, WriteToken),
                     ("GET", $"{PublicCards}/{WellFormedId}", ReadToken), ("PATCH", $"{PublicCards}/{WellFormedId}", WriteToken),
                     ("PUT", $"{PublicCards}/{WellFormedId}", WriteToken), ("DELETE", $"{PublicCards}/{WellFormedId}", WriteToken)
                 })
        {
            var before = logs.Entries.Count(LogEvents.IsRequestFailed);
            using var response = await SendPublicAsync(client, method, path, token, CardBody);

            Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
            Assert.Equal(Json, response.Content.Headers.ContentType?.MediaType);
            Assert.Equal("""{"errors":{"detail":"Internal Server Error"}}""", await response.Content.ReadAsStringAsync(Cancellation));
            var failure = Assert.Single(logs.Entries.Where(LogEvents.IsRequestFailed).Skip(before));
            Assert.Equal(Assert.Single(response.Headers.GetValues(TraceIdHeader)), failure.Properties["traceId"]);
            Assert.Equal("available", failure.Properties["collectionState"]);
        }

        foreach (var (method, path) in new[] { ("GET", BrowserCards), ("PATCH", $"{BrowserCards}/{WellFormedId}") })
        {
            using var response = await SendBrowserAsync(browser, method, path, CardBody);
            Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
            using var problem = await ReadProblemAsync(response);
            Assert.DoesNotContain(Secret, problem.RootElement.GetRawText(), StringComparison.Ordinal);
        }

        Assert.DoesNotContain(logs.Entries, static entry => entry.SearchableText.Contains(Secret, StringComparison.Ordinal));
    }

    /// <summary>
    /// The literal collection routes outrank the <c>/api/v1/{**path}</c> and
    /// <c>/app-api/{**path}</c> fallbacks, and anything they do not map falls through to
    /// those fallbacks: a POST to an item, a browser PUT, and deeper paths.
    /// </summary>
    [Fact]
    public async Task LiteralRoutesOutrankTheFallbacksAndOnlyTheirMethodsMatch()
    {
        var mutations = new ScriptedCollectionMutationService();
        var reads = new ScriptedCollectionReadService();
        using var host = CollectionTransportTestHost.Create(reads: reads, mutationService: mutations);
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, Cancellation);
        var both = TestBearerHandler.Token(ApiScopes.CardsRead, ApiScopes.CardsWrite);

        // The anonymous /api/v1 fallback answers 404; a collection route answers 401.
        using (var response = await SendPublicAsync(client, "GET", PublicCards, token: null))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        foreach (var (method, path) in new[]
                 {
                     ("POST", $"{PublicCards}/{WellFormedId}"), ("PATCH", PublicCards),
                     ("GET", $"{PublicCards}/{WellFormedId}/prints"), ("DELETE", PublicCards)
                 })
        {
            using var response = await SendPublicAsync(client, method, path, both, CardBody);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Equal("""{"errors":{"detail":"Not Found"}}""", await response.Content.ReadAsStringAsync(Cancellation));
        }

        foreach (var (method, path) in new[]
                 {
                     ("PUT", $"{BrowserCards}/{WellFormedId}"), ("POST", $"{BrowserCards}/{WellFormedId}"),
                     ("GET", $"{BrowserCards}/{WellFormedId}/print"), ("GET", "/app-api/collection")
                 })
        {
            using var response = await SendBrowserAsync(browser, method, path, CardBody);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            using var problem = await ReadProblemAsync(response);
            Assert.NotEqual(CollectionProblemTypes.CardNotFound, problem.RootElement.GetProperty("type").GetString());
        }

        Assert.Equal(0, mutations.Calls);
        Assert.Equal(0, reads.Calls);
    }

    // Diagnostics.

    /// <summary>
    /// Every collection request event names the route template and, once the gate ran, the
    /// collection state; one refused before the gate carries none. No log line carries a
    /// card field, a card id, a body, or an owner id.
    /// </summary>
    [Fact]
    public async Task DiagnosticsCarryTheStateAndNeverCardContent()
    {
        const string NameSecret = "Secret Card Name 7d21";
        const string NotesSecret = "secret-notes-0b9a";
        using var logs = new TestLogCollectorProvider();
        using var host = CollectionTransportTestHost.Create(
            logs: logs,
            reads: new ScriptedCollectionReadService(),
            mutationService: new ScriptedCollectionMutationService());
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, Cancellation);
        var body = $$$"""{"card":{"name":"{{{NameSecret}}}","notes":"{{{NotesSecret}}}","quantity":1}}""";

        using (await SendPublicAsync(client, "POST", PublicCards, WriteToken, body))
        {
        }

        using (await SendPublicAsync(client, "PATCH", $"{PublicCards}/{WellFormedId}", WriteToken, body))
        {
        }

        using (await SendPublicAsync(client, "PATCH", $"{PublicCards}/{WellFormedId}", ReadToken, body))
        {
        }

        using (await SendPublicAsync(client, "PATCH", $"{PublicCards}/{WellFormedId}", WriteToken, "{not json"))
        {
        }

        using (await SendBrowserAsync(browser, "PATCH", $"{BrowserCards}/{WellFormedId}", body))
        {
        }

        using (await SendBrowserAsync(browser, "GET", $"{BrowserCards}/not-a-uuid-{NotesSecret}"))
        {
        }

        var completions = logs.Entries.Where(IsCompletion).Where(static entry => entry.Properties["route"] is string route && route.Contains("/cards", StringComparison.Ordinal)).ToList();
        Assert.Equal(6, completions.Count);
        Assert.Equal(
            ["/api/v1/cards/", "/api/v1/cards/{id}", "/api/v1/cards/{id}", "/api/v1/cards/{id}", "/app-api/collection/cards/{id}", "/app-api/collection/cards/{id}"],
            completions.Select(static entry => entry.Properties["route"] as string));
        Assert.Equal(
            ["available", "available", null, "available", "available", "available"],
            completions.Select(static entry => entry.Properties["collectionState"] as string));

        var emitted = string.Join('\n', logs.Entries.Select(static entry => entry.SearchableText));
        foreach (var secret in new[]
                 {
                     NameSecret, NotesSecret, WellFormedId, CollectionSamples.CardId.ToString("D"), "Sample Card",
                     TestBearerHandler.UserId.ToString("D"), CollectionTransportTestHost.SessionUserId.ToString("D"), "not json"
                 })
        {
            Assert.DoesNotContain(secret, emitted, StringComparison.OrdinalIgnoreCase);
        }
    }

    private static bool IsCompletion(CapturedLogEntry entry) =>
        LogEvents.IsRequestCompleted(entry) || LogEvents.IsRequestFailed(entry);

    private static async Task<JsonDocument> JsonAsync(HttpResponseMessage response)
    {
        using (response)
        {
            Assert.True(response.IsSuccessStatusCode, $"status {(int)response.StatusCode}");
            return JsonDocument.Parse(await response.Content.ReadAsStringAsync(Cancellation));
        }
    }

    /// <summary>A body stream that cannot report its length, so the request is sent without <c>Content-Length</c>.</summary>
    private sealed class UnseekableStream(byte[] bytes) : Stream
    {
        private readonly MemoryStream inner = new(bytes);

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                inner.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
