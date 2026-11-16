using System.Net;
using System.Text.Json;
using Grimoire.Server.Features.Accounts.Internal.Sessions;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.Persistence;
using Grimoire.Server.IntegrationTests.Accounts;
using Grimoire.Server.IntegrationTests.Diagnostics;
using Grimoire.Server.IntegrationTests.OpenApi;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Grimoire.Server.IntegrationTests.Catalog;

/// <summary>
/// Exercises the bootstrap catalog HTTP boundary through the real composition root
/// with a substituted <see cref="ICatalogReader"/>. PostgreSQL-backed behavior lives
/// in <see cref="CatalogBootstrapPostgreSqlTests"/>.
/// </summary>
public sealed class CatalogBootstrapEndpointTests
{
    private const string ListPath = "/app-api/bootstrap/catalog/cards";
    private const string ReasonSecret = "reason-secret-91ab0c";
    private const string ObjectClassSecret = "object-secret-4d7e21";
    private const string ShellMarker = "spa-shell-marker-3c55e0";
    private static readonly Guid CardId = Guid.Parse("20000000-0000-0000-0000-000000000001");
    private static readonly Guid PrintId = Guid.Parse("30000000-0000-0000-0000-000000000001");
    private static readonly string DetailPath = $"{ListPath}/{CardId}";
    private const string DocumentedDetailPath = "/app-api/bootstrap/catalog/cards/{id}";
    private const string ProblemJson = "application/problem+json";

    [Theory]
    [InlineData(ListPath, null)]
    [InlineData("/app-api/bootstrap/catalog/cards/20000000-0000-0000-0000-000000000001", null)]
    [InlineData("/app-api/bootstrap/catalog/cards?page=0&q=ignored", null)]
    [InlineData(ListPath, "text/html")]
    [InlineData("/app-api/bootstrap/catalog/cards/20000000-0000-0000-0000-000000000001", "text/html")]
    public async Task AnonymousRequestIsRejectedBeforeTheCatalogIsRead(
        string path,
        string? accept)
    {
        var reader = new FakeCatalogReader();
        using var factory = CreateFactory(reader, signedIn: false);
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (accept is not null)
        {
            request.Headers.Accept.ParseAdd(accept);
        }

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        using var problem = await ReadProblemAsync(response);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Empty(response.Headers.WwwAuthenticate);
        Assert.Null(response.Headers.Location);
        TargetOpenApiDocument.AssertConformsToResponse(
            path.Contains("cards/", StringComparison.Ordinal) ? DocumentedDetailPath : ListPath,
            401,
            ProblemJson,
            problem.RootElement);
        Assert.Equal("urn:grimoire:problem:unauthenticated", problem.RootElement.GetProperty("type").GetString());
        Assert.Equal(401, problem.RootElement.GetProperty("status").GetInt32());
        Assert.Equal("urn:grimoire:problem:target-api", problem.RootElement.GetProperty("instance").GetString());
        Assert.False(response.Headers.Contains("Set-Cookie"));
        Assert.Equal(0, reader.Calls);
    }

