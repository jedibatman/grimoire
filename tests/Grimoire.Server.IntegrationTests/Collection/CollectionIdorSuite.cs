using System.Net;
using System.Text.Json;
using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Features.Collection.Internal.Http;
using Grimoire.Server.IntegrationTests.Accounts;
using Grimoire.Server.IntegrationTests.Catalog;
using Grimoire.Server.IntegrationTests.OpenApi;
using Grimoire.Server.IntegrationTests.Persistence;
using static Grimoire.Server.IntegrationTests.Collection.CollectionHttp;

namespace Grimoire.Server.IntegrationTests.Collection;

/// <summary>
/// Owner-hidden collection access on both transports (migrate-collection design
/// Decision 6), for every operation × {own, another owner's, absent, malformed}:
/// <list type="bullet">
/// <item>the owner comes only from the authenticated user, never from a body member, query
/// parameter, or header;</item>
/// <item>another owner's id and an absent id answer byte for byte the same status, headers,
/// and body apart from the trace identifier, and the other owner's rows do not change;</item>
/// <item>a missing scope is <c>403</c> before any row read, whatever the id;</item>
/// <item>the browser refuses bearer tokens and <c>/api/v1</c> refuses session cookies.</item>
/// </list>
/// The suite talks only HTTP and <see cref="CollectionTransportWorld"/>, so it reruns
/// against the real services by subclassing it with a PostgreSQL world.
/// </summary>
public abstract class CollectionIdorSuite
{
    private const string MalformedId = "not-a-uuid";
    private const string UpdateBody = """{"card":{"quantity":4,"notes":"changed"}}""";

    private static readonly string ReadToken = TestBearerHandler.Token(ApiScopes.CardsRead);
    private static readonly string WriteToken = TestBearerHandler.Token(ApiScopes.CardsWrite);

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    internal abstract Task<CollectionTransportWorld> CreateWorldAsync();

    /// <summary>
    /// Another owner's copy and an absent copy answer identically on every public and
    /// browser operation that names an id; on the browser a malformed id is that same
    /// answer. Nothing the other owner holds changes.
    /// </summary>
    [Fact]
    public async Task AnotherOwnersCopyAndAnAbsentCopyAreIndistinguishable()
    {
        using var world = await CreateWorldAsync();
        var foreign = await world.SeedGroupAsync(world.ForeignOwner, "Foreign Group", 3, Cancellation);
        var absent = Guid.NewGuid();
        var before = await world.DigestAsync(world.ForeignOwner, Cancellation);
        var browser = await world.CreateBrowserAsync(Cancellation);

        foreach (var (method, token, body) in PublicIdOperations())
        {
            var foreignAnswer = await PublicAnswerAsync(world, method, foreign.ToString("D"), token, body);
            var absentAnswer = await PublicAnswerAsync(world, method, absent.ToString("D"), token, body);
            var upperAnswer = await PublicAnswerAsync(world, method, foreign.ToString("D").ToUpperInvariant(), token, body);

            Assert.Equal(404, foreignAnswer.Status);
            Assert.Equal("""{"errors":{"detail":"Not Found"}}""", foreignAnswer.Body);
            Assert.Equal(absentAnswer, foreignAnswer);
            Assert.Equal(absentAnswer, upperAnswer);
        }

        foreach (var (method, body) in BrowserIdOperations())
        {
            var foreignAnswer = await BrowserAnswerAsync(browser, method, foreign.ToString("D"), body);
            var absentAnswer = await BrowserAnswerAsync(browser, method, absent.ToString("D"), body);
            var malformedAnswer = await BrowserAnswerAsync(browser, method, MalformedId, body);

            Assert.Equal(404, foreignAnswer.Status);
            AssertCardNotFoundProblem(foreignAnswer, foreign);

            Assert.Equal(absentAnswer, foreignAnswer);
            Assert.Equal(absentAnswer, malformedAnswer);
        }

        Assert.Equal(before, await world.DigestAsync(world.ForeignOwner, Cancellation));
        AssertOnlyAuthenticatedOwners(world);
    }

