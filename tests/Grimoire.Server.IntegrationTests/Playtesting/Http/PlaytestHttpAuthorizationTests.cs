using System.Collections;
using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text.Json;
using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Features.Playtesting.Internal.Http;
using Grimoire.Server.Features.Playtesting.Internal.Persistence;
using Grimoire.Server.Features.Playtesting.Internal.Readiness;
using Grimoire.Server.Http;
using Grimoire.Server.IntegrationTests.Catalog;
using Grimoire.Server.IntegrationTests.Decks.Http;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using static Grimoire.Server.IntegrationTests.Playtesting.Http.PlaytestHttp;

namespace Grimoire.Server.IntegrationTests.Playtesting.Http;

/// <summary>
/// The authorization rows of design Decision 17 for <c>/app-api/playtests/**</c>: one
/// <c>404</c> for foreign, malformed, unknown, expired, and ended sessions; the route deck's
/// <c>404</c> before any opponent check; each Decision 6 opponent row as a <c>400</c> with its
/// message; bearer <c>401</c>; missing antiforgery <c>400</c>; no seat or viewer field; and a
/// reflection test over the response graph.
/// </summary>
public sealed class PlaytestHttpAuthorizationTests
{
    private static readonly string[] ForbiddenMembers =
        ["viewer", "viewerId", "actor", "actorId", "seat", "seed", "engineInput", "library", "omniscient", "game"];

