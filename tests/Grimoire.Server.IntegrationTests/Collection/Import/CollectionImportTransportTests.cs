using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Features.Collection.Contracts;
using Grimoire.Server.IntegrationTests.Accounts;
using Grimoire.Server.IntegrationTests.Catalog;

namespace Grimoire.Server.IntegrationTests.Collection.Import;

/// <summary>
/// Requests to the two import routes as a signed-in browser sends them: the antiforgery
/// header and the expected-user header unless a test leaves them out.
/// </summary>
internal static class CollectionImportRequests
{
    public const string Preview = "/app-api/collection/import/preview";
    public const string Apply = "/app-api/collection/import/apply";

    /// <summary>A multipart preview body with one <c>file</c> part per entry.</summary>
    public static HttpRequestMessage PreviewRequest(AccountBrowser? browser, params byte[][] files)
    {
        var content = new MultipartFormDataContent();
        foreach (var file in files)
        {
            var part = new ByteArrayContent(file);
            part.Headers.ContentType = new MediaTypeHeaderValue("text/csv");
            content.Add(part, "file", "export.csv");
        }

        return Protect(new HttpRequestMessage(HttpMethod.Post, Preview) { Content = content }, browser);
    }

    public static HttpRequestMessage ApplyRequest(AccountBrowser? browser, string json, string? contentType = "application/json")
    {
        var content = new StringContent(json, Encoding.UTF8);
        content.Headers.ContentType = contentType is null ? null : new MediaTypeHeaderValue(contentType);
        return Protect(new HttpRequestMessage(HttpMethod.Post, Apply) { Content = content }, browser);
    }

    public static string ApplyBody(string sourceText, string previewFingerprint) =>
        JsonSerializer.Serialize(new { sourceText, previewFingerprint });

    private static HttpRequestMessage Protect(HttpRequestMessage request, AccountBrowser? browser)
    {
        if (browser?.AntiforgeryToken is { } token)
        {
            request.Headers.Add("X-XSRF-TOKEN", token);
        }

        if (browser?.ExpectedUser is { } expected)
        {
            request.Headers.Add("X-Grimoire-Expected-User", expected.ToString("D"));
        }

        return request;
    }
}

/// <summary>
/// The import routes' refusals that come before the import service, with no database: the
/// session policy (anonymous and bearer callers), request protection, the collection gate, the
/// body limits, and the request members. None of them reaches the service.
/// </summary>
public sealed class CollectionImportTransportTests
{
    private static readonly byte[] SmallFile = Encoding.UTF8.GetBytes("Name,Set code\n");

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public static TheoryData<string> Routes => [CollectionImportRequests.Preview, CollectionImportRequests.Apply];

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task AnAnonymousCallerIsUnauthenticated(string route)
    {
        using var host = CollectionTransportTestHost.Create();
        using var client = host.CreateClient();

        using var response = await client.SendAsync(Request(route, null), Cancellation);

        await AssertProblemAsync(response, HttpStatusCode.Unauthorized, "urn:grimoire:problem:unauthenticated");
        Assert.Equal(0, host.Probe.Calls);
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task ABearerCallerIsUnauthenticated(string route)
    {
        using var host = CollectionTransportTestHost.Create();
        using var client = host.CreateClient();
        using var request = Request(route, null);
        request.Headers.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            TestBearerHandler.Token(ApiScopes.CardsRead, ApiScopes.CardsWrite));

        using var response = await client.SendAsync(request, Cancellation);

        await AssertProblemAsync(response, HttpStatusCode.Unauthorized, "urn:grimoire:problem:unauthenticated");
        Assert.Equal(0, host.Probe.Calls);
    }