    /// <summary>
    /// The two transports authenticate different users here, so each one's copies are
    /// another owner's copies to the other transport, answered as absent.
    /// </summary>
    [Fact]
    public async Task EachTransportsOwnerIsForeignToTheOther()
    {
        using var world = await CreateWorldAsync();
        var bearerCopy = await world.SeedGroupAsync(world.BearerOwner, "Bearer Group", 2, Cancellation);
        var sessionCopy = await world.SeedGroupAsync(world.SessionOwner, "Session Group", 2, Cancellation);
        var bearerBefore = await world.DigestAsync(world.BearerOwner, Cancellation);
        var sessionBefore = await world.DigestAsync(world.SessionOwner, Cancellation);
        var browser = await world.CreateBrowserAsync(Cancellation);

        foreach (var (method, token, body) in PublicIdOperations())
        {
            var foreignAnswer = await PublicAnswerAsync(world, method, sessionCopy.ToString("D"), token, body);
            Assert.Equal(404, foreignAnswer.Status);
            Assert.Equal("""{"errors":{"detail":"Not Found"}}""", foreignAnswer.Body);
            Assert.Equal(await PublicAnswerAsync(world, method, Guid.NewGuid().ToString("D"), token, body), foreignAnswer);
        }

        foreach (var (method, body) in BrowserIdOperations())
        {
            var foreignAnswer = await BrowserAnswerAsync(browser, method, bearerCopy.ToString("D"), body);
            Assert.Equal(404, foreignAnswer.Status);
            AssertCardNotFoundProblem(foreignAnswer, bearerCopy);
            Assert.Equal(await BrowserAnswerAsync(browser, method, Guid.NewGuid().ToString("D"), body), foreignAnswer);
        }

        Assert.Equal(bearerBefore, await world.DigestAsync(world.BearerOwner, Cancellation));
        Assert.Equal(sessionBefore, await world.DigestAsync(world.SessionOwner, Cancellation));
    }

    /// <summary>
    /// A <c>card</c> that is <c>null</c> or not an object is decided after ownership: an
    /// owned copy answers the bad-body <c>400</c> and is unchanged, while another owner's
    /// and an absent copy answer the same <c>404</c>.
    /// </summary>
    [Theory]
    [InlineData("""{"card":null}""")]
    [InlineData("""{"card":"x"}""")]
    [InlineData("""{"card":[]}""")]
    public async Task ANonObjectCardOnUpdateIsDecidedAfterOwnership(string body)
    {
        using var world = await CreateWorldAsync();
        var ownPublic = await world.SeedGroupAsync(world.BearerOwner, "Own Public", 2, Cancellation);
        var ownBrowser = await world.SeedGroupAsync(world.SessionOwner, "Own Browser", 2, Cancellation);
        var foreign = await world.SeedGroupAsync(world.ForeignOwner, "Foreign Group", 2, Cancellation);
        var digests = await DigestsAsync(world);
        var browser = await world.CreateBrowserAsync(Cancellation);

        foreach (var method in new[] { "PATCH", "PUT" })
        {
            using (var own = await SendPublicAsync(world.Client, method, $"{PublicCards}/{ownPublic:D}", WriteToken, body))
            {
                Assert.Equal(HttpStatusCode.BadRequest, own.StatusCode);
                Assert.Equal(CollectionFailureText.BadRequestDetail, await DetailAsync(own));
            }

            var foreignAnswer = await PublicAnswerAsync(world, method, foreign.ToString("D"), WriteToken, body);
            Assert.Equal(404, foreignAnswer.Status);
            Assert.Equal(await PublicAnswerAsync(world, method, Guid.NewGuid().ToString("D"), WriteToken, body), foreignAnswer);
        }

        using (var own = await SendBrowserAsync(browser, "PATCH", $"{BrowserCards}/{ownBrowser:D}", body))
        {
            Assert.Equal(HttpStatusCode.BadRequest, own.StatusCode);
            using var problem = await ReadProblemAsync(own);
            Assert.Equal("urn:grimoire:problem:validation", problem.RootElement.GetProperty("type").GetString());
            Assert.Equal(
                ["card"],
                problem.RootElement.GetProperty("errors").EnumerateObject().Select(static entry => entry.Name));
        }

        var browserForeign = await BrowserAnswerAsync(browser, "PATCH", foreign.ToString("D"), body);
        Assert.Equal(404, browserForeign.Status);
        Assert.Equal(await BrowserAnswerAsync(browser, "PATCH", Guid.NewGuid().ToString("D"), body), browserForeign);

        Assert.Equal(digests, await DigestsAsync(world));
    }

