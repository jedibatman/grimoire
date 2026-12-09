using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.IntegrationTests.Accounts;
using Grimoire.Server.IntegrationTests.Catalog;

namespace Grimoire.Server.IntegrationTests.Collection;

/// <summary>
/// What the world-based collection suites (<see cref="CollectionIdorSuite"/> and
/// <see cref="CollectionRoundTripSuite"/>) need from a host: a client for both transports,
/// the three owners, a way to put a group in an owner's collection, a digest of an owner's
/// rows, and an observation of what reached the collection services. The suites assert only
/// through these members and HTTP, so the same tests run against the in-memory services
/// (<see cref="InMemoryCollectionTransportWorld"/>) and against the real services over
/// PostgreSQL (<see cref="PostgreSqlCollectionTransportWorld"/>).
/// <para>
/// Every world starts with an empty collection for each of its owners, and with whatever
/// fixed user rows the owners need: on PostgreSQL, a <c>users</c> row for
/// <see cref="TestBearerHandler.UserId"/>, <see cref="CollectionTransportTestHost.SessionUserId"/>,
/// and <see cref="ForeignOwner"/>, because each <c>cards</c> row references its owner.
/// </para>
/// </summary>
internal abstract class CollectionTransportWorld : IDisposable
{
    /// <summary>A client with no cookie; bearer requests add their own token.</summary>
    public abstract HttpClient Client { get; }

    /// <summary>The bearer test user, <see cref="TestBearerHandler.UserId"/> unless a world authenticates another.</summary>
    public virtual Guid BearerOwner => TestBearerHandler.UserId;

    /// <summary>The signed-in browser user, <see cref="CollectionTransportTestHost.SessionUserId"/> unless a world signs in another.</summary>
    public virtual Guid SessionOwner => CollectionTransportTestHost.SessionUserId;

    /// <summary>A third user neither transport authenticates as.</summary>
    public Guid ForeignOwner { get; } = Guid.Parse("40000000-0000-0000-0000-0000000000f0");

    /// <summary>The number of read and mutation service calls so far.</summary>
    public abstract int ServiceCalls { get; }

    /// <summary>Every owner the endpoints passed a read or mutation service.</summary>
    public abstract IReadOnlyCollection<Guid> ObservedOwners { get; }

    /// <summary>A browser signed in as <see cref="SessionOwner"/> with its antiforgery token and expected user.</summary>
    public abstract Task<AccountBrowser> CreateBrowserAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Puts one manual group (game <c>other</c>, finish <c>nonfoil</c>, condition
    /// <c>near_mint</c>, no notes) of <paramref name="copies"/> copies in
    /// <paramref name="owner"/>'s collection and answers its representative copy id.
    /// </summary>
    public abstract Task<Guid> SeedGroupAsync(Guid owner, string name, int copies, CancellationToken cancellationToken);

    /// <summary>A digest of every row <paramref name="owner"/> owns, ids and timestamps included.</summary>
    public abstract Task<string> DigestAsync(Guid owner, CancellationToken cancellationToken);

    /// <summary>
    /// How many copies <paramref name="owner"/> holds: the stored <c>cards</c> rows on
    /// PostgreSQL, the summed group sizes in memory. Reading it calls no collection service.
    /// </summary>
    public abstract Task<int> CopyCountAsync(Guid owner, CancellationToken cancellationToken);

    public abstract void Dispose();
}

/// <summary>The in-memory world: the transport test host over <see cref="InMemoryCollectionServices"/>.</summary>
internal sealed partial class InMemoryCollectionTransportWorld : CollectionTransportWorld
{
    private readonly CollectionTransportTestHost host;
    private readonly InMemoryCollectionServices services;
    private readonly HttpClient client;

    public InMemoryCollectionTransportWorld()
    {
        services = new InMemoryCollectionServices();
        host = CollectionTransportTestHost.Create(reads: services, mutationService: services, searchReads: services);
        client = host.CreateClient();
    }