    [Theory]
    [MemberData(nameof(AllOperations), MemberType = typeof(PlaytestHttp))]
    public async Task ABearerTokenWithEveryScopeIsUnauthenticated(string name)
    {
        var operation = Operation(name);
        using var host = PlaytestHttpTestHost.Create();
        using var client = host.CreateClient();
        using var request = new HttpRequestMessage(operation.Method, operation.AnyPath()) { Content = operation.Body?.Invoke() };
        request.Headers.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            TestBearerHandler.Token(ApiScopes.OpenId, ApiScopes.CardsRead, ApiScopes.CardsWrite, ApiScopes.CatalogRead, ApiScopes.CatalogAdmin));

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        using var _ = await ProblemAsync(response, HttpStatusCode.Unauthorized, ProblemTypes.Unauthenticated);
        AssertNothingRan(host);
    }

    [Theory]
    [MemberData(nameof(UnsafeOperations), MemberType = typeof(PlaytestHttp))]
    public async Task AnUnsafeRequestWithoutTheAntiforgeryTokenIsRefused(string name)
    {
        var operation = Operation(name);
        using var host = PlaytestHttpTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client);

        using var response = await SendAsync(browser, operation.Method, operation.AnyPath(), operation.Body?.Invoke(), antiforgery: false);

        using var _ = await ProblemAsync(response, HttpStatusCode.BadRequest, ProblemTypes.Antiforgery);
        AssertNothingRan(host);
    }

    [Theory]
    [MemberData(nameof(UnsafeOperations), MemberType = typeof(PlaytestHttp))]
    public async Task AnUnsafeRequestForAnotherExpectedUserIsRefused(string name)
    {
        var operation = Operation(name);
        using var host = PlaytestHttpTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client);
        browser.ExpectedUser = PlaytestHttpTestHost.OtherUserId;

        using var response = await SendAsync(browser, operation.Method, operation.AnyPath(), operation.Body?.Invoke());

        using var _ = await ProblemAsync(response, HttpStatusCode.Conflict, ProblemTypes.PrincipalChanged);
        AssertNothingRan(host);
    }

    /// <summary>
    /// The other user, a malformed handle, a well-formed unknown handle, an expired session,
    /// and an ended session get byte-identical bodies (apart from the trace identifier) on every
    /// session operation; the owner's session stays live through the foreign attempts.
    /// </summary>
    [Theory]
    [MemberData(nameof(SessionOperations), MemberType = typeof(PlaytestHttp))]
    public async Task EveryMissingSessionAnswersTheSameNotFound(string name)
    {
        var operation = Operation(name);
        using var host = PlaytestHttpTestHost.Create();
        using var client = host.CreateClient();
        var owner = await host.CreateBrowserAsync(client);
        var other = await host.CreateBrowserAsync(client, PlaytestHttpTestHost.OtherUserId);
        var live = SessionId(await StartAsync(owner));
        var ended = SessionId(await StartAsync(owner));
        using (var deleted = await DeleteAsync(owner, ended))
        {
            Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        }

        var bodies = new List<string>();
        async Task ExpectNotFoundAsync(Accounts.AccountBrowser browser, string sessionId)
        {
            using var response = await SendAsync(browser, operation.Method, operation.Path(sessionId), operation.Body?.Invoke());
            using var problem = await ProblemAsync(response, HttpStatusCode.NotFound, PlaytestProblemTypes.SessionNotFound);
            bodies.Add(WithoutTrace(problem));
        }

        await ExpectNotFoundAsync(other, live);
        await ExpectNotFoundAsync(owner, "not-a-handle");
        await ExpectNotFoundAsync(owner, "AAAAAAAAAAAAAAAAAAAAAA");
        await ExpectNotFoundAsync(owner, live[..^1] + (live[^1] == 'A' ? 'B' : 'A'));
        await ExpectNotFoundAsync(owner, ended);

        Assert.Single(bodies.Distinct(StringComparer.Ordinal));
        using (var read = await ReadAsync(owner, live))
        {
            Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        }

        // Idle expiry: the next lookup refuses it before any sweep.
        host.Clock.Advance(TimeSpan.FromHours(2) + TimeSpan.FromSeconds(1));
        await ExpectNotFoundAsync(owner, live);
        Assert.Single(bodies.Distinct(StringComparer.Ordinal));
        Assert.Equal(0, host.Freshness.Calls);
    }

    /// <summary>A malformed route deck answers deck-not-found without reaching readiness.</summary>
    [Theory]
    [MemberData(nameof(DeckOperations), MemberType = typeof(PlaytestHttp))]
    public async Task AMalformedRouteDeckIsNotFoundBeforeAnyOpponentCheck(string name)
    {
        var operation = Operation(name);
        using var host = PlaytestHttpTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client);

        foreach (var malformed in new[] { "not-a-deck", "{" + ScriptedPlaytestReadiness.HumanDeck + "}", ScriptedPlaytestReadiness.HumanDeck.ToString("N") })
        {
            using var response = await SendAsync(
                browser,
                operation.Method,
                operation.Path(Uri.EscapeDataString(malformed)),
                operation.IsUnsafe ? TableBody("garbage") : null);
            using var _ = await ProblemAsync(response, HttpStatusCode.NotFound, PlaytestSharedProblemTypes.DeckNotFound);
        }

        Assert.Equal(0, host.Readiness.Prepares);
        Assert.Equal(0, host.Readiness.Setups);
    }

    /// <summary>An unknown and a foreign route deck answer the same deck-not-found, even with an invalid opponent list.</summary>
    [Theory]
    [MemberData(nameof(DeckOperations), MemberType = typeof(PlaytestHttp))]
    public async Task AForeignOrUnknownRouteDeckIsNotFound(string name)
    {
        var operation = Operation(name);
        using var host = PlaytestHttpTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client);

        var bodies = new List<string>();
        foreach (var deck in new[] { PlaytestHttpTestHost.ForeignDeckId, Guid.NewGuid() })
        {
            using var response = await SendAsync(browser, operation.Method, operation.Path(deck.ToString("D")), operation.IsUnsafe ? TableBody("garbage") : null);
            using var problem = await ProblemAsync(response, HttpStatusCode.NotFound, PlaytestSharedProblemTypes.DeckNotFound);
            bodies.Add(WithoutTrace(problem));
        }

        Assert.Single(bodies.Distinct(StringComparer.Ordinal));
    }

    /// <summary>
    /// A malformed, unknown, or foreign route deck answers deck-not-found even when the body's
    /// opponent list is missing, null, or not an array: the route deck comes before any opponent
    /// check, and no table is prepared. The owner's own deck with the same body is still the
    /// <c>400</c> on <c>opponentDeckIds</c>.
    /// </summary>
    [Theory]
    [InlineData("CheckPlaytestReadiness", "{}")]
    [InlineData("CheckPlaytestReadiness", "{\"opponentDeckIds\":\"a,b,c\"}")]
    [InlineData("StartPlaytestSession", "{}")]
    [InlineData("StartPlaytestSession", "{\"opponentDeckIds\":null}")]
    public async Task ARouteDeckThatIsNotTheOwnersIsNotFoundBeforeAnInvalidOpponentList(string name, string body)
    {
        var operation = Operation(name);
        using var host = PlaytestHttpTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client);

        var bodies = new List<string>();
        foreach (var deck in new[] { "not-a-deck", PlaytestHttpTestHost.ForeignDeckId.ToString("D"), Guid.NewGuid().ToString("D") })
        {
            using var response = await SendAsync(browser, operation.Method, operation.Path(deck), DeckRequests.RawJson(body));
            using var problem = await ProblemAsync(response, HttpStatusCode.NotFound, PlaytestSharedProblemTypes.DeckNotFound);
            bodies.Add(WithoutTrace(problem));
        }

        Assert.Single(bodies.Distinct(StringComparer.Ordinal));
        using (var owned = await SendAsync(browser, operation.Method, operation.Path(ScriptedPlaytestReadiness.HumanDeck.ToString("D")), DeckRequests.RawJson(body)))
        {
            await DeckRequests.ValidationAsync(owned, PlaytestRequestFields.OpponentDeckIds);
        }

        Assert.Equal(0, host.Readiness.Prepares);
        Assert.Equal(0, host.Store.LiveCount);
    }

    public static TheoryData<string, string, string[]> OpponentRows()
    {
        var human = ScriptedPlaytestReadiness.HumanDeck.ToString("D");
        var opponents = ScriptedPlaytestReadiness.Opponents.Select(static id => id.ToString("D")).ToArray();
        return new TheoryData<string, string, string[]>
        {
            { "CheckPlaytestReadiness", PlaytestRequestRejections.MalformedOpponent, [opponents[0], "not-a-deck", opponents[2]] },
            { "CheckPlaytestReadiness", PlaytestRequestRejections.OpponentCount, [opponents[0], opponents[1]] },
            { "CheckPlaytestReadiness", PlaytestRequestRejections.DuplicateOpponent, [opponents[0], opponents[0], opponents[2]] },
            { "CheckPlaytestReadiness", PlaytestRequestRejections.HumanAsOpponent, [opponents[0], opponents[1], human] },
            { "CheckPlaytestReadiness", PlaytestRequestRejections.OpponentUnavailable, [opponents[0], opponents[1], PlaytestHttpTestHost.ForeignDeckId.ToString("D")] },
            { "CheckPlaytestReadiness", PlaytestRequestRejections.OpponentUnavailable, [opponents[0], opponents[1], Guid.NewGuid().ToString("D")] },
            { "CheckPlaytestReadiness", PlaytestRequestRejections.OpponentNotCommander, [opponents[0], opponents[1], PlaytestHttpTestHost.NonCommanderDeckId.ToString("D")] },
            { "StartPlaytestSession", PlaytestRequestRejections.MalformedOpponent, ["{" + opponents[0] + "}", opponents[1], opponents[2]] },
            { "StartPlaytestSession", PlaytestRequestRejections.OpponentCount, [opponents[0], opponents[1], opponents[2], human] },
            { "StartPlaytestSession", PlaytestRequestRejections.DuplicateOpponent, [opponents[1], opponents[1], opponents[2]] },
            { "StartPlaytestSession", PlaytestRequestRejections.HumanAsOpponent, [human, opponents[1], opponents[2]] },
            { "StartPlaytestSession", PlaytestRequestRejections.OpponentUnavailable, [PlaytestHttpTestHost.ForeignDeckId.ToString("D"), opponents[1], opponents[2]] },
            { "StartPlaytestSession", PlaytestRequestRejections.OpponentNotCommander, [PlaytestHttpTestHost.NonCommanderDeckId.ToString("D"), opponents[1], opponents[2]] },
        };
    }

    /// <summary>Each Decision 6 opponent row is a 400 on <c>opponentDeckIds</c> with its own message, and no session starts.</summary>
    [Theory]
    [MemberData(nameof(OpponentRows))]
    public async Task EachOpponentRowIsAValidationErrorWithItsMessage(string name, string reason, string[] opponents)
    {
        var operation = Operation(name);
        using var host = PlaytestHttpTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client);

        using var response = await SendAsync(browser, operation.Method, operation.Path(ScriptedPlaytestReadiness.HumanDeck.ToString("D")), TableBody(opponents));

        var errors = await DeckRequests.ValidationAsync(response, PlaytestRequestFields.OpponentDeckIds);
        Assert.Equal([PlaytestRequestChecks.MessageOf(reason)], DeckRequests.Messages(errors, PlaytestRequestFields.OpponentDeckIds));
        Assert.Equal(1, host.Readiness.Prepares);
    }

    /// <summary>A foreign and an absent opponent share one body, so ownership cannot be probed.</summary>
    [Fact]
    public async Task AForeignAndAnAbsentOpponentShareOneAnswer()
    {
        using var host = PlaytestHttpTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client);
        var opponents = ScriptedPlaytestReadiness.Opponents;

        var bodies = new List<string>();
        foreach (var third in new[] { PlaytestHttpTestHost.ForeignDeckId, Guid.NewGuid() })
        {
            using var response = await SendAsync(
                browser,
                HttpMethod.Post,
                DeckPath(ScriptedPlaytestReadiness.HumanDeck, "/sessions"),
                TableBody(opponents[0].ToString("D"), opponents[1].ToString("D"), third.ToString("D")));
            using var problem = await ProblemAsync(response, HttpStatusCode.BadRequest, ProblemTypes.Validation);
            bodies.Add(WithoutTrace(problem));
        }

        Assert.Single(bodies.Distinct(StringComparer.Ordinal));
    }

    /// <summary>The body's syntax is checked before readiness: a missing, null, or non-array opponent list.</summary>
    [Theory]
    [InlineData("{}", "can't be blank")]
    [InlineData("{\"opponentDeckIds\":null}", "can't be blank")]
    [InlineData("{\"opponentDeckIds\":\"a,b,c\"}", "is invalid")]
    public async Task AnOpponentListThatIsNotAnArrayIsRefusedBeforeReadiness(string body, string message)
    {
        using var host = PlaytestHttpTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client);

        using var response = await SendAsync(browser, HttpMethod.Post, DeckPath(ScriptedPlaytestReadiness.HumanDeck, "/sessions"), DeckRequests.RawJson(body));

        var errors = await DeckRequests.ValidationAsync(response, PlaytestRequestFields.OpponentDeckIds);
        Assert.Equal([message], DeckRequests.Messages(errors, PlaytestRequestFields.OpponentDeckIds));
        Assert.Equal(0, host.Readiness.Prepares);
    }

    /// <summary>A body over 16 KiB is a 413 and a body that is not one JSON object a 400 on <c>body</c>.</summary>
    [Theory]
    [InlineData("CheckPlaytestReadiness")]
    [InlineData("StartPlaytestSession")]
    [InlineData("ApplyPlaytestAction")]
    [InlineData("AdvancePlaytestSession")]
    public async Task BodiesAreBoundedAndMustBeOneObject(string name)
    {
        var operation = Operation(name);
        using var host = PlaytestHttpTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client);
        var path = operation.Path(operation.AddressesSession ? "AAAAAAAAAAAAAAAAAAAAAA" : ScriptedPlaytestReadiness.HumanDeck.ToString("D"));

        using (var large = await SendAsync(browser, operation.Method, path, DeckRequests.RawJson("{\"pad\":\"" + new string('x', MaxBodyBytes) + "\"}")))
        {
            using var _ = await ProblemAsync(large, HttpStatusCode.RequestEntityTooLarge, ProblemTypes.PayloadTooLarge);
        }

        using (var chunked = await SendAsync(
                   browser,
                   operation.Method,
                   path,
                   new DeckRequests.ChunkedContent(System.Text.Encoding.UTF8.GetBytes("{\"pad\":\"" + new string('x', MaxBodyBytes) + "\"}"), "application/json")))
        {
            using var _ = await ProblemAsync(chunked, HttpStatusCode.RequestEntityTooLarge, ProblemTypes.PayloadTooLarge);
        }

        foreach (var text in new[] { "[]", "\"x\"", "{", "{\"a\":1,\"a\":2}" })
        {
            using var response = await SendAsync(browser, operation.Method, path, DeckRequests.RawJson(text));
            var errors = await DeckRequests.ValidationAsync(response, PlaytestRequestFields.Body);
            Assert.Equal([PlaytestRequestBodies.BodyNotObject], DeckRequests.Messages(errors, PlaytestRequestFields.Body));
        }

        using (var text = await SendAsync(browser, operation.Method, path, DeckRequests.RawJson("{}", "text/plain")))
        {
            await DeckRequests.ValidationAsync(text, PlaytestRequestFields.Body);
        }

        Assert.Equal(0, host.Readiness.Prepares);
        Assert.Equal(0, host.StoreClock.Timers);
    }

    /// <summary>A command's members: a 36-character UUID command identifier and non-empty strings.</summary>
    [Fact]
    public async Task ACommandWithMalformedMembersIsAValidationError()
    {
        using var host = PlaytestHttpTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client);
        var session = await StartAsync(browser);
        var path = SessionPath(SessionId(session), "/actions");

        using (var empty = await SendAsync(browser, HttpMethod.Post, path, DeckRequests.RawJson("{}")))
        {
            await DeckRequests.ValidationAsync(empty, PlaytestRequestFields.CommandId, PlaytestRequestFields.ExpectedStateHash, PlaytestRequestFields.ActionId);
        }

        using (var wrong = await SendAsync(
                   browser,
                   HttpMethod.Post,
                   path,
                   DeckRequests.Json(new { commandId = Guid.NewGuid().ToString("N"), expectedStateHash = 5, actionId = "", choices = "1" })))
        {
            var errors = await DeckRequests.ValidationAsync(
                wrong,
                PlaytestRequestFields.CommandId,
                PlaytestRequestFields.ExpectedStateHash,
                PlaytestRequestFields.ActionId,
                PlaytestRequestFields.Choices);
            Assert.Equal([PlaytestRequestBodies.Invalid], DeckRequests.Messages(errors, PlaytestRequestFields.CommandId));
            Assert.Equal([PlaytestRequestBodies.Required], DeckRequests.Messages(errors, PlaytestRequestFields.ActionId));
        }

        Assert.Equal(StateHash(session), host.State(SessionId(session)).StateHash);
    }

    /// <summary>
    /// A lone surrogate escape in any member value or property name, including a <c>choices</c>
    /// key and a value, is a <c>400</c> on <c>body</c> rather than a <c>500</c>, and changes nothing.
    /// </summary>
    [Fact]
    public async Task AnUndecodableStringAnywhereInABodyIsAValidationError()
    {
        const string Lone = "\\ud800";
        using var host = PlaytestHttpTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client);
        var session = await StartAsync(browser);
        var sessionId = SessionId(session);
        var hash = StateHash(session);
        var commandId = Guid.NewGuid().ToString("D");
        var opponents = string.Join(',', ScriptedPlaytestReadiness.Opponents.Select(static id => $"\"{id:D}\""));
        var prepares = host.Readiness.Prepares;

        (string Path, string Body)[] cases =
        [
            (DeckPath(ScriptedPlaytestReadiness.HumanDeck, "/readiness"), $"{{\"opponentDeckIds\":[\"{Lone}\"]}}"),
            (DeckPath(ScriptedPlaytestReadiness.HumanDeck, "/sessions"), $"{{\"opponentDeckIds\":[\"{Lone}\"]}}"),
            (DeckPath(ScriptedPlaytestReadiness.HumanDeck, "/sessions"), $"{{\"{Lone}\":1,\"opponentDeckIds\":[{opponents}]}}"),
            (SessionPath(sessionId, "/actions"), $"{{\"commandId\":\"{Lone}\",\"expectedStateHash\":\"{hash}\",\"actionId\":\"keep_hand\"}}"),
            (SessionPath(sessionId, "/actions"), $"{{\"commandId\":\"{commandId}\",\"expectedStateHash\":\"{Lone}\",\"actionId\":\"keep_hand\"}}"),
            (SessionPath(sessionId, "/actions"), $"{{\"commandId\":\"{commandId}\",\"expectedStateHash\":\"{hash}\",\"actionId\":\"{Lone}\"}}"),
            (SessionPath(sessionId, "/actions"), $"{{\"commandId\":\"{commandId}\",\"expectedStateHash\":\"{hash}\",\"actionId\":\"keep_hand\",\"choices\":{{\"{Lone}\":1}}}}"),
            (SessionPath(sessionId, "/actions"), $"{{\"commandId\":\"{commandId}\",\"expectedStateHash\":\"{hash}\",\"actionId\":\"keep_hand\",\"choices\":{{\"targetObjectId\":\"{Lone}\"}}}}"),
            (SessionPath(sessionId, "/actions"), $"{{\"commandId\":\"{commandId}\",\"expectedStateHash\":\"{hash}\",\"actionId\":\"keep_hand\",\"{Lone}x\":true}}"),
            (SessionPath(sessionId, "/advance"), $"{{\"commandId\":\"{Lone}\",\"expectedStateHash\":\"{hash}\"}}"),
            (SessionPath(sessionId, "/advance"), $"{{\"commandId\":\"{commandId}\",\"expectedStateHash\":\"{Lone}\"}}"),
        ];

        foreach (var (path, body) in cases)
        {
            using var response = await SendAsync(browser, HttpMethod.Post, path, DeckRequests.RawJson(body));
            var errors = await DeckRequests.ValidationAsync(response, PlaytestRequestFields.Body);
            Assert.Equal([PlaytestRequestBodies.Invalid], DeckRequests.Messages(errors, PlaytestRequestFields.Body));
        }

        Assert.Equal(prepares, host.Readiness.Prepares);
        Assert.Equal(1, host.Store.LiveCount);
        Assert.Equal(hash, host.State(sessionId).StateHash);
        Assert.Empty(host.State(sessionId).ActionLog);
    }

    /// <summary>With the rules shape absent, every operation answers playtest-unavailable before its body or identifier.</summary>
    [Theory]
    [MemberData(nameof(AllOperations), MemberType = typeof(PlaytestHttp))]
    public async Task AnAbsentRulesShapeRefusesEveryOperation(string name)
    {
        var operation = Operation(name);
        using var host = PlaytestHttpTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client);
        host.Availability.Rules = PlaytestingState.Incompatible;

        using var response = await SendAsync(browser, operation.Method, operation.Path("not-an-identifier"), operation.IsUnsafe ? DeckRequests.RawJson("[") : null);

        using var problem = await ProblemAsync(response, HttpStatusCode.ServiceUnavailable, PlaytestProblemTypes.Unavailable);
        Assert.Equal("incompatible", problem.RootElement.GetProperty(PlaytestProblemTypes.StateMember).GetString());
        Assert.Equal(0, host.Readiness.Prepares);
        Assert.Equal(0, host.Readiness.Setups);
    }

    /// <summary>
    /// Every operation is a named application-document endpoint under the prefix, behind the
    /// session-only policy and both request-protection filters, in no public group; each body
    /// operation declares the 16 KiB limit.
    /// </summary>
    [Fact]
    public void EveryEndpointCarriesTheBrowserTransportMetadata()
    {
        using var host = PlaytestHttpTestHost.Create();

        var endpoints = host.Endpoints();

        Assert.Equal(
            PlaytestHttp.Operations.Select(static operation => operation.Name).Order(StringComparer.Ordinal),
            endpoints.Select(static endpoint => endpoint.Metadata.GetMetadata<IEndpointNameMetadata>()!.EndpointName).Order(StringComparer.Ordinal));
        foreach (var endpoint in endpoints)
        {
            var operation = Operation(endpoint.Metadata.GetMetadata<IEndpointNameMetadata>()!.EndpointName);
            Assert.Equal(
                operation.Template.Replace("{deck}", "{deckId}", StringComparison.Ordinal).Replace("{session}", "{sessionId}", StringComparison.Ordinal),
                endpoint.RoutePattern.RawText);
            Assert.Equal([operation.Method.Method], endpoint.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods);
            var authorization = endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>();
            Assert.Equal([AccountsPolicies.AuthenticatedUser], authorization.Select(static data => data.Policy));
            Assert.All(authorization, static data => Assert.Null(data.AuthenticationSchemes));
            Assert.NotNull(endpoint.Metadata.GetMetadata<ExpectedUserProtectionMetadata>());
            Assert.NotNull(endpoint.Metadata.GetMetadata<AntiforgeryProtectionMetadata>());
            Assert.Null(endpoint.Metadata.GetMetadata<IEndpointGroupNameMetadata>()?.EndpointGroupName);
            Assert.Null(endpoint.Metadata.GetMetadata<IAllowAnonymous>());
            Assert.Contains(PlaytestEndpoints.PlaytestsTag, endpoint.Metadata.GetMetadata<ITagsMetadata>()!.Tags);
            Assert.Equal(
                operation.Body is null ? null : MaxBodyBytes,
                endpoint.Metadata.GetMetadata<IRequestSizeLimitMetadata>()?.MaxRequestBodySize);
        }
    }

    /// <summary>
    /// No request or response type names a seat, an actor, a viewer, or a seed, and no response
    /// type reaches a rules library type: every session body is built from the <c>p1</c>
    /// projection's values, never from a game or another projection.
    /// </summary>
    [Fact]
    public void TheWireTypesCarryNoSeatViewerOrProjection()
    {
        Type[] roots =
        [
            typeof(PlaytestSessionResponse), typeof(PlaytestCommandResponse), typeof(PlaytestReadinessResponse),
            typeof(PlaytestSetupResponse), typeof(PlaytestTableRequestBody), typeof(PlaytestActionRequestBody),
            typeof(PlaytestAdvanceRequestBody), typeof(PlaytestProblem), typeof(PlaytestUnprocessableProblem),
            typeof(PlaytestConflictProblem), typeof(PlaytestUnavailableProblem),
        ];
        string[] forbidden = ["seat", "viewer", "actor", "seed", "omniscient", "engineinput", "game", "viewerid", "playerview"];
        var seen = new HashSet<Type>();
        var pending = new Stack<Type>(roots);
        while (pending.TryPop(out var type))
        {
            if (!seen.Add(type))
            {
                continue;
            }

            Assert.False(type.Namespace?.StartsWith("Grimoire.GameRules", StringComparison.Ordinal) == true, $"{type} is a rules library type.");
            if (type.IsPrimitive || type.IsEnum || type == typeof(string) || type == typeof(Guid) || type == typeof(DateTimeOffset) || type == typeof(JsonElement))
            {
                continue;
            }

            if (Nullable.GetUnderlyingType(type) is { } underlying)
            {
                pending.Push(underlying);
                continue;
            }

            if (type.IsGenericType && typeof(IEnumerable).IsAssignableFrom(type))
            {
                foreach (var argument in type.GetGenericArguments())
                {
                    pending.Push(argument);
                }

                continue;
            }

            Assert.Equal("Grimoire.Server.Features.Playtesting.Internal.Http", type.Namespace);
            foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (property.DeclaringType != type || property.Name == "EqualityContract")
                {
                    continue;
                }

                var lowered = property.Name.ToLowerInvariant();
                Assert.DoesNotContain(lowered, forbidden);
                Assert.False(lowered.StartsWith("seat", StringComparison.Ordinal) && lowered != "seatindex", $"{type.Name}.{property.Name} names a seat.");
                pending.Push(property.PropertyType);
            }
        }
    }

    /// <summary>
    /// A captured start, read, action, and conflict carry no member that names a seat to act as or
    /// a viewer, and no member that only an omniscient or public projection has.
    /// </summary>
    [Fact]
    public async Task CapturedResponsesCarryNoSeatOrProjectionMember()
    {
        using var host = PlaytestHttpTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client);
        var start = await StartAsync(browser);
        var sessionId = SessionId(start);

        var texts = new List<string> { start.GetRawText() };
        using (var read = await ReadAsync(browser, sessionId))
        {
            texts.Add(await read.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        }

        using (var applied = await ActAsync(browser, sessionId, StateHash(start), SimpleAction(start)))
        {
            texts.Add(await applied.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        }

        using (var conflict = await ActAsync(browser, sessionId, StateHash(start), SimpleAction(start)))
        {
            texts.Add(await conflict.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        }

        foreach (var text in texts)
        {
            using var document = JsonDocument.Parse(text);
            foreach (var member in Members(document.RootElement))
            {
                Assert.DoesNotContain(member, ForbiddenMembers);
            }

            // Every hidden zone of another seat is a count only.
            foreach (var session in Sessions(document.RootElement))
            {
                foreach (var player in session.GetProperty("players").EnumerateArray())
                {
                    var self = player.GetProperty("playerId").GetString() == "p1";
                    Assert.Equal(self ? JsonValueKind.Array : JsonValueKind.Null, player.GetProperty("hand").ValueKind);
                    Assert.Equal(JsonValueKind.Number, player.GetProperty("handCount").ValueKind);
                    Assert.Equal(JsonValueKind.Number, player.GetProperty("libraryCount").ValueKind);
                }
            }
        }
    }

    private static IEnumerable<JsonElement> Sessions(JsonElement root)
    {
        if (root.TryGetProperty("players", out _))
        {
            yield return root;
        }

        if (root.TryGetProperty("session", out var session))
        {
            yield return session;
        }

        if (root.TryGetProperty("current", out var current))
        {
            yield return current;
        }
    }

    private static IEnumerable<string> Members(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var member in element.EnumerateObject())
                {
                    yield return member.Name;
                    if (member.Name is "args" or "value" or "details" or "public" or "private")
                    {
                        continue;
                    }

                    foreach (var inner in Members(member.Value))
                    {
                        yield return inner;
                    }
                }

                break;
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                {
                    foreach (var inner in Members(item))
                    {
                        yield return inner;
                    }
                }

                break;
        }
    }

    private static void AssertNothingRan(PlaytestHttpTestHost host)
    {
        Assert.Equal(0, host.Availability.Calls);
        Assert.Equal(0, host.Readiness.Prepares);
        Assert.Equal(0, host.Readiness.Setups);
        Assert.Equal(0, host.Freshness.Calls);
        Assert.Equal(0, host.StoreClock.Timers);
    }
}