    /// <summary>
    /// A body without a <c>card</c> member is refused before the identifier and ownership
    /// (migrate-collection design Decision 7, "Missing card wrapper on update"): another
    /// owner's copy, an absent copy, and an owned copy all answer the exact public <c>400</c>
    /// on both verbs, and the browser <c>card</c> validation problem, without any service
    /// call, so nothing anyone holds changes.
    /// </summary>
    [Theory]
    [InlineData("""{"cards":{}}""")]
    [InlineData("""{"notes":"x"}""")]
    public async Task AMissingCardWrapperOnUpdateIs400BeforeOwnership(string body)
    {
        using var world = await CreateWorldAsync();
        var ownPublic = await world.SeedGroupAsync(world.BearerOwner, "Own Public", 2, Cancellation);
        var ownBrowser = await world.SeedGroupAsync(world.SessionOwner, "Own Browser", 2, Cancellation);
        var foreign = await world.SeedGroupAsync(world.ForeignOwner, "Foreign Group", 2, Cancellation);
        var digests = await DigestsAsync(world);
        var browser = await world.CreateBrowserAsync(Cancellation);
        var calls = world.ServiceCalls;

        foreach (var method in new[] { "PATCH", "PUT" })
        {
            var foreignAnswer = await PublicAnswerAsync(world, method, foreign.ToString("D"), WriteToken, body);
            Assert.Equal(400, foreignAnswer.Status);
            Assert.Contains($"content-type: {Json}", foreignAnswer.Headers, StringComparison.Ordinal);
            Assert.Equal("""{"errors":{"detail":"Bad Request"}}""", foreignAnswer.Body);
            Assert.Equal(await PublicAnswerAsync(world, method, Guid.NewGuid().ToString("D"), WriteToken, body), foreignAnswer);
            Assert.Equal(await PublicAnswerAsync(world, method, ownPublic.ToString("D"), WriteToken, body), foreignAnswer);
        }

        foreach (var id in new[] { foreign, ownBrowser })
        {
            using var response = await SendBrowserAsync(browser, "PATCH", $"{BrowserCards}/{id:D}", body);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            using var problem = await ReadProblemAsync(response);
            Assert.Equal("urn:grimoire:problem:validation", problem.RootElement.GetProperty("type").GetString());
            var errors = problem.RootElement.GetProperty("errors");
            Assert.Equal(["card"], errors.EnumerateObject().Select(static entry => entry.Name));
            Assert.Equal(CollectionFailureText.InvalidCardMessage, Assert.Single(errors.GetProperty("card").EnumerateArray()).GetString());
        }

        Assert.Equal(calls, world.ServiceCalls);
        Assert.Equal(digests, await DigestsAsync(world));
    }