    public override HttpClient Client => client;

    public override int ServiceCalls => services.Calls;

    public override IReadOnlyCollection<Guid> ObservedOwners => [.. services.ObservedOwners];

    public override Task<AccountBrowser> CreateBrowserAsync(CancellationToken cancellationToken) =>
        host.CreateBrowserAsync(client, cancellationToken);

    public override Task<Guid> SeedGroupAsync(Guid owner, string name, int copies, CancellationToken cancellationToken) =>
        Task.FromResult(services.Seed(owner, name, copies));

    public override Task<string> DigestAsync(Guid owner, CancellationToken cancellationToken) =>
        Task.FromResult(services.Digest(owner));

    /// <summary>Sums the <c>Copies</c> of each group line in the digest, which calls no service.</summary>
    public override Task<int> CopyCountAsync(Guid owner, CancellationToken cancellationToken) =>
        Task.FromResult(CopiesPattern()
            .Matches(services.Digest(owner))
            .Sum(static match => int.Parse(match.Groups[1].ValueSpan, CultureInfo.InvariantCulture)));

    public override void Dispose()
    {
        client.Dispose();
        host.Dispose();
    }

    [GeneratedRegex(@"\bCopies = (\d+)\b", RegexOptions.CultureInvariant)]
    private static partial Regex CopiesPattern();
}

/// <summary>One response reduced to what must match byte for byte: status, headers, and body, without the trace identifier.</summary>
internal sealed record NormalizedCollectionResponse(int Status, string Headers, string Body);

/// <summary>Requests and response readers shared by the collection transport suites.</summary>
internal static class CollectionHttp
{
    public const string ProblemJson = "application/problem+json";
    public const string Json = "application/json";
    public const string PublicCards = "/api/v1/cards";
    public const string BrowserCards = "/app-api/collection/cards";
    public const string TraceIdHeader = "X-Trace-Id";

    /// <summary>Headers that legitimately differ between two otherwise identical answers.</summary>
    private static readonly HashSet<string> VaryingHeaders = new(StringComparer.OrdinalIgnoreCase) { "Date", TraceIdHeader };

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public static async Task<HttpResponseMessage> SendPublicAsync(
        HttpClient client,
        string method,
        string path,
        string? token,
        string? body = null,
        string? contentType = Json,
        string? cookie = null)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        if (cookie is not null)
        {
            request.Headers.Add("Cookie", cookie);
        }

        if (body is not null && method is not ("GET" or "DELETE"))
        {
            request.Content = Content(body, contentType);
        }

        return await client.SendAsync(request, Cancellation);
    }

    public static async Task<HttpResponseMessage> SendBrowserAsync(
        AccountBrowser browser,
        string method,
        string path,
        string? body = null,
        string? contentType = Json,
        string? bearer = null)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (body is not null && method is not ("GET" or "DELETE"))
        {
            request.Content = Content(body, contentType);
        }

        if (method is not "GET")
        {
            if (browser.AntiforgeryToken is { } antiforgery)
            {
                request.Headers.Add("X-XSRF-TOKEN", antiforgery);
            }

            if (browser.ExpectedUser is { } expected)
            {
                request.Headers.Add("X-Grimoire-Expected-User", expected.ToString("D"));
            }
        }

        if (bearer is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        }

