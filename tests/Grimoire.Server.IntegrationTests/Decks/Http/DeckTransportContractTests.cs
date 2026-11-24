using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Features.Decks.Contracts;
using Grimoire.Server.Features.Decks.Internal.Http;
using Grimoire.Server.Http;
using Grimoire.Server.Infrastructure.Diagnostics;
using Grimoire.Server.IntegrationTests.Catalog;
using Grimoire.Server.IntegrationTests.Diagnostics;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using static Grimoire.Server.IntegrationTests.Decks.Http.DeckRequests;

namespace Grimoire.Server.IntegrationTests.Decks.Http;

/// <summary>
/// The pipeline around every <c>/app-api/decks/**</c> operation: the session-only policy,
/// request protection, the deck gate, the 512 KiB limit, request syntax, and the malformed
/// deck identifier, each answered before any deck service runs.
/// </summary>
public sealed class DeckTransportContractTests
{
    private static readonly string[] BodyOperationNames =
    [
        "CreateDeck", "UpdateDeck", "PutDeckEntry", "UpdateDeckEntry", "DesignateDeckCommander",
        "PreviewDeckImport", "PreviewDeckImportFile", "ApplyDeckImport"
    ];

    [Theory]
    [MemberData(nameof(DeckRequests.AllOperations), MemberType = typeof(DeckRequests))]
    public async Task ABearerTokenWithEveryScopeIsUnauthenticated(string name)
    {
        var operation = Operation(name);
        using var host = DeckTransportTestHost.Create();
        using var client = host.CreateClient();
        using var request = new HttpRequestMessage(operation.Method, operation.AnyPath()) { Content = operation.Body?.Invoke() };
        request.Headers.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            TestBearerHandler.Token(
                ApiScopes.OpenId, ApiScopes.CardsRead, ApiScopes.CardsWrite, ApiScopes.CatalogRead, ApiScopes.CatalogAdmin));

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        using var _ = await ProblemAsync(response, HttpStatusCode.Unauthorized, ProblemTypes.Unauthenticated);
        Assert.Equal(0, host.Gate.Calls);
        Assert.Empty(host.Services.Calls);
    }

    [Theory]
    [MemberData(nameof(DeckRequests.AllOperations), MemberType = typeof(DeckRequests))]
    public async Task NoSessionIsUnauthenticated(string name)
    {
        var operation = Operation(name);
        using var host = DeckTransportTestHost.Create();
        using var client = host.CreateClient();
        using var request = new HttpRequestMessage(operation.Method, operation.AnyPath()) { Content = operation.Body?.Invoke() };

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        using var _ = await ProblemAsync(response, HttpStatusCode.Unauthorized, ProblemTypes.Unauthenticated);
        Assert.Equal(0, host.Gate.Calls);
        Assert.Empty(host.Services.Calls);
    }

    [Theory]
    [MemberData(nameof(DeckRequests.UnsafeOperations), MemberType = typeof(DeckRequests))]
    public async Task AnUnsafeRequestWithoutTheAntiforgeryTokenIsRefused(string name)
    {
        var operation = Operation(name);
        using var host = DeckTransportTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, TestContext.Current.CancellationToken);

        using var response = await SendAsync(browser, operation.Method, operation.AnyPath(), operation.Body?.Invoke(), antiforgery: false);

        using var _ = await ProblemAsync(response, HttpStatusCode.BadRequest, ProblemTypes.Antiforgery);
        Assert.Equal(0, host.Gate.Calls);
        Assert.Empty(host.Services.Calls);
    }

    [Theory]
    [MemberData(nameof(DeckRequests.UnsafeOperations), MemberType = typeof(DeckRequests))]
    public async Task AnUnsafeRequestForAnotherExpectedUserIsRefused(string name)
    {
        var operation = Operation(name);
        using var host = DeckTransportTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, TestContext.Current.CancellationToken);

        using (var missing = await SendAsync(browser, operation.Method, operation.AnyPath(), operation.Body?.Invoke(), expectedUser: false))
        {
            using var _ = await ProblemAsync(missing, HttpStatusCode.Conflict, ProblemTypes.PrincipalChanged);
        }

        browser.ExpectedUser = DeckTransportTestHost.OtherUserId;
        using (var other = await SendAsync(browser, operation.Method, operation.AnyPath(), operation.Body?.Invoke()))
        {
            using var _ = await ProblemAsync(other, HttpStatusCode.Conflict, ProblemTypes.PrincipalChanged);
        }

        Assert.Equal(0, host.Gate.Calls);
        Assert.Empty(host.Services.Calls);
    }

    public static TheoryData<string, DecksState, string> UnavailableCases()
    {
        var data = new TheoryData<string, DecksState, string>();
        foreach (var operation in DeckRequests.Operations)
        {
            data.Add(operation.Name, DecksState.Absent, DecksStateTokens.Absent);
            data.Add(operation.Name, DecksState.Incompatible, DecksStateTokens.Incompatible);
        }

        return data;
    }

    /// <summary>
    /// The gate answers first: before the body is read or its syntax checked, and before the
    /// identifier is bound, so even a malformed request answers <c>503</c>.
    /// </summary>
    [Theory]
    [MemberData(nameof(UnavailableCases))]
    public async Task AnUnavailableDeckFeatureAnswers503FirstWithTheState(string name, DecksState state, string token)
    {
        var operation = Operation(name);
        using var logs = new TestLogCollectorProvider();
        using var host = DeckTransportTestHost.Create(state, logs);
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, TestContext.Current.CancellationToken);

        foreach (var (path, body) in new (string, Func<HttpContent?>)[]
                 {
                     (operation.AnyPath(), () => operation.Body?.Invoke()),
                     (operation.Path("not-a-deck", "not-an-entry", "not-a-commander"),
                         () => operation.Body is null ? null : RawJson("{not json"))
                 })
        {
            using var response = await SendAsync(browser, operation.Method, path, body());
            using var problem = await ProblemAsync(response, HttpStatusCode.ServiceUnavailable, DeckProblemTypes.Unavailable);
            Assert.Equal(DeckFailureText.UnavailableTitle, problem.RootElement.GetProperty("title").GetString());
            Assert.Equal(token, problem.RootElement.GetProperty(DeckProblemTypes.StateMember).GetString());
        }

        Assert.Equal(2, host.Gate.Calls);
        Assert.Equal(DiagnosticEvents.DecksBrowserTransport, host.Gate.LastTransport);
        Assert.Empty(host.Services.Calls);
        var events = logs.Entries.Where(static entry => entry.EventId.Id == 1804).ToArray();
        Assert.Equal(2, events.Length);
        Assert.All(events, entry => Assert.Contains($"state={token}", entry.SearchableText, StringComparison.Ordinal));
    }

    public static TheoryData<string, bool> OversizeCases()
    {
        var data = new TheoryData<string, bool>();
        foreach (var name in BodyOperationNames)
        {
            data.Add(name, false);
            data.Add(name, true);
        }

        return data;
    }

    /// <summary>A body over 512 KiB answers <c>413</c>, declared or chunked, before syntax and the service.</summary>
    [Theory]
    [MemberData(nameof(OversizeCases))]
    public async Task ABodyOver512KiBAnswers413(string name, bool chunked)
    {
        var operation = Operation(name);
        using var host = DeckTransportTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, TestContext.Current.CancellationToken);
        var mediaType = name == "PreviewDeckImportFile" ? "multipart/form-data; boundary=x" : "application/json";
        var bytes = Encoding.UTF8.GetBytes(new string(' ', MaxBodyBytes + 1));
        HttpContent content = chunked ? new ChunkedContent(bytes, mediaType) : new ByteArrayContent(bytes);
        content.Headers.ContentType = MediaTypeHeaderValue.Parse(mediaType);

        using var response = await SendAsync(browser, operation.Method, operation.Path("not-a-deck", "x", "x"), content);

        using var problem = await ProblemAsync(response, HttpStatusCode.RequestEntityTooLarge, ProblemTypes.PayloadTooLarge);
        Assert.Equal(DeckFailureText.PayloadTooLargeTitle, problem.RootElement.GetProperty("title").GetString());
        Assert.Equal(1, host.Gate.Calls);
        Assert.Empty(host.Services.Calls);
    }

    /// <summary>A body of exactly 512 KiB is read and passed on: the service answers it.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ABodyOfExactly512KiBReachesTheService(bool chunked)
    {
        using var host = DeckTransportTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, TestContext.Current.CancellationToken);
        const string head = """{"name":"Elves","notes":" """;
        const string tail = "\"}";
        var json = head + new string('n', MaxBodyBytes - head.Length - tail.Length) + tail;
        var bytes = Encoding.UTF8.GetBytes(json);
        Assert.Equal(MaxBodyBytes, bytes.Length);
        HttpContent content = chunked ? new ChunkedContent(bytes, "application/json") : RawJson(json);

        using var response = await SendAsync(browser, HttpMethod.Post, Prefix, content);

        var errors = await ValidationAsync(response, "notes");
        Assert.Equal([InMemoryDeckServices.NotesTooLong], Messages(errors, "notes"));
        Assert.Equal(1, host.Services.CallCount("create"));
    }

    public static TheoryData<string, string, string, string[]> SyntaxCases() => new()
    {
        { "CreateDeck", "application/json", "{not json", [DeckAnswers.BodyMember] },
        { "CreateDeck", "application/json", "", [DeckAnswers.BodyMember] },
        { "CreateDeck", "application/json", "[1]", [DeckAnswers.BodyMember] },
        { "CreateDeck", "application/json", "\"Elves\"", [DeckAnswers.BodyMember] },
        { "CreateDeck", "application/json", "{} {}", [DeckAnswers.BodyMember] },
        { "CreateDeck", "text/plain", """{"name":"Elves"}""", [DeckAnswers.BodyMember] },
        { "CreateDeck", "application/json", """{"name":1,"notes":false,"importText":[]}""", ["name", "notes", "importText"] },
        { "CreateDeck", "application/json", """{"name":"\ud800"}""", ["name"] },
        { "CreateDeck", "application/json", """{"name":"Elves\u0000","notes":"a\u0000b"}""", ["name", "notes"] },
        { "UpdateDeck", "application/json", """{"name":"\u0000"}""", ["name"] },
        { "UpdateDeck", "application/json", """{"notes":"Go wide\u0000"}""", ["notes"] },
        { "UpdateDeck", "application/json", """{"format":true}""", ["format"] },
        { "PutDeckEntry", "application/json", "{}", ["oracleCardId", "quantity"] },
        { "PutDeckEntry", "application/json", """{"section":1,"oracleCardId":"60000000-0000-4000-8000-000000000003","quantity":4}""", ["section"] },
        { "PutDeckEntry", "application/json", """{"section":"mainboard","oracleCardId":"nope","quantity":4}""", ["oracleCardId"] },
        { "PutDeckEntry", "application/json", """{"section":"mainboard","oracleCardId":"60000000000040008000000000000003","quantity":4}""", ["oracleCardId"] },
        { "PutDeckEntry", "application/json", """{"section":"mainboard","oracleCardId":"60000000-0000-4000-8000-000000000003","catalogPrintId":5,"quantity":4}""", ["catalogPrintId"] },
        { "PutDeckEntry", "application/json", """{"section":"mainboard","oracleCardId":"60000000-0000-4000-8000-000000000003","quantity":1.5}""", ["quantity"] },
        { "PutDeckEntry", "application/json", """{"section":"mainboard","oracleCardId":"60000000-0000-4000-8000-000000000003","quantity":"4"}""", ["quantity"] },
        { "PutDeckEntry", "application/json", """{"section":"mainboard","oracleCardId":"60000000-0000-4000-8000-000000000003","quantity":4e0}""", ["quantity"] },
        { "UpdateDeckEntry", "application/json", "{}", ["quantity"] },
        { "UpdateDeckEntry", "application/json", """{"quantity":null}""", ["quantity"] },
        { "DesignateDeckCommander", "application/json", """{"oracleCardId":null}""", ["oracleCardId"] },
        { "DesignateDeckCommander", "application/json", """{"oracleCardId":"60000000-0000-4000-8000-000000000003","role":7}""", ["role"] },
        { "PreviewDeckImport", "application/json", """{"mode":"Merge_Add","text":"1 Forest"}""", ["mode"] },
        { "PreviewDeckImport", "application/json", """{"mode":"merge","text":"1 Forest"}""", ["mode"] },
        { "PreviewDeckImport", "application/json", """{"mode":"replace-all","text":"1 Forest"}""", ["mode"] },
        { "PreviewDeckImport", "application/json", """{"mode":"merge_add"}""", ["text"] },
        { "PreviewDeckImport", "application/json", "{}", ["mode", "text"] },
        { "ApplyDeckImport", "application/json", """{"mode":"replace_all","text":"1 Forest"}""", ["deckFingerprint", "previewFingerprint"] },
        { "ApplyDeckImport", "application/json", """{"mode":"everything","text":1,"deckFingerprint":"a","previewFingerprint":"b"}""", ["mode", "text"] }
    };

    /// <summary>
    /// Request syntax answers <c>400</c> keyed by the camelCase member, before the identifier:
    /// the same answer for a malformed and a well-formed deck identifier, and no service call.
    /// </summary>
    [Theory]
    [MemberData(nameof(SyntaxCases))]
    public async Task RequestSyntaxAnswers400BeforeTheIdentifierAndTheService(
        string name,
        string mediaType,
        string body,
        string[] keys)
    {
        var operation = Operation(name);
        using var host = DeckTransportTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, TestContext.Current.CancellationToken);

        foreach (var path in new[] { operation.AnyPath(), operation.Path("not-a-deck", "not-an-entry", "x") })
        {
            using var response = await SendAsync(browser, operation.Method, path, RawJson(body, mediaType));
            var errors = await ValidationAsync(response, keys);
            foreach (var key in keys)
            {
                var expected = key switch
                {
                    DeckAnswers.BodyMember => DeckFailureText.BodyNotObject,
                    "mode" => DeckFailureText.InvalidMode,
                    _ when body.Contains($"\"{key}\"", StringComparison.Ordinal) && !body.Contains($"\"{key}\":null", StringComparison.Ordinal) =>
                        DeckFailureText.Invalid,
                    _ => DeckFailureText.Required
                };
                Assert.Equal([expected], Messages(errors, key));
            }
        }

        Assert.Empty(host.Services.Calls);
    }

    public static TheoryData<string, string> MalformedDeckIdentifiers()
    {
        var data = new TheoryData<string, string>();
        foreach (var operation in DeckRequests.Operations.Where(static operation => operation.AddressesDeck))
        {
            foreach (var id in new[]
                     {
                         "not-a-deck",
                         "60000000000040008000000000000001",
                         "{60000000-0000-4000-8000-000000000001}",
                         "60000000-0000-4000-8000-00000000000g",
                         " 60000000-0000-4000-8000-000000000001"
                     })
            {
                data.Add(operation.Name, id);
            }
        }

        return data;
    }

    /// <summary>A malformed deck identifier is <c>404</c> <c>deck-not-found</c>, never a service call.</summary>
    [Theory]
    [MemberData(nameof(MalformedDeckIdentifiers))]
    public async Task AMalformedDeckIdentifierIsDeckNotFoundWithoutAServiceCall(string name, string id)
    {
        var operation = Operation(name);
        using var host = DeckTransportTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, TestContext.Current.CancellationToken);

        using var response = await SendAsync(
            browser,
            operation.Method,
            operation.Path(Uri.EscapeDataString(id), Guid.NewGuid().ToString("D"), Guid.NewGuid().ToString("D")),
            operation.Body?.Invoke());

        using var problem = await ProblemAsync(response, HttpStatusCode.NotFound, DeckProblemTypes.DeckNotFound);
        Assert.Equal(DeckFailureText.DeckNotFoundTitle, problem.RootElement.GetProperty("title").GetString());
        Assert.Equal(1, host.Gate.Calls);
        Assert.Empty(host.Services.Calls);
    }

    /// <summary>The upper-case hyphenated form names the same deck.</summary>
    [Fact]
    public async Task AnUpperCaseDeckIdentifierBinds()
    {
        using var host = DeckTransportTestHost.Create();
        var seed = Seed(host);
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, TestContext.Current.CancellationToken);

        using var response = await SendAsync(browser, HttpMethod.Get, $"{Prefix}/{seed.DeckId.ToString("D").ToUpperInvariant()}");

        using var body = await OkAsync(response);
        Assert.Equal(seed.DeckId, body.RootElement.GetProperty("deck").GetProperty("id").GetGuid());
    }

    /// <summary>
    /// Every operation is a named application-document endpoint under the prefix, behind the
    /// session-only policy and both request-protection filters, in no public group; each body
    /// operation declares the 512 KiB limit.
    /// </summary>
    [Fact]
    public void EveryEndpointCarriesTheBrowserTransportMetadata()
    {
        using var host = DeckTransportTestHost.Create();

        var endpoints = host.Endpoints();

        Assert.Equal(
            DeckRequests.Operations.Select(static operation => operation.Name).Order(StringComparer.Ordinal),
            endpoints.Select(static endpoint => endpoint.Metadata.GetMetadata<IEndpointNameMetadata>()!.EndpointName).Order(StringComparer.Ordinal));
        foreach (var endpoint in endpoints)
        {
            var name = endpoint.Metadata.GetMetadata<IEndpointNameMetadata>()!.EndpointName;
            var operation = Operation(name);
            Assert.Equal(operation.Template.Replace("{deck}", "{id}", StringComparison.Ordinal)
                    .Replace("{entry}", "{entryId}", StringComparison.Ordinal)
                    .Replace("{commander}", "{commanderId}", StringComparison.Ordinal),
                endpoint.RoutePattern.RawText?.TrimEnd('/'));
            Assert.Equal([operation.Method.Method], endpoint.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods);
            var authorization = endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>();
            Assert.Equal([AccountsPolicies.AuthenticatedUser], authorization.Select(static data => data.Policy));
            Assert.All(authorization, static data => Assert.Null(data.AuthenticationSchemes));
            Assert.NotNull(endpoint.Metadata.GetMetadata<ExpectedUserProtectionMetadata>());
            Assert.NotNull(endpoint.Metadata.GetMetadata<AntiforgeryProtectionMetadata>());
            Assert.Null(endpoint.Metadata.GetMetadata<ExpectedUserExemptionMetadata>());
            Assert.Null(endpoint.Metadata.GetMetadata<IEndpointGroupNameMetadata>()?.EndpointGroupName);
            Assert.Contains(OpenApiDocuments.DecksTag, endpoint.Metadata.GetMetadata<ITagsMetadata>()!.Tags);
            Assert.Null(endpoint.Metadata.GetMetadata<IAllowAnonymous>());
            Assert.Contains(ProblemTypes.Unauthenticated, ProblemTypesOf(endpoint, StatusCodes.Status401Unauthorized));
            Assert.Equal(
                BodyOperationNames.Contains(name) ? MaxBodyBytes : null,
                endpoint.Metadata.GetMetadata<IRequestSizeLimitMetadata>()?.MaxRequestBodySize);

            // Every unsafe operation documents request protection's principal-changed 409.
            var conflictTypes = ProblemTypesOf(endpoint, StatusCodes.Status409Conflict);
            Assert.Equal(operation.IsUnsafe, conflictTypes.Contains(ProblemTypes.PrincipalChanged));
            Assert.Equal(
                operation.IsUnsafe,
                endpoint.Metadata.GetOrderedMetadata<IProducesResponseTypeMetadata>().Any(static produces => produces.StatusCode == StatusCodes.Status409Conflict));
        }
    }

    /// <summary>The Problem types an endpoint names for <paramref name="status"/>, read from its documentation metadata.</summary>
    private static string[] ProblemTypesOf(RouteEndpoint endpoint, int status) =>
    [
        .. endpoint.Metadata
            .Where(static item => item.GetType().Name == "ProblemTypesMetadata")
            .Where(item => (int)item.GetType().GetProperty("StatusCode")!.GetValue(item)! == status)
            .SelectMany(static item => (IReadOnlyList<string>)item.GetType().GetProperty("Types")!.GetValue(item)!)
    ];
}