    /// <summary>
    /// Every public card route answers the bearer policies' exact envelopes before any
    /// service call: no credential is <c>401</c> with the <c>invalid_token</c> challenge,
    /// a token without the route's scope is <c>403</c> with the <c>insufficient_scope</c>
    /// challenge and exactly that scope in <c>required_scopes</c>, and a signed-in browser's
    /// session cookie is the same <c>401</c> as no credential.
    /// </summary>
    [Fact]
    public async Task TheCardRoutesAnswerTheBearerPolicyEnvelopes()
    {
        using var world = await CreateWorldAsync();
        var own = await world.SeedGroupAsync(world.BearerOwner, "Own Group", 2, Cancellation);
        var digests = await DigestsAsync(world);
        var browser = await world.CreateBrowserAsync(Cancellation);
        var cookie = string.Join("; ", browser.Cookies.Select(static entry => $"{entry.Key}={entry.Value}"));
        var calls = world.ServiceCalls;
        const string CreateBody = """{"card":{"game":"other","name":"Refused","quantity":1,"finish":"nonfoil"}}""";

        foreach (var (method, path, scope) in new[]
                 {
                     ("GET", PublicCards, ApiScopes.CardsRead), ("POST", PublicCards, ApiScopes.CardsWrite),
                     ("GET", $"{PublicCards}/{own:D}", ApiScopes.CardsRead), ("PATCH", $"{PublicCards}/{own:D}", ApiScopes.CardsWrite),
                     ("PUT", $"{PublicCards}/{own:D}", ApiScopes.CardsWrite), ("DELETE", $"{PublicCards}/{own:D}", ApiScopes.CardsWrite)
                 })
        {
            var body = method == "POST" ? CreateBody : UpdateBody;
            var other = scope == ApiScopes.CardsRead ? ApiScopes.CardsWrite : ApiScopes.CardsRead;

            using (var anonymous = await SendPublicAsync(world.Client, method, path, token: null, body))
            {
                await AssertInvalidTokenAsync(anonymous, $"anonymous {method} {path}");
            }

            using (var wrongScope = await SendPublicAsync(world.Client, method, path, TestBearerHandler.Token(other, ApiScopes.CatalogRead), body))
            {
                await AssertInsufficientScopeAsync(wrongScope, scope, $"{other} {method} {path}");
            }

            using (var withCookie = await SendPublicAsync(world.Client, method, path, token: null, body, cookie: cookie))
            {
                await AssertInvalidTokenAsync(withCookie, $"cookie {method} {path}");
            }
        }

        Assert.Equal(calls, world.ServiceCalls);
        Assert.Equal(digests, await DigestsAsync(world));
    }

    /// <summary>
    /// The owner is the authenticated user alone: a <c>user_id</c>, <c>id</c>, or
    /// <c>copy_count</c> in the body, and owner-looking query parameters and headers, are
    /// ignored on both transports.
    /// </summary>
    [Fact]
    public async Task TheOwnerComesOnlyFromTheAuthenticatedUser()
    {
        using var world = await CreateWorldAsync();
        var foreign = await world.SeedGroupAsync(world.ForeignOwner, "Foreign Group", 1, Cancellation);
        var foreignBefore = await world.DigestAsync(world.ForeignOwner, Cancellation);
        var browser = await world.CreateBrowserAsync(Cancellation);
        var body = $$"""
            {"card":{"game":"other","name":"Owner Probe","quantity":2,"finish":"nonfoil",
             "user_id":"{{world.ForeignOwner:D}}","id":"{{foreign:D}}","copy_count":99,"inserted_at":"2001-01-01T00:00:00"},
             "user_id":"{{world.ForeignOwner:D}}"}
            """;
        var query = $"?user_id={world.ForeignOwner:D}&owner_id={world.ForeignOwner:D}";

        Guid publicId;
        using (var request = new HttpRequestMessage(HttpMethod.Post, PublicCards + query))
        {
            request.Headers.Authorization = new("Bearer", WriteToken);
            request.Headers.Add("X-User-Id", world.ForeignOwner.ToString("D"));
            request.Content = Content(body, Json);
            using var created = await world.Client.SendAsync(request, Cancellation);
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            using var document = JsonDocument.Parse(await created.Content.ReadAsStringAsync(Cancellation));
            var data = document.RootElement.GetProperty("data");
            publicId = data.GetProperty("id").GetGuid();
            Assert.NotEqual(foreign, publicId);
            Assert.Equal(2, data.GetProperty("copy_count").GetInt32());
        }

        Guid browserId;
        using (var created = await SendBrowserAsync(browser, "POST", BrowserCards + query, body))
        {
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            using var document = JsonDocument.Parse(await created.Content.ReadAsStringAsync(Cancellation));
            browserId = document.RootElement.GetProperty("id").GetGuid();
            Assert.NotEqual(foreign, browserId);
            Assert.Equal(2, document.RootElement.GetProperty("copy_count").GetInt32());
        }

        // Each copy belongs to its transport's user: readable there, absent to the other.
        using (var own = await SendPublicAsync(world.Client, "GET", $"{PublicCards}/{publicId:D}{query}", ReadToken))
        {
            Assert.Equal(HttpStatusCode.OK, own.StatusCode);
        }

        using (var own = await SendBrowserAsync(browser, "GET", $"{BrowserCards}/{browserId:D}{query}"))
        {
            Assert.Equal(HttpStatusCode.OK, own.StatusCode);
        }

        using (var other = await SendPublicAsync(world.Client, "GET", $"{PublicCards}/{browserId:D}", ReadToken))
        {
            Assert.Equal(HttpStatusCode.NotFound, other.StatusCode);
        }

        // A query naming another owner lists only the caller's own groups.
        using (var list = await SendPublicAsync(world.Client, "GET", PublicCards + query, ReadToken))
        {
            using var document = JsonDocument.Parse(await list.Content.ReadAsStringAsync(Cancellation));
            Assert.Equal(
                [publicId],
                document.RootElement.GetProperty("data").EnumerateArray().Select(static card => card.GetProperty("id").GetGuid()));
        }

        Assert.Equal(foreignBefore, await world.DigestAsync(world.ForeignOwner, Cancellation));
        AssertOnlyAuthenticatedOwners(world);
    }