    [Fact]
    public async Task ListMapsTheReaderPageToTheExactTransportShape()
    {
        var reader = new FakeCatalogReader
        {
            List = static (_, page, _) => Task.FromResult(new CatalogPage(
                [
                    new CatalogCardSummary(
                        CardId,
                        "Alpha Card",
                        ["Alpha Card"],
                        PrintId,
                        "tst",
                        "Test Set",
                        "1",
                        new DateOnly(2026, 1, 15),
                        "https://example.invalid/alpha.jpg"),
                    new CatalogCardSummary(
                        Guid.Parse("20000000-0000-0000-0000-000000000003"),
                        "Fire // Ice",
                        ["Fire", "Ice"],
                        null,
                        null,
                        null,
                        null,
                        null,
                        null)
                ],
                page,
                20,
                HasMore: true))
        };
        using var factory = CreateFactory(reader, signedIn: true);
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(
            $"{ListPath}?q=%20%20alpha%20&page=2",
            TestContext.Current.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        Assert.False(response.Headers.Contains("Set-Cookie"));
        Assert.Equal(
            """{"data":[{"id":"20000000-0000-0000-0000-000000000001","name":"Alpha Card","faceNames":["Alpha Card"],"featuredPrint":{"id":"30000000-0000-0000-0000-000000000001","setCode":"tst","setName":"Test Set","collectorNumber":"1","releasedAt":"2026-01-15","imageUri":"https://example.invalid/alpha.jpg"}},{"id":"20000000-0000-0000-0000-000000000003","name":"Fire // Ice","faceNames":["Fire","Ice"],"featuredPrint":null}],"meta":{"page":2,"pageSize":20,"hasMore":true,"query":"alpha"}}""",
            body);
        Assert.Equal(("alpha", 2), Assert.Single(reader.ListRequests));
    }

    [Theory]
    [InlineData(null, null, null)]
    [InlineData("%20%20%20", "1", null)]
    [InlineData("bolt", "01", "bolt")]
    public async Task ListDefaultsAndNormalizesOptionalInputs(
        string? rawQuery,
        string? rawPage,
        string? expectedQuery)
    {
        var reader = new FakeCatalogReader();
        using var factory = CreateFactory(reader, signedIn: true);
        using var client = factory.CreateClient();
        var parameters = new List<string>();
        if (rawQuery is not null)
        {
            parameters.Add($"q={rawQuery}");
        }

        if (rawPage is not null)
        {
            parameters.Add($"page={rawPage}");
        }

        var path = parameters.Count == 0 ? ListPath : $"{ListPath}?{string.Join('&', parameters)}";
        using var response = await client.GetAsync(path, TestContext.Current.CancellationToken);
        using var document = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal((expectedQuery, 1), Assert.Single(reader.ListRequests));
        var meta = document.RootElement.GetProperty("meta");
        Assert.Equal(1, meta.GetProperty("page").GetInt32());
        if (expectedQuery is null)
        {
            Assert.Equal(JsonValueKind.Null, meta.GetProperty("query").ValueKind);
        }
        else
        {
            Assert.Equal(expectedQuery, meta.GetProperty("query").GetString());
        }
    }

    [Fact]
    public async Task SearchTextAtTheBoundAfterTrimmingIsAccepted()
    {
        var reader = new FakeCatalogReader();
        using var factory = CreateFactory(reader, signedIn: true);
        using var client = factory.CreateClient();
        var atBound = new string('x', 200);

        using var response = await client.GetAsync(
            $"{ListPath}?q=%20{atBound}%20",
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal((atBound, 1), Assert.Single(reader.ListRequests));
    }

    [Theory]
    [InlineData("page=", new[] { "page" })]
    [InlineData("page=0", new[] { "page" })]
    [InlineData("page=-1", new[] { "page" })]
    [InlineData("page=abc", new[] { "page" })]
    [InlineData("page=1.5", new[] { "page" })]
    [InlineData("page=%201", new[] { "page" })]
    [InlineData("page=1&page=2", new[] { "page" })]
    [InlineData("page=107374183", new[] { "page" })]
    [InlineData("page=99999999999999999999", new[] { "page" })]
    [InlineData("q=__OVERSIZED__", new[] { "q" })]
    [InlineData("q=%00", new[] { "q" })]
    [InlineData("q=fire%00ice", new[] { "q" })]
    [InlineData("q=fire%09ice", new[] { "q" })]
    [InlineData("q=fire%1Bice", new[] { "q" })]
    [InlineData("q=fire&q=ice", new[] { "q" })]
    [InlineData("q=&q=", new[] { "q" })]
    [InlineData("q=__OVERSIZED__&page=0", new[] { "page", "q" })]
    public async Task InvalidListInputReturnsValidationProblemWithoutReadingTheCatalog(
        string rawQueryString,
        string[] expectedKeys)
    {
        var oversized = new string('y', 201);
        var reader = new FakeCatalogReader();
        using var factory = CreateFactory(reader, signedIn: true);
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(
            $"{ListPath}?{rawQueryString.Replace("__OVERSIZED__", oversized, StringComparison.Ordinal)}",
            TestContext.Current.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var problem = JsonDocument.Parse(body);
        var root = problem.RootElement;
        var traceId = root.GetProperty("traceId").GetString();
        Assert.False(string.IsNullOrWhiteSpace(traceId));

        // The random hex trace identifier can contain arbitrary substrings, so
        // remove it before proving the rejected input is not echoed back.
        var bodyWithoutTrace = body.Replace(traceId, string.Empty, StringComparison.Ordinal);
        Assert.DoesNotContain(oversized, bodyWithoutTrace, StringComparison.Ordinal);
        Assert.DoesNotContain("abc", bodyWithoutTrace, StringComparison.Ordinal);
        Assert.Equal("urn:grimoire:problem:validation", root.GetProperty("type").GetString());
        Assert.Equal(400, root.GetProperty("status").GetInt32());
        Assert.Equal("urn:grimoire:problem:target-api", root.GetProperty("instance").GetString());
        TargetOpenApiDocument.AssertConformsToResponse(ListPath, 400, ProblemJson, root);
        Assert.Equal(
            expectedKeys,
            root.GetProperty("errors")
                .EnumerateObject()
                .Select(static property => property.Name)
                .Order(StringComparer.Ordinal)
                .ToArray());
        Assert.Equal(0, reader.Calls);
    }

    [Theory]
    [InlineData(CatalogState.Absent, "absent", false)]
    [InlineData(CatalogState.Incompatible, "incompatible", false)]
    [InlineData(CatalogState.NotReady, "not_ready", false)]
    [InlineData(CatalogState.Absent, "absent", true)]
    [InlineData(CatalogState.Incompatible, "incompatible", true)]
    [InlineData(CatalogState.NotReady, "not_ready", true)]
    public async Task UnavailableCatalogReturnsTraceable503WithoutPayload(
        CatalogState state,
        string expectedState,
        bool detail)
    {
        var unavailable = new CatalogUnavailableException(new CatalogStateResult(
            state,
            ReasonSecret,
            ObjectClassSecret,
            "manifest-v1",
            "expected-fingerprint",
            "observed-fingerprint",
            null));
        var reader = new FakeCatalogReader
        {
            List = (_, _, _) => throw unavailable,
            Detail = (_, _) => throw unavailable
        };
        using var logs = new TestLogCollectorProvider();
        using var factory = CreateFactory(reader, signedIn: true, logs);
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(
            detail ? DetailPath : ListPath,
            TestContext.Current.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.DoesNotContain(ReasonSecret, body, StringComparison.Ordinal);
        Assert.DoesNotContain(ObjectClassSecret, body, StringComparison.Ordinal);
        Assert.DoesNotContain("fingerprint", body, StringComparison.Ordinal);
        using var problem = JsonDocument.Parse(body);
        var root = problem.RootElement;
        Assert.Equal("urn:grimoire:problem:catalog-unavailable", root.GetProperty("type").GetString());
        Assert.Equal(503, root.GetProperty("status").GetInt32());
        Assert.Equal(expectedState, root.GetProperty("catalogState").GetString());
        Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("traceId").GetString()));
        Assert.False(root.TryGetProperty("data", out _));
        Assert.False(root.TryGetProperty("name", out _));

        TargetOpenApiDocument.AssertConformsToResponse(
            detail ? DocumentedDetailPath : ListPath,
            503,
            ProblemJson,
            root);

        var completion = Assert.Single(logs.Entries, TargetLogEvents.IsRequestFailed);
        Assert.Equal(expectedState, completion.Properties["catalogState"]);
        Assert.Equal(
            detail ? "/app-api/bootstrap/catalog/cards/{id:guid}" : "/app-api/bootstrap/catalog/cards",
            completion.Properties["route"]);
    }

    [Fact]
    public async Task AvailableCatalogStateIsRecordedInRequestDiagnostics()
    {
        var reader = new FakeCatalogReader();
        using var logs = new TestLogCollectorProvider();
        using var factory = CreateFactory(reader, signedIn: true, logs);
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(ListPath, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var completion = Assert.Single(logs.Entries, TargetLogEvents.IsRequestCompleted);
        Assert.Equal("available", completion.Properties["catalogState"]);
        Assert.Equal("success", completion.Properties["outcome"]);
    }

    [Fact]
    public async Task DetailMapsTheFeaturedPrintIncludingScryfallUri()
    {
        var reader = new FakeCatalogReader
        {
            Detail = static (id, _) => Task.FromResult<CatalogCardDetail?>(new CatalogCardDetail(
                id,
                "Alpha Card",
                ["Alpha Card"],
                new CatalogFeaturedPrint(
                    PrintId,
                    "tst",
                    "Test Set",
                    "1",
                    null,
                    null,
                    "https://example.invalid/cards/alpha")))
        };
        using var factory = CreateFactory(reader, signedIn: true);
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(DetailPath, TestContext.Current.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(
            """{"id":"20000000-0000-0000-0000-000000000001","name":"Alpha Card","faceNames":["Alpha Card"],"featuredPrint":{"id":"30000000-0000-0000-0000-000000000001","setCode":"tst","setName":"Test Set","collectorNumber":"1","releasedAt":null,"imageUri":null,"scryfallUri":"https://example.invalid/cards/alpha"}}""",
            body);
        Assert.Equal(CardId, Assert.Single(reader.DetailRequests));
    }

    [Fact]
    public async Task UnknownCardReturnsNotFoundProblem()
    {
        var reader = new FakeCatalogReader
        {
            Detail = static (_, _) => Task.FromResult<CatalogCardDetail?>(null)
        };
        using var factory = CreateFactory(reader, signedIn: true);
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(DetailPath, TestContext.Current.CancellationToken);
        using var problem = await ReadProblemAsync(response);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(
            "urn:grimoire:problem:catalog-card-not-found",
            problem.RootElement.GetProperty("type").GetString());
        Assert.Equal(404, problem.RootElement.GetProperty("status").GetInt32());
        TargetOpenApiDocument.AssertConformsToResponse(
            DocumentedDetailPath,
            404,
            ProblemJson,
            problem.RootElement);
    }

    [Theory]
    [InlineData("/app-api/bootstrap/catalog/cards?page=0", 400, "urn:grimoire:problem:validation", ListPath)]
    [InlineData("/app-api/bootstrap/catalog/cards?q=fire%00ice", 400, "urn:grimoire:problem:validation", ListPath)]
    [InlineData(ListPath, 503, "urn:grimoire:problem:catalog-unavailable", ListPath)]
    [InlineData("/app-api/bootstrap/catalog/cards/20000000-0000-0000-0000-000000000001", 404, "urn:grimoire:problem:catalog-card-not-found", DocumentedDetailPath)]
    [InlineData("/app-api/unknown/route", 404, "https://www.rfc-editor.org/rfc/rfc9110#section-15.5.5", null)]
    [InlineData("/health/unknown", 404, "https://www.rfc-editor.org/rfc/rfc9110#section-15.5.5", null)]
    public async Task HtmlAcceptStillReceivesTraceableProblemJson(
        string path,
        int expectedStatus,
        string expectedType,
        string? documentedPath)
    {
        var reader = new FakeCatalogReader
        {
            List = static (_, _, _) => throw new CatalogUnavailableException(new CatalogStateResult(
                CatalogState.NotReady,
                ReasonSecret,
                null,
                "manifest-v1",
                "expected-fingerprint",
                "observed-fingerprint",
                null)),
            Detail = static (_, _) => Task.FromResult<CatalogCardDetail?>(null)
        };
        using var factory = CreateFactory(reader, signedIn: true);
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Accept.ParseAdd("text/html");

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        using var problem = await ReadProblemAsync(response);
        var root = problem.RootElement;

        Assert.Equal(expectedStatus, (int)response.StatusCode);
        Assert.Equal(expectedStatus, root.GetProperty("status").GetInt32());
        Assert.Equal(expectedType, root.GetProperty("type").GetString());
        if (expectedStatus == 400)
        {
            Assert.True(root.GetProperty("errors").EnumerateObject().Any());
        }

        if (expectedStatus == 503)
        {
            Assert.Equal("not_ready", root.GetProperty("catalogState").GetString());
        }

        if (documentedPath is not null)
        {
            TargetOpenApiDocument.AssertConformsToResponse(
                documentedPath,
                expectedStatus,
                ProblemJson,
                root);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("text/html")]
    [InlineData("text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8")]
    public async Task UnhandledFailureInDevelopmentIsRedactedProblemDetailsForAnyAccept(string? accept)
    {
        const string exceptionSecret = "unhandled-secret-5be1a7 password=do-not-leak";
        var reader = new FakeCatalogReader
        {
            List = static (_, _, _) => throw new InvalidOperationException(exceptionSecret)
        };
        using var factory = CreateFactory(reader, signedIn: true);
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, ListPath);
        if (accept is not null)
        {
            request.Headers.Accept.ParseAdd(accept);
        }

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal(ProblemJson, response.Content.Headers.ContentType?.MediaType);
        Assert.DoesNotContain(exceptionSecret, body, StringComparison.Ordinal);
        Assert.DoesNotContain("InvalidOperationException", body, StringComparison.Ordinal);
        Assert.DoesNotContain("StackTrace", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(" at ", body, StringComparison.Ordinal);
        Assert.DoesNotContain("<html", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Path.DirectorySeparatorChar + "Users" + Path.DirectorySeparatorChar, body, StringComparison.Ordinal);
        using var problem = JsonDocument.Parse(body);
        var root = problem.RootElement;
        Assert.Equal(500, root.GetProperty("status").GetInt32());
        Assert.Equal("urn:grimoire:problem:request", root.GetProperty("instance").GetString());
        Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("traceId").GetString()));
        Assert.DoesNotContain(
            root.EnumerateObject(),
            static property =>
                property.Name.Contains("exception", StringComparison.OrdinalIgnoreCase) ||
                property.Name.Contains("stack", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RequestAbortCancelsTheCatalogRead(bool detail)
    {
        var reader = new FakeCatalogReader { BlockUntilCancelled = true };
        using var logs = new TestLogCollectorProvider();
        using var factory = CreateFactory(reader, signedIn: true, logs);
        using var client = factory.CreateClient();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(
            TestContext.Current.CancellationToken);

        var request = client.GetAsync(detail ? DetailPath : ListPath, cancellation.Token);
        await reader.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await request);
        await reader.CancellationObserved.Task.WaitAsync(
            TimeSpan.FromSeconds(10),
            TestContext.Current.CancellationToken);

        var completion = await WaitForLogAsync(logs, TargetLogEvents.IsRequestFailed);
        Assert.Equal("cancelled", completion.Properties["outcome"]);
    }

    [Theory]
    [InlineData("/app-api/bootstrap/catalog/unknown")]
    [InlineData("/app-api/bootstrap/catalog/cards/not-a-guid")]
    [InlineData("/app-api/bootstrap/catalog/cards/20000000-0000-0000-0000-000000000001/extra")]
    [InlineData("/app-api/v1/cards")]
    public async Task UnknownTargetApiRouteIsProblemDetailsNotTheSpaShell(string path)
    {
        using var webRoot = new TemporaryWebRoot(ShellMarker);
        var reader = new FakeCatalogReader();
        using var factory = CreateFactory(
            reader,
            signedIn: true,
            webRoot: webRoot.Path);
        using var client = factory.CreateClient();

        using var shell = await client.GetAsync("/catalog/cards/anything", TestContext.Current.CancellationToken);
        using var response = await client.GetAsync(path, TestContext.Current.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, shell.StatusCode);
        Assert.Contains(
            ShellMarker,
            await shell.Content.ReadAsStringAsync(TestContext.Current.CancellationToken),
            StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.DoesNotContain(ShellMarker, body, StringComparison.Ordinal);
        using var problem = JsonDocument.Parse(body);
        Assert.Equal(404, problem.RootElement.GetProperty("status").GetInt32());
        Assert.Equal(
            "urn:grimoire:problem:target-api",
            problem.RootElement.GetProperty("instance").GetString());
        Assert.Equal(0, reader.Calls);
    }

    /// <summary>
    /// A session cookie for an unknown key, a tampered value, or one protected for another
    /// purpose is anonymous: the catalog answers <c>401</c> and is never read.
    /// </summary>
    [Theory]
    [InlineData("unknown")]
    [InlineData("tampered")]
    [InlineData("foreign-purpose")]
    [InlineData("not-base64")]
    public async Task UnusableSessionCookieIsAnonymous(string variant)
    {
        var reader = new FakeCatalogReader();
        var store = new InMemoryBrowserSessionStore();
        IDataProtectionProvider? protection = null;
        using var factory = TargetWebApplicationFactory.Unreachable(configure: builder =>
        {
            builder.UseEnvironment(Environments.Development);
            builder.ConfigureTestServices(services =>
            {
                services.AddSingleton<ICatalogReader>(reader);
                protection = AccountTestHosts.AddInMemorySessions(services, store);
            });
        });
        using var client = factory.CreateClient();
        store.Add(Guid.NewGuid(), "reader@example.test", out var key);
        var sessionProtector = protection!.CreateProtector(AccountSessionDefaults.ProtectorPurpose);
        var cookie = variant switch
        {
            "unknown" => WebEncoders.Base64UrlEncode(sessionProtector.Protect(new byte[AccountSessionDefaults.KeyBytes])),
            "tampered" => Tamper(WebEncoders.Base64UrlEncode(sessionProtector.Protect(key))),
            "foreign-purpose" => WebEncoders.Base64UrlEncode(protection.CreateProtector("Another.Purpose").Protect(key)),
            _ => "%%%not-base64%%%"
        };
        using var request = new HttpRequestMessage(HttpMethod.Get, ListPath);
        request.Headers.Add("Cookie", $"{AccountTestHosts.SessionCookie}={cookie}");

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        using var problem = await ReadProblemAsync(response);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("urn:grimoire:problem:unauthenticated", problem.RootElement.GetProperty("type").GetString());
        Assert.False(response.Headers.Contains("Set-Cookie"));
        Assert.Equal(0, reader.Calls);
    }

    [Fact]
    public async Task SignedInRequestReadsTheCatalogAndAnonymousDoesNot()
    {
        var reader = new FakeCatalogReader();
        using (var factory = CreateFactory(reader, signedIn: true))
        using (var client = factory.CreateClient())
        using (var response = await client.GetAsync(ListPath, TestContext.Current.CancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        Assert.Equal(1, reader.Calls);

        using (var factory = CreateFactory(reader, signedIn: false))
        using (var client = factory.CreateClient())
        using (var response = await client.GetAsync(ListPath, TestContext.Current.CancellationToken))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        Assert.Equal(1, reader.Calls);
    }

    private static string Tamper(string value)
    {
        var characters = value.ToCharArray();
        var index = characters.Length / 2;
        characters[index] = characters[index] == 'A' ? 'B' : 'A';
        return new string(characters);
    }

    private static TargetWebApplicationFactory CreateFactory(
        ICatalogReader reader,
        bool signedIn,
        ILoggerProvider? logs = null,
        string? webRoot = null)
    {
        return TargetWebApplicationFactory.Unreachable(configure: builder =>
        {
            builder.UseEnvironment(Environments.Development);
            if (webRoot is not null)
            {
                builder.UseWebRoot(webRoot);
            }

            if (logs is not null)
            {
                builder.ConfigureLogging(logging => logging.AddProvider(logs));
            }

            builder.ConfigureTestServices(services =>
            {
                services.AddSingleton(reader);

                // These tests exercise the catalog endpoints against a fake reader with
                // no platform database. Authentication runs only once the readiness gate
                // opens, so they hold it open, and a signed-in run presents a real
                // session cookie that the Accounts handler resolves from an in-memory store.
                var store = new InMemoryBrowserSessionStore();
                if (signedIn)
                {
                    var cookie = AccountTestHosts.AddSignedInTestSession(
                        services,
                        store,
                        Guid.Parse("40000000-0000-0000-0000-000000000001"),
                        "reader@example.test");
                    AccountTestHosts.InjectSessionCookie(services, new SessionCookieHolder { Value = cookie });
                }
                else
                {
                    AccountTestHosts.AddInMemorySessions(services, store);
                }
            });
        });
    }

    private static async Task<JsonDocument> ReadProblemAsync(HttpResponseMessage response)
    {
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var document = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.False(string.IsNullOrWhiteSpace(document.RootElement.GetProperty("traceId").GetString()));
        return document;
    }

    private static async Task<CapturedLogEntry> WaitForLogAsync(
        TestLogCollectorProvider logs,
        Func<CapturedLogEntry, bool> predicate)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (DateTime.UtcNow < deadline)
        {
            var entry = logs.Entries.SingleOrDefault(predicate);
            if (entry is not null)
            {
                return entry;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(20), TestContext.Current.CancellationToken);
        }

        throw new TimeoutException("The expected request completion log was not written.");
    }

    private sealed class FakeCatalogReader : ICatalogReader
    {
        private readonly List<(string? Query, int Page)> listRequests = [];
        private readonly List<Guid> detailRequests = [];
        private int calls;

        public Func<string?, int, CancellationToken, Task<CatalogPage>> List { get; init; } =
            static (_, page, _) => Task.FromResult(new CatalogPage([], page, 20, HasMore: false));

        public Func<Guid, CancellationToken, Task<CatalogCardDetail?>> Detail { get; init; } =
            static (_, _) => Task.FromResult<CatalogCardDetail?>(null);

        public bool BlockUntilCancelled { get; init; }

        public TaskCompletionSource Entered { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource CancellationObserved { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int Calls => Volatile.Read(ref calls);

        public IReadOnlyList<(string? Query, int Page)> ListRequests
        {
            get
            {
                lock (listRequests)
                {
                    return [.. listRequests];
                }
            }
        }

        public IReadOnlyList<Guid> DetailRequests
        {
            get
            {
                lock (detailRequests)
                {
                    return [.. detailRequests];
                }
            }
        }

        public async Task<CatalogPage> ListAsync(
            string? query,
            int page,
            CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref calls);
            lock (listRequests)
            {
                listRequests.Add((query, page));
            }

            await BlockAsync(cancellationToken);
            return await List(query, page, cancellationToken);
        }

        public async Task<CatalogCardDetail?> GetDetailAsync(
            Guid id,
            CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref calls);
            lock (detailRequests)
            {
                detailRequests.Add(id);
            }

            await BlockAsync(cancellationToken);
            return await Detail(id, cancellationToken);
        }

        private async Task BlockAsync(CancellationToken cancellationToken)
        {
            if (!BlockUntilCancelled)
            {
                return;
            }

            Entered.TrySetResult();
            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                CancellationObserved.TrySetResult();
                throw;
            }
        }
    }

    private sealed class TemporaryWebRoot : IDisposable
    {
        public TemporaryWebRoot(string marker)
        {
            Path = Directory.CreateTempSubdirectory("grimoire-webroot-").FullName;
            File.WriteAllText(
                System.IO.Path.Combine(Path, "index.html"),
                $"<!doctype html><title>{marker}</title><div id=\"app\"></div>");
        }

        public string Path { get; }

        public void Dispose()
        {
            Directory.Delete(Path, recursive: true);
        }
    }
}
