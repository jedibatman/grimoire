using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Features.Collection.Contracts;
using Grimoire.Server.Features.Collection.Internal.Http;
using Grimoire.Server.IntegrationTests.Accounts;
using Grimoire.Server.IntegrationTests.Catalog;
using Grimoire.Server.IntegrationTests.Diagnostics;
using Grimoire.Server.IntegrationTests.OpenApi;

namespace Grimoire.Server.IntegrationTests.Collection;

/// <summary>
/// The two collection transports against a collection-state double and the Slice 2
/// services, with no database (migrate-collection design Decision 7). The check order is
/// scope (by policy) and, for browser writes, the request protections; then the collection
/// gate; then, for create and update, the media type and the <c>card</c> envelope; then the
/// identifier; and only then the service.
/// </summary>
public sealed class CollectionTransportContractTests
{
    private const string ProblemJson = "application/problem+json";
    private const string Json = "application/json";
    private const string WellFormedId = "60000000-0000-0000-0000-000000000001";
    private const string PublicCards = "/api/v1/cards";
    private const string BrowserCards = "/app-api/collection/cards";
    private const string ValidBody = """{"card":{"quantity":1,"finish":"nonfoil"}}""";

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public static TheoryData<string, string, string> PublicOperations() => new()
    {
        { "GET", PublicCards, ApiScopes.CardsRead },
        { "POST", PublicCards, ApiScopes.CardsWrite },
        { "GET", $"{PublicCards}/{WellFormedId}", ApiScopes.CardsRead },
        { "PATCH", $"{PublicCards}/{WellFormedId}", ApiScopes.CardsWrite },
        { "PUT", $"{PublicCards}/{WellFormedId}", ApiScopes.CardsWrite },
        { "DELETE", $"{PublicCards}/{WellFormedId}", ApiScopes.CardsWrite }
    };

    public static TheoryData<string, string> BrowserOperations() => new()
    {
        { "GET", BrowserCards },
        { "POST", BrowserCards },
        { "GET", $"{BrowserCards}/{WellFormedId}" },
        { "PATCH", $"{BrowserCards}/{WellFormedId}" },
        { "DELETE", $"{BrowserCards}/{WellFormedId}" }
    };

    // Scope, before the gate.

    [Theory]
    [MemberData(nameof(PublicOperations))]
    public async Task PublicTransportChecksScopeBeforeTheGate(string method, string path, string scope)
    {
        using var host = CollectionTransportTestHost.Create(CollectionState.Absent);
        using var client = host.CreateClient();
        var other = scope == ApiScopes.CardsRead ? ApiScopes.CardsWrite : ApiScopes.CardsRead;

        using var anonymous = await SendPublicAsync(client, method, path, token: null, ValidBody);
        using var wrongScope = await SendPublicAsync(client, method, path, TestBearerHandler.Token(other, ApiScopes.CatalogRead), ValidBody);

        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, wrongScope.StatusCode);
        using (var envelope = await ReadEnvelopeAsync(wrongScope))
        {
            Assert.Equal(JsonValueKind.Object, envelope.RootElement.GetProperty("errors").ValueKind);
        }