    /// <summary>
    /// A token without the operation's scope is <c>403</c> for an owned, another owner's,
    /// an absent, and a malformed id alike, before any service call, and writes nothing.
    /// </summary>
    [Fact]
    public async Task AMissingScopeIs403BeforeAnyRowRead()
    {
        using var world = await CreateWorldAsync();
        var own = await world.SeedGroupAsync(world.BearerOwner, "Own Group", 2, Cancellation);
        var foreign = await world.SeedGroupAsync(world.ForeignOwner, "Foreign Group", 2, Cancellation);
        var digests = await DigestsAsync(world);
        var calls = world.ServiceCalls;
        string[] ids = [own.ToString("D"), foreign.ToString("D"), Guid.NewGuid().ToString("D"), MalformedId];

        foreach (var (method, token, body) in PublicIdOperations())
        {
            var other = token == ReadToken
                ? TestBearerHandler.Token(ApiScopes.CardsWrite, ApiScopes.CatalogRead)
                : TestBearerHandler.Token(ApiScopes.CardsRead, ApiScopes.CatalogRead);
            var answers = new List<NormalizedCollectionResponse>();
            foreach (var id in ids)
            {
                answers.Add(await PublicAnswerAsync(world, method, id, other, body));
            }

            Assert.All(answers, answer => Assert.Equal(403, answer.Status));
            Assert.Single(answers.Distinct());
        }

        foreach (var (method, token) in new[] { ("GET", ApiScopes.CardsWrite), ("POST", ApiScopes.CardsRead) })
        {
            using var response = await SendPublicAsync(world.Client, method, PublicCards, TestBearerHandler.Token(token), UpdateBody);
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }

        Assert.Equal(calls, world.ServiceCalls);
        Assert.Equal(digests, await DigestsAsync(world));
    }

    /// <summary>
    /// The browser transport refuses a bearer token (<c>401</c> Problem Details), and
    /// <c>/api/v1</c> refuses a session cookie (the same <c>401</c> envelope as no
    /// credential at all); neither reads or writes a row.
    /// </summary>
    [Fact]
    public async Task EachTransportRefusesTheOthersCredential()
    {
        using var world = await CreateWorldAsync();
        var own = await world.SeedGroupAsync(world.SessionOwner, "Own Group", 2, Cancellation);
        var bearerOwn = await world.SeedGroupAsync(world.BearerOwner, "Bearer Group", 2, Cancellation);
        var digests = await DigestsAsync(world);
        var calls = world.ServiceCalls;
        var browser = await world.CreateBrowserAsync(Cancellation);
        var cookie = string.Join("; ", browser.Cookies.Select(static entry => $"{entry.Key}={entry.Value}"));
        var bearer = TestBearerHandler.Token(ApiScopes.CardsRead, ApiScopes.CardsWrite);
        var cookieless = new AccountBrowser(world.Client);

        foreach (var (method, path) in new[]
                 {
                     ("GET", BrowserCards), ("POST", BrowserCards), ("GET", $"{BrowserCards}/{own:D}"),
                     ("PATCH", $"{BrowserCards}/{own:D}"), ("DELETE", $"{BrowserCards}/{own:D}")
                 })
        {
            using var response = await SendBrowserAsync(cookieless, method, path, UpdateBody, bearer: bearer);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            using var problem = await ReadProblemAsync(response);
            Assert.Equal("urn:grimoire:problem:unauthenticated", problem.RootElement.GetProperty("type").GetString());
        }

        foreach (var (method, path) in new[]
                 {
                     ("GET", PublicCards), ("POST", PublicCards), ("GET", $"{PublicCards}/{bearerOwn:D}"),
                     ("PATCH", $"{PublicCards}/{bearerOwn:D}"), ("PUT", $"{PublicCards}/{bearerOwn:D}"),
                     ("DELETE", $"{PublicCards}/{bearerOwn:D}")
                 })
        {
            using var withCookie = await SendPublicAsync(world.Client, method, path, token: null, UpdateBody, cookie: cookie);
            using var anonymous = await SendPublicAsync(world.Client, method, path, token: null, UpdateBody);
            Assert.Equal(HttpStatusCode.Unauthorized, withCookie.StatusCode);
            Assert.Equal(await NormalizeAsync(anonymous), await NormalizeAsync(withCookie));
        }

        Assert.Equal(calls, world.ServiceCalls);
        Assert.Equal(digests, await DigestsAsync(world));
    }