    /// <summary>The import is browser-only: the same paths under <c>/api/v1</c> are unknown public routes.</summary>
    [Theory]
    [InlineData("/api/v1/cards/import/preview")]
    [InlineData("/api/v1/cards/import/apply")]
    [InlineData("/api/v1/collection/import/preview")]
    public async Task NoPublicApiRouteImports(string route)
    {
        using var host = CollectionTransportTestHost.Create();
        using var client = host.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, route) { Content = new ByteArrayContent(SmallFile) };
        request.Headers.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            TestBearerHandler.Token(ApiScopes.CardsRead, ApiScopes.CardsWrite));

        using var response = await client.SendAsync(request, Cancellation);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(0, host.Probe.Calls);
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task ARequestWithoutTheAntiforgeryTokenIsRefused(string route)
    {
        using var host = CollectionTransportTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, Cancellation);
        browser.AntiforgeryToken = null;

        using var response = await browser.SendAsync(Request(route, browser), Cancellation);

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "urn:grimoire:problem:antiforgery");
        Assert.Equal(0, host.Probe.Calls);
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task ARequestForAnotherSignedInUserIsAPrincipalChange(string route)
    {
        using var host = CollectionTransportTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, Cancellation);
        browser.ExpectedUser = Guid.Parse("40000000-0000-0000-0000-0000000000ff");

        using var response = await browser.SendAsync(Request(route, browser), Cancellation);

        await AssertProblemAsync(response, HttpStatusCode.Conflict, "urn:grimoire:problem:principal-changed");
        Assert.Equal(0, host.Probe.Calls);
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task AnUnavailableCollectionRefusesBothRoutes(string route)
    {
        using var host = CollectionTransportTestHost.Create(CollectionState.Absent);
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, Cancellation);

        using var response = await browser.SendAsync(Request(route, browser), Cancellation);

        var body = await AssertProblemAsync(response, HttpStatusCode.ServiceUnavailable, "urn:grimoire:problem:collection-unavailable");
        Assert.Equal("absent", body.GetProperty("collectionState").GetString());
    }

    [Fact]
    public async Task APreviewBodyOverItsLimitIsTooLarge()
    {
        using var host = CollectionTransportTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, Cancellation);

        using var response = await browser.SendAsync(
            CollectionImportRequests.PreviewRequest(browser, new byte[2_162_688]),
            Cancellation);

        await AssertProblemAsync(response, HttpStatusCode.RequestEntityTooLarge, "urn:grimoire:problem:payload-too-large");
    }

    [Fact]
    public async Task AnApplyBodyOverItsLimitIsTooLarge()
    {
        using var host = CollectionTransportTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, Cancellation);

        using var response = await browser.SendAsync(
            CollectionImportRequests.ApplyRequest(browser, CollectionImportRequests.ApplyBody(new string('a', 4_718_592), "f")),
            Cancellation);

        await AssertProblemAsync(response, HttpStatusCode.RequestEntityTooLarge, "urn:grimoire:problem:payload-too-large");
    }

    [Fact]
    public async Task APreviewNeedsExactlyOneFilePart()
    {
        using var host = CollectionTransportTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, Cancellation);

        using var none = await browser.SendAsync(CollectionImportRequests.PreviewRequest(browser), Cancellation);
        using var two = await browser.SendAsync(CollectionImportRequests.PreviewRequest(browser, SmallFile, SmallFile), Cancellation);

        var noneBody = await AssertProblemAsync(none, HttpStatusCode.BadRequest, "urn:grimoire:problem:validation");
        Assert.Equal("Choose a ManaBox CSV export file.", noneBody.GetProperty("errors").GetProperty("file")[0].GetString());
        var twoBody = await AssertProblemAsync(two, HttpStatusCode.BadRequest, "urn:grimoire:problem:validation");
        Assert.Equal("Upload one file at a time.", twoBody.GetProperty("errors").GetProperty("file")[0].GetString());
    }

    [Theory]
    [InlineData("""{"previewFingerprint":"f"}""", "sourceText", "can't be blank")]
    [InlineData("""{"sourceText":" \n\t","previewFingerprint":"f"}""", "sourceText", "can't be blank")]
    [InlineData("""{"sourceText":7,"previewFingerprint":"f"}""", "sourceText", "is invalid")]
    [InlineData("""{"sourceText":"\ud800","previewFingerprint":"f"}""", "sourceText", "is invalid")]
    [InlineData("""{"sourceText":"a","previewFingerprint":null}""", "previewFingerprint", "can't be blank")]
    [InlineData("""{"source_text":"a","preview_fingerprint":"f"}""", "sourceText", "can't be blank")]
    [InlineData("""[]""", "body", "must be a JSON object")]
    [InlineData("""{""", "body", "must be a JSON object")]
    public async Task AMalformedApplyMemberIsAValidationProblem(string json, string field, string message)
    {
        using var host = CollectionTransportTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, Cancellation);

        using var response = await browser.SendAsync(CollectionImportRequests.ApplyRequest(browser, json), Cancellation);

        var body = await AssertProblemAsync(response, HttpStatusCode.BadRequest, "urn:grimoire:problem:validation");
        Assert.Equal(message, body.GetProperty("errors").GetProperty(field)[0].GetString());
    }

    [Fact]
    public async Task AnApplyWithAnotherMediaTypeIsAValidationProblem()
    {
        using var host = CollectionTransportTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, Cancellation);

        using var response = await browser.SendAsync(
            CollectionImportRequests.ApplyRequest(browser, CollectionImportRequests.ApplyBody("a", "f"), "text/plain"),
            Cancellation);

        var body = await AssertProblemAsync(response, HttpStatusCode.BadRequest, "urn:grimoire:problem:validation");
        Assert.True(body.GetProperty("errors").TryGetProperty("body", out _));
    }

    private static HttpRequestMessage Request(string route, AccountBrowser? browser) =>
        route == CollectionImportRequests.Preview
            ? CollectionImportRequests.PreviewRequest(browser, SmallFile)
            : CollectionImportRequests.ApplyRequest(browser, CollectionImportRequests.ApplyBody("a", "f"));

    private static async Task<JsonElement> AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string type)
    {
        var text = await response.Content.ReadAsStringAsync(Cancellation);
        Assert.True(status == response.StatusCode, $"{response.StatusCode}: {text}");
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var body = JsonElement.Parse(text);
        Assert.Equal(type, body.GetProperty("type").GetString());
        return body;
    }
}