        Assert.Equal(0, host.Probe.Calls);
        Assert.Equal(0, host.Mutations.Calls);
    }

    [Theory]
    [MemberData(nameof(BrowserOperations))]
    public async Task BrowserTransportRefusesARequestWithNoSessionBeforeTheGate(string method, string path)
    {
        using var host = CollectionTransportTestHost.Create(CollectionState.Absent);
        using var client = host.CreateClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", TestBearerHandler.Token(ApiScopes.CardsRead, ApiScopes.CardsWrite));

        using var response = await client.SendAsync(request, Cancellation);
        using var problem = await ReadProblemAsync(response);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("urn:grimoire:problem:unauthenticated", problem.RootElement.GetProperty("type").GetString());
        Assert.Equal(0, host.Probe.Calls);
    }

    /// <summary>A browser write without the antiforgery token is refused before the gate.</summary>
    [Theory]
    [InlineData("POST", BrowserCards)]
    [InlineData("PATCH", $"{BrowserCards}/{WellFormedId}")]
    [InlineData("DELETE", $"{BrowserCards}/{WellFormedId}")]
    public async Task BrowserWritesRequireTheRequestProtectionsBeforeTheGate(string method, string path)
    {
        using var host = CollectionTransportTestHost.Create(CollectionState.Absent);
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, Cancellation);
        browser.AntiforgeryToken = null;

        using var response = await SendBrowserAsync(browser, method, path, ValidBody);
        using var problem = await ReadProblemAsync(response);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("urn:grimoire:problem:antiforgery", problem.RootElement.GetProperty("type").GetString());
        Assert.Equal(0, host.Probe.Calls);
    }

    // The gate, before the body and the identifier.

    /// <summary>
    /// An unavailable collection answers <c>503</c> before the body or the identifier is
    /// read: the public envelope with the fixed detail, and the browser problem with
    /// <c>collectionState</c>. One <c>1720</c>/<c>1721</c> event names the transport and
    /// state, and the request event (<c>1001</c>, as for every <c>5xx</c>) carries the state.
    /// </summary>
    [Theory]
    [InlineData(CollectionState.Absent, "absent", 1720)]
    [InlineData(CollectionState.Incompatible, "incompatible", 1721)]
    public async Task AnUnavailableCollectionAnswers503BeforeTheBodyOrIdentifier(CollectionState state, string token, int eventId)
    {
        using var logs = new TestLogCollectorProvider();
        using var host = CollectionTransportTestHost.Create(state, logs);
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, Cancellation);
        const string Write = $"{TestBearerHandler.Prefix}{ApiScopes.CardsWrite}";

        using (var publicWrite = await SendPublicAsync(client, "PATCH", $"{PublicCards}/not-a-uuid", Write, "{not json", "text/plain"))
        {
            Assert.Equal(HttpStatusCode.ServiceUnavailable, publicWrite.StatusCode);
            using var envelope = await ReadEnvelopeAsync(publicWrite);
            Assert.Equal(CollectionFailureText.UnavailableDetail, envelope.RootElement.GetProperty("errors").GetProperty("detail").GetString());
        }

        using (var browserWrite = await SendBrowserAsync(browser, "PATCH", $"{BrowserCards}/not-a-uuid", "{not json", "text/plain"))
        {
            Assert.Equal(HttpStatusCode.ServiceUnavailable, browserWrite.StatusCode);
            using var problem = await ReadProblemAsync(browserWrite);
            Assert.Equal(CollectionProblemTypes.Unavailable, problem.RootElement.GetProperty("type").GetString());
            Assert.Equal(token, problem.RootElement.GetProperty(CollectionProblemTypes.StateMember).GetString());
            Assert.Equal(503, problem.RootElement.GetProperty("status").GetInt32());
            TargetOpenApiDocument.AssertConformsToResponse("/app-api/collection/cards/{id}", 503, ProblemJson, problem.RootElement, "patch");
        }

        using (var browserList = await browser.SendAsync(new HttpRequestMessage(HttpMethod.Get, BrowserCards), Cancellation))
        {
            Assert.Equal(HttpStatusCode.ServiceUnavailable, browserList.StatusCode);
        }

        Assert.Equal(0, host.Mutations.Calls);
        var unavailable = logs.Entries.Where(entry => entry.EventId.Id == eventId).ToList();
        Assert.Equal(3, unavailable.Count);
        Assert.Contains(unavailable, static entry => entry.Properties["transport"] as string == "api_v1");
        Assert.Contains(unavailable, static entry => entry.Properties["transport"] as string == "app_api");
        Assert.Contains(
            logs.Entries,
            entry => entry.EventId.Id == 1001 && entry.Properties.TryGetValue("collectionState", out var value) && value as string == token);
    }

    // Media type and envelope, before the identifier.

    [Theory]
    [InlineData("POST", PublicCards)]
    [InlineData("PATCH", $"{PublicCards}/{WellFormedId}")]
    [InlineData("PUT", $"{PublicCards}/not-a-uuid")]
    public async Task PublicWritesRefuseANonJsonMediaTypeWith415(string method, string path)
    {
        using var host = CollectionTransportTestHost.Create();
        using var client = host.CreateClient();

        using var response = await SendPublicAsync(client, method, path, TestBearerHandler.Token(ApiScopes.CardsWrite), ValidBody, "text/plain");
        using var envelope = await ReadEnvelopeAsync(response);

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
        Assert.Equal(PublicApiFailures.UnsupportedMediaTypeDetail, envelope.RootElement.GetProperty("errors").GetProperty("detail").GetString());
        Assert.Equal(0, host.Mutations.Calls);
    }

    public static TheoryData<string> MalformedBodies() => new()
    {
        "",
        "{not json",
        "[1,2]",
        "\"card\"",
        """{"cards":{}}""",
        """{"card":{"quantity":1}""", // truncated
        $$$"""{"card":{"notes":"{{{new string('a', CollectionCardBody.MaxBodyBytes)}}}"}}""" // over the 16 KiB cap
    };

    /// <summary>
    /// A malformed body, a non-object root, or a missing <c>card</c> is <c>400</c> before the
    /// identifier: even a malformed id answers the body refusal.
    /// </summary>
    [Theory]
    [MemberData(nameof(MalformedBodies))]
    public async Task AMalformedEnvelopeIs400BeforeTheIdentifier(string body)
    {
        using var host = CollectionTransportTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, Cancellation);
        var write = TestBearerHandler.Token(ApiScopes.CardsWrite);

        foreach (var (method, path) in new[] { ("POST", PublicCards), ("PATCH", $"{PublicCards}/not-a-uuid"), ("PUT", $"{PublicCards}/{WellFormedId}") })
        {
            using var response = await SendPublicAsync(client, method, path, write, body);
            using var envelope = await ReadEnvelopeAsync(response);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal(CollectionFailureText.BadRequestDetail, envelope.RootElement.GetProperty("errors").GetProperty("detail").GetString());
        }

        foreach (var (method, path) in new[] { ("POST", BrowserCards), ("PATCH", $"{BrowserCards}/not-a-uuid") })
        {
            using var response = await SendBrowserAsync(browser, method, path, body);
            using var problem = await ReadProblemAsync(response);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal("urn:grimoire:problem:validation", problem.RootElement.GetProperty("type").GetString());
            Assert.Equal(
                CollectionFailureText.InvalidCardMessage,
                Assert.Single(problem.RootElement.GetProperty("errors").GetProperty("card").EnumerateArray()).GetString());
        }

        Assert.Equal(0, host.Mutations.Calls);
    }

    /// <summary>A browser write with a non-JSON media type is the same <c>card</c> validation problem.</summary>
    [Fact]
    public async Task ABrowserWriteWithANonJsonMediaTypeIsAValidationProblem()
    {
        using var host = CollectionTransportTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, Cancellation);

        using var response = await SendBrowserAsync(browser, "POST", BrowserCards, ValidBody, "text/plain");
        using var problem = await ReadProblemAsync(response);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("urn:grimoire:problem:validation", problem.RootElement.GetProperty("type").GetString());
        Assert.True(problem.RootElement.GetProperty("errors").TryGetProperty("card", out _));
        Assert.Equal(0, host.Mutations.Calls);
    }

    /// <summary>With no identifier to check, a create whose <c>card</c> is not an object fails at the transport.</summary>
    [Theory]
    [InlineData("""{"card":"x"}""")]
    [InlineData("""{"card":null}""")]
    [InlineData("""{"card":[]}""")]
    public async Task ACreateWithANonObjectCardIs400(string body)
    {
        using var host = CollectionTransportTestHost.Create();
        using var client = host.CreateClient();

        using var response = await SendPublicAsync(client, "POST", PublicCards, TestBearerHandler.Token(ApiScopes.CardsWrite), body);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, host.Mutations.Calls);
    }

    /// <summary>A missing <c>Content-Type</c> is read as JSON, as Phoenix's parser reads it.</summary>
    [Fact]
    public async Task AMissingContentTypeIsReadAsJson()
    {
        using var host = CollectionTransportTestHost.Create();
        using var client = host.CreateClient();

        using var response = await SendPublicAsync(client, "POST", PublicCards, TestBearerHandler.Token(ApiScopes.CardsWrite), ValidBody, contentType: null);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(1, host.Mutations.Calls);
        Assert.Equal(JsonValueKind.Object, host.Mutations.LastCardKind);
        Assert.Equal("api_v1", host.Mutations.LastTransport);
    }

    // The identifier, before the service.

    public static TheoryData<string> MalformedIdentifiers() => new()
    {
        "not-a-uuid",
        "60000000000000000000000000000001",
        "{60000000-0000-0000-0000-000000000001}",
        "60000000-0000-0000-0000-0000000000011"
    };

    [Theory]
    [MemberData(nameof(MalformedIdentifiers))]
    public async Task AMalformedIdentifierIs400OnPublicAnd404OnBrowser(string id)
    {
        using var host = CollectionTransportTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, Cancellation);
        var read = TestBearerHandler.Token(ApiScopes.CardsRead);
        var write = TestBearerHandler.Token(ApiScopes.CardsWrite);

        foreach (var (method, token) in new[] { ("GET", read), ("PATCH", write), ("PUT", write), ("DELETE", write) })
        {
            using var response = await SendPublicAsync(client, method, $"{PublicCards}/{id}", token, ValidBody);
            using var envelope = await ReadEnvelopeAsync(response);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal(CollectionFailureText.BadRequestDetail, envelope.RootElement.GetProperty("errors").GetProperty("detail").GetString());
        }

        foreach (var method in new[] { "GET", "PATCH", "DELETE" })
        {
            using var response = await SendBrowserAsync(browser, method, $"{BrowserCards}/{id}", method == "GET" ? null : ValidBody);
            using var problem = await ReadProblemAsync(response);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Equal(CollectionProblemTypes.CardNotFound, problem.RootElement.GetProperty("type").GetString());
        }

        Assert.Equal(0, host.Mutations.Calls);
    }

    /// <summary>An uppercase identifier is the same card: the 36-character form binds in either case.</summary>
    [Fact]
    public async Task AnUppercaseIdentifierReachesTheService()
    {
        using var host = CollectionTransportTestHost.Create();
        using var client = host.CreateClient();
        var id = "ABCDEF00-0000-4000-8000-0000000000AB";

        using var response = await SendPublicAsync(client, "DELETE", $"{PublicCards}/{id}", TestBearerHandler.Token(ApiScopes.CardsWrite), null);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(Guid.Parse(id), host.Mutations.LastCardId);
    }

    // The Slice 2 services.

    /// <summary>
    /// Against the Slice 2 stub, ownership comes before the card member's type: an update of
    /// an unknown copy with <c>card: null</c> is not found, not a bad body.
    /// </summary>
    [Fact]
    public async Task AnUpdateOfAnUnknownCopyIsNotFoundBeforeTheCardType()
    {
        using var logs = new TestLogCollectorProvider();
        using var host = CollectionTransportTestHost.Create(logs: logs, useStub: true);
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, Cancellation);

        using (var response = await SendPublicAsync(client, "PATCH", $"{PublicCards}/{WellFormedId}", TestBearerHandler.Token(ApiScopes.CardsWrite), """{"card":null}"""))
        {
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            using var envelope = await ReadEnvelopeAsync(response);
            Assert.Equal("Not Found", envelope.RootElement.GetProperty("errors").GetProperty("detail").GetString());
        }

        using (var response = await SendBrowserAsync(browser, "PATCH", $"{BrowserCards}/{WellFormedId}", """{"card":7}"""))
        {
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            using var problem = await ReadProblemAsync(response);
            TargetOpenApiDocument.AssertConformsToResponse("/app-api/collection/cards/{id}", 404, ProblemJson, problem.RootElement, "patch");
        }

        Assert.Equal(2, logs.Entries.Count(static entry => entry.EventId.Id == 1715));
    }

    /// <summary>The stub reads answer an empty list and no card, in each transport's shape.</summary>
    [Fact]
    public async Task TheStubReadsAnswerAnEmptyCollection()
    {
        using var host = CollectionTransportTestHost.Create(useStub: true);
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, Cancellation);

        using (var list = await SendPublicAsync(client, "GET", PublicCards, TestBearerHandler.Token(ApiScopes.CardsRead), null))
        {
            Assert.Equal(HttpStatusCode.OK, list.StatusCode);
            using var body = JsonDocument.Parse(await list.Content.ReadAsStringAsync(Cancellation));
            Assert.Empty(body.RootElement.GetProperty("data").EnumerateArray());
            PublicOpenApiDocument.AssertConformsDeeply(PublicCards, 200, Json, body.RootElement);
        }

        using (var list = await browser.SendAsync(new HttpRequestMessage(HttpMethod.Get, $"{BrowserCards}?sort=value_desc"), Cancellation))
        {
            Assert.Equal(HttpStatusCode.OK, list.StatusCode);
            using var body = JsonDocument.Parse(await list.Content.ReadAsStringAsync(Cancellation));
            Assert.Empty(body.RootElement.GetProperty("data").EnumerateArray());
            TargetOpenApiDocument.AssertConformsDeeply(BrowserCards, 200, Json, body.RootElement);
        }

        using (var item = await SendPublicAsync(client, "GET", $"{PublicCards}/{WellFormedId}", TestBearerHandler.Token(ApiScopes.CardsRead), null))
        {
            Assert.Equal(HttpStatusCode.NotFound, item.StatusCode);
        }
    }

    /// <summary>The stub create answers the collection conflict on both transports.</summary>
    [Fact]
    public async Task TheStubCreateAnswersConflict()
    {
        using var host = CollectionTransportTestHost.Create(useStub: true);
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, Cancellation);

        using (var response = await SendPublicAsync(client, "POST", PublicCards, TestBearerHandler.Token(ApiScopes.CardsWrite), ValidBody))
        {
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            using var envelope = await ReadEnvelopeAsync(response);
            Assert.Equal(PublicApiFailures.ConflictDetail, envelope.RootElement.GetProperty("errors").GetProperty("detail").GetString());
        }

        using (var response = await SendBrowserAsync(browser, "POST", BrowserCards, ValidBody))
        {
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            using var problem = await ReadProblemAsync(response);
            Assert.Equal(CollectionProblemTypes.Conflict, problem.RootElement.GetProperty("type").GetString());
        }
    }

    private static async Task<HttpResponseMessage> SendPublicAsync(
        HttpClient client,
        string method,
        string path,
        string? token,
        string? body,
        string? contentType = Json)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        if (body is not null && method is not ("GET" or "DELETE"))
        {
            request.Content = Content(body, contentType);
        }

        return await client.SendAsync(request, Cancellation);
    }

    private static async Task<HttpResponseMessage> SendBrowserAsync(
        AccountBrowser browser,
        string method,
        string path,
        string? body,
        string? contentType = Json)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (body is not null)
        {
            request.Content = Content(body, contentType);
        }

        if (browser.AntiforgeryToken is { } antiforgery)
        {
            request.Headers.Add("X-XSRF-TOKEN", antiforgery);
        }

        if (browser.ExpectedUser is { } expected)
        {
            request.Headers.Add("X-Grimoire-Expected-User", expected.ToString("D"));
        }

        return await browser.SendAsync(request, Cancellation);
    }

    private static ByteArrayContent Content(string body, string? contentType)
    {
        var content = new ByteArrayContent(Encoding.UTF8.GetBytes(body));
        if (contentType is not null)
        {
            content.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        }

        return content;
    }

    private static async Task<JsonDocument> ReadProblemAsync(HttpResponseMessage response)
    {
        Assert.Equal(ProblemJson, response.Content.Headers.ContentType?.MediaType);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync(Cancellation));
    }

    private static async Task<JsonDocument> ReadEnvelopeAsync(HttpResponseMessage response)
    {
        Assert.Equal(Json, response.Content.Headers.ContentType?.MediaType);
        var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Cancellation));
        Assert.Equal(["errors"], document.RootElement.EnumerateObject().Select(static entry => entry.Name));
        return document;
    }
}