    /// <summary>
    /// The owner's own copies are reachable on each transport, and a delete removes only the
    /// addressed group: <c>204</c>, then the same not-found as an absent id.
    /// </summary>
    [Fact]
    public async Task OwnCopiesAreReachableAndADeleteTouchesOnlyThem()
    {
        using var world = await CreateWorldAsync();
        var publicCopy = await world.SeedGroupAsync(world.BearerOwner, "Public Group", 2, Cancellation);
        var browserCopy = await world.SeedGroupAsync(world.SessionOwner, "Browser Group", 2, Cancellation);
        _ = await world.SeedGroupAsync(world.ForeignOwner, "Foreign Group", 2, Cancellation);
        var foreignBefore = await world.DigestAsync(world.ForeignOwner, Cancellation);
        var browser = await world.CreateBrowserAsync(Cancellation);

        foreach (var (method, token, body) in PublicIdOperations())
        {
            using var response = await SendPublicAsync(world.Client, method, $"{PublicCards}/{publicCopy:D}", token, body);
            Assert.Equal(method == "DELETE" ? HttpStatusCode.NoContent : HttpStatusCode.OK, response.StatusCode);
        }

        Assert.Equal(
            await PublicAnswerAsync(world, "GET", Guid.NewGuid().ToString("D"), ReadToken, null),
            await PublicAnswerAsync(world, "GET", publicCopy.ToString("D"), ReadToken, null));

        foreach (var (method, body) in BrowserIdOperations())
        {
            using var response = await SendBrowserAsync(browser, method, $"{BrowserCards}/{browserCopy:D}", body);
            Assert.Equal(method == "DELETE" ? HttpStatusCode.NoContent : HttpStatusCode.OK, response.StatusCode);
        }

        Assert.Equal(
            await BrowserAnswerAsync(browser, "GET", Guid.NewGuid().ToString("D"), null),
            await BrowserAnswerAsync(browser, "GET", browserCopy.ToString("D"), null));
        Assert.Equal(foreignBefore, await world.DigestAsync(world.ForeignOwner, Cancellation));
    }

    /// <summary>Every operation that names an id, in an order that deletes last.</summary>
    private static IEnumerable<(string Method, string Token, string? Body)> PublicIdOperations() =>
    [
        ("GET", ReadToken, null),
        ("PATCH", WriteToken, UpdateBody),
        ("PUT", WriteToken, UpdateBody),
        ("DELETE", WriteToken, null)
    ];

    private static IEnumerable<(string Method, string? Body)> BrowserIdOperations() =>
    [
        ("GET", null),
        ("PATCH", UpdateBody),
        ("DELETE", null)
    ];

    private static async Task<NormalizedCollectionResponse> PublicAnswerAsync(
        CollectionTransportWorld world,
        string method,
        string id,
        string token,
        string? body)
    {
        using var response = await SendPublicAsync(world.Client, method, $"{PublicCards}/{id}", token, body);
        return await NormalizeAsync(response);
    }

    private static async Task<NormalizedCollectionResponse> BrowserAnswerAsync(
        AccountBrowser browser,
        string method,
        string id,
        string? body)
    {
        using var response = await SendBrowserAsync(browser, method, $"{BrowserCards}/{id}", body);
        return await NormalizeAsync(response);
    }