        return await browser.SendAsync(request, Cancellation);
    }

    public static ByteArrayContent Content(string body, string? contentType)
    {
        var content = new ByteArrayContent(Encoding.UTF8.GetBytes(body));
        if (contentType is not null)
        {
            content.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        }

        return content;
    }

    /// <summary>A Problem Details body; asserts the media type and a trace identifier.</summary>
    public static async Task<JsonDocument> ReadProblemAsync(HttpResponseMessage response)
    {
        Assert.Equal(ProblemJson, response.Content.Headers.ContentType?.MediaType);
        var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Cancellation));
        Assert.False(string.IsNullOrWhiteSpace(document.RootElement.GetProperty("traceId").GetString()));
        return document;
    }

    /// <summary>A public <c>errors</c> envelope; asserts the media type and that <c>errors</c> is the only member.</summary>
    public static async Task<JsonDocument> ReadEnvelopeAsync(HttpResponseMessage response)
    {
        Assert.Equal(Json, response.Content.Headers.ContentType?.MediaType);
        var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Cancellation));
        Assert.Equal(["errors"], document.RootElement.EnumerateObject().Select(static entry => entry.Name));
        return document;
    }

    public static async Task<string?> DetailAsync(HttpResponseMessage response)
    {
        using var envelope = await ReadEnvelopeAsync(response);
        return envelope.RootElement.GetProperty("errors").GetProperty("detail").GetString();
    }

    /// <summary>
    /// The bearer policies' exact <c>401</c>: <c>WWW-Authenticate: Bearer error="invalid_token"</c>,
    /// no cookie, and <c>{"errors":{"detail":…}}</c> with the fixed string detail and nothing else.
    /// </summary>
    public static Task AssertInvalidTokenAsync(HttpResponseMessage response, string because) =>
        AssertBearerRefusalAsync(
            response,
            401,
            PublicApiFailures.InvalidTokenChallenge,
            $$$"""{"errors":{"detail":{{{JsonSerializer.Serialize(PublicApiFailures.InvalidTokenDetail)}}}}}""",
            because);

    /// <summary>
    /// The bearer policies' exact scope <c>403</c>: <c>WWW-Authenticate: Bearer error="insufficient_scope"</c>
    /// and <c>{"errors":{"detail":…,"required_scopes":[scope]}}</c>.
    /// </summary>
    public static Task AssertInsufficientScopeAsync(HttpResponseMessage response, string scope, string because) =>
        AssertBearerRefusalAsync(
            response,
            403,
            PublicApiFailures.InsufficientScopeChallenge,
            $$$"""{"errors":{"detail":{{{JsonSerializer.Serialize(PublicApiFailures.InsufficientScopeDetail)}}},"required_scopes":[{{{JsonSerializer.Serialize(scope)}}}]}}""",
            because);

    private static async Task AssertBearerRefusalAsync(
        HttpResponseMessage response,
        int status,
        string challenge,
        string body,
        string because)
    {
        var actual = await response.Content.ReadAsStringAsync(Cancellation);
        Assert.True((int)response.StatusCode == status, $"{because}: expected {status}, got {(int)response.StatusCode}: {actual}");
        Assert.Equal(Json, response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(challenge, Assert.Single(response.Headers.GetValues("WWW-Authenticate")));
        Assert.False(response.Headers.Contains("Set-Cookie"), because);
        Assert.Equal(body, actual);
    }

    /// <summary>
    /// The status, every header except <c>Date</c> and <c>X-Trace-Id</c>, and the body with
    /// a Problem's <c>traceId</c> removed, so two answers compare byte for byte apart from
    /// the trace identifier.
    /// </summary>
    public static async Task<NormalizedCollectionResponse> NormalizeAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync(Cancellation);
        if (response.Content.Headers.ContentType?.MediaType == ProblemJson)
        {
            var node = JsonNode.Parse(body)!.AsObject();
            Assert.True(node.Remove("traceId"), "the problem has no traceId");
            body = node.ToJsonString();
        }

        var headers = response.Headers
            .Concat(response.Content.Headers)
            .Where(static header => !VaryingHeaders.Contains(header.Key))
            .Select(static header => $"{header.Key.ToLowerInvariant()}: {string.Join(", ", header.Value)}")
            .Order(StringComparer.Ordinal);
        return new NormalizedCollectionResponse((int)response.StatusCode, string.Join('\n', headers), body);
    }
}