    private static async Task<string> DigestsAsync(CollectionTransportWorld world) =>
        string.Join(
            "\n--\n",
            await world.DigestAsync(world.BearerOwner, Cancellation),
            await world.DigestAsync(world.SessionOwner, Cancellation),
            await world.DigestAsync(world.ForeignOwner, Cancellation));

    private static void AssertOnlyAuthenticatedOwners(CollectionTransportWorld world)
    {
        var owners = world.ObservedOwners;
        Assert.NotEmpty(owners);
        Assert.All(owners, owner => Assert.Contains(owner, new[] { world.BearerOwner, world.SessionOwner }));
    }

    /// <summary>The browser not-found Problem, naming no identifier.</summary>
    private static void AssertCardNotFoundProblem(NormalizedCollectionResponse answer, Guid id)
    {
        Assert.Contains($"content-type: {ProblemJson}", answer.Headers, StringComparison.Ordinal);
        using var problem = JsonDocument.Parse(answer.Body);
        Assert.Equal(CollectionProblemTypes.CardNotFound, problem.RootElement.GetProperty("type").GetString());
        Assert.Equal(404, problem.RootElement.GetProperty("status").GetInt32());
        Assert.DoesNotContain(id.ToString("D"), answer.Body, StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>The IDOR suite against the in-memory services (Slice 3 Lane T).</summary>
public sealed class CollectionIdorInMemoryTests : CollectionIdorSuite
{
    internal override Task<CollectionTransportWorld> CreateWorldAsync() =>
        Task.FromResult<CollectionTransportWorld>(new InMemoryCollectionTransportWorld());
}

/// <summary>
/// The IDOR suite against the real services over PostgreSQL, plus the one outcome only the
/// database can produce: a create for an owner whose <c>users</c> row is gone.
/// </summary>
[Collection(CollectionDomainPostgreSqlTestGroup.Name)]
public sealed class CollectionIdorPostgreSqlTests(PostgreSqlFixture fixture) : CollectionIdorSuite
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    internal override async Task<CollectionTransportWorld> CreateWorldAsync() =>
        await PostgreSqlCollectionTransportWorld.CreateAsync(fixture, Cancellation);

    /// <summary>
    /// An owner deleted after authentication makes the insert fail on
    /// <c>cards_user_id_fkey</c>; both transports answer the documented not-found, not a
    /// <c>500</c>, and nothing is written (migrate-collection design Decision 11).
    /// </summary>
    [Fact]
    public async Task ACreateForADeletedOwnerIsNotFoundOnBothTransports()
    {
        using var world = await PostgreSqlCollectionTransportWorld.CreateAsync(fixture, Cancellation);
        var browser = await world.CreateBrowserAsync(Cancellation);
        await world.DeleteUserAsync(world.BearerOwner, Cancellation);
        await world.DeleteUserAsync(world.SessionOwner, Cancellation);
        const string body = """{"card":{"game":"other","name":"Orphan","quantity":2,"finish":"nonfoil"}}""";

        using (var response = await SendPublicAsync(
            world.Client, "POST", PublicCards, TestBearerHandler.Token(ApiScopes.CardsWrite), body))
        {
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Null(response.Headers.Location);
            using var envelope = await ReadEnvelopeAsync(response);
            Assert.Equal("Not Found", envelope.RootElement.GetProperty("errors").GetProperty("detail").GetString());
            PublicOpenApiDocument.AssertConformsDeeply(PublicCards, 404, Json, envelope.RootElement, "post");
        }

        using (var response = await SendBrowserAsync(browser, "POST", BrowserCards, body))
        {
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Null(response.Headers.Location);
            using var problem = await ReadProblemAsync(response);
            Assert.Equal(CollectionProblemTypes.CardNotFound, problem.RootElement.GetProperty("type").GetString());
            TargetOpenApiDocument.AssertConformsDeeply(BrowserCards, 404, ProblemJson, problem.RootElement, "post");
        }

        Assert.Equal(2, world.ServiceCalls);
        Assert.Equal(string.Empty, await world.DigestAsync(world.BearerOwner, Cancellation));
        Assert.Equal(string.Empty, await world.DigestAsync(world.SessionOwner, Cancellation));
    }
}
