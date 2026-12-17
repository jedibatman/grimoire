using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Features.Collection.Contracts;
using Grimoire.Server.Http;
using Grimoire.Server.IntegrationTests.Accounts;
using Grimoire.Server.IntegrationTests.Catalog;
using Grimoire.Server.IntegrationTests.Decks.Http;

namespace Grimoire.Server.IntegrationTests.Collection.Import;

/// <summary>
/// Requests to the two ManaBox CSV import routes as a signed-in browser sends them: one
/// multipart body with the antiforgery header and the expected-user header unless a test leaves
/// them out.
/// </summary>
internal static class CollectionImportRequests
{
    public const string Preview = "/app-api/collection/import/manabox-csv/preview";
    public const string Apply = "/app-api/collection/import/manabox-csv/apply";

    /// <summary>A preview body: the <c>file</c> part, the mode <c>add</c>, and a <c>noAccountIds</c> part when given.</summary>
    public static HttpRequestMessage PreviewRequest(AccountBrowser? browser, byte[] file, string? noAccountIds = null) =>
        Multipart(browser, Preview, [file], [("mode", "add"), .. NoAccountIdsPart(noAccountIds)]);

    /// <summary>An apply body: the file again, the mode <c>add</c>, the preview's fingerprint, and a <c>noAccountIds</c> part when given.</summary>
    public static HttpRequestMessage ApplyRequest(AccountBrowser? browser, byte[] file, string previewFingerprint, string? noAccountIds = null) =>
        Multipart(browser, Apply, [file], [("mode", "add"), ("previewFingerprint", previewFingerprint), .. NoAccountIdsPart(noAccountIds)]);

    /// <summary>The <c>noAccountIds</c> field, or none when <paramref name="value"/> is null.</summary>
    public static (string Name, string Value)[] NoAccountIdsPart(string? value) => value is null ? [] : [("noAccountIds", value)];

    /// <summary>
    /// Moves the antiforgery token from the header into the multipart body, as a form field, so
    /// request protection reads the form before the route does and the route reads that form.
    /// </summary>
    public static HttpRequestMessage TokenInForm(HttpRequestMessage request, AccountBrowser browser)
    {
        request.Headers.Remove("X-XSRF-TOKEN");
        ((MultipartFormDataContent)request.Content!).Add(new StringContent(browser.AntiforgeryToken!), AppApiRequestProtection.AntiforgeryFormField);
        return request;
    }

    /// <summary>A multipart body to <paramref name="route"/>: one <c>file</c> part per file, then the fields in order.</summary>
    public static HttpRequestMessage Multipart(
        AccountBrowser? browser,
        string route,
        byte[][] files,
        params (string Name, string Value)[] fields)
    {
        var content = new MultipartFormDataContent();
        foreach (var file in files)
        {
            var part = new ByteArrayContent(file);
            part.Headers.ContentType = new MediaTypeHeaderValue("text/csv");
            content.Add(part, "file", "export.csv");
        }

        foreach (var (name, value) in fields)
        {
            content.Add(new StringContent(value, Encoding.UTF8), name);
        }

        return Protect(new HttpRequestMessage(HttpMethod.Post, route) { Content = content }, browser);
    }

    /// <summary>A JSON body, as today's page sent the apply before the move.</summary>
    public static HttpRequestMessage JsonRequest(AccountBrowser? browser, string route, string json) =>
        Protect(
            new HttpRequestMessage(HttpMethod.Post, route)
            {
                Content = new StringContent(json, Encoding.UTF8, new MediaTypeHeaderValue("application/json"))
            },
            browser);

    public static HttpRequestMessage Protect(HttpRequestMessage request, AccountBrowser? browser)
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
/// The moved import routes' refusals that come before the import pipeline, with no database
/// (design Decisions 15 and 16): the format, matched during routing before any authorization;
/// the session policy (anonymous and bearer callers); request protection; the collection gate;
/// the format's body limit; and the request members. None of them reaches the pipeline. The
/// answers the pipeline gives run against PostgreSQL in <see cref="CollectionImportHttpPostgreSqlTests"/>.
/// </summary>
public sealed class CollectionImportTransportTests
{
    private const string FallbackNotFoundType = "https://www.rfc-editor.org/rfc/rfc9110#section-15.5.5";

    private static readonly byte[] SmallFile = Encoding.UTF8.GetBytes("Name,Set code\n");
    private static readonly string Fingerprint = new('0', 64);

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
    [InlineData("/api/v1/collection/import/manabox-csv/preview")]
    [InlineData("/api/v1/collection/import/grimoire-backup/preview")]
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

    /// <summary>The routes moved with no compatibility route: the old paths are unknown paths.</summary>
    [Theory]
    [InlineData("/app-api/collection/import/preview")]
    [InlineData("/app-api/collection/import/apply")]
    public async Task TheOldRoutesAnswerTheFallbacksNotFound(string route)
    {
        using var host = CollectionTransportTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, Cancellation);

        using var multipart = await browser.SendAsync(
            CollectionImportRequests.Multipart(browser, route, [SmallFile], ("mode", "add"), ("previewFingerprint", Fingerprint)),
            Cancellation);
        using var json = await browser.SendAsync(
            CollectionImportRequests.JsonRequest(browser, route, JsonSerializer.Serialize(new { sourceText = "a", previewFingerprint = Fingerprint })),
            Cancellation);

        await AssertProblemAsync(multipart, HttpStatusCode.NotFound, FallbackNotFoundType);
        await AssertProblemAsync(json, HttpStatusCode.NotFound, FallbackNotFoundType);
        Assert.Equal(0, host.Probe.Calls);
    }

    /// <summary>
    /// The format is matched during routing, before authorization, so an unregistered id is an
    /// unknown path for a signed-in owner and for an anonymous caller with no request protection
    /// token alike, and no collection service is called.
    /// </summary>
    [Theory]
    [InlineData("/app-api/collection/import/zip/preview")]
    [InlineData("/app-api/collection/import/zip/apply")]
    [InlineData("/app-api/collection/import/ManaBox-CSV/preview")]
    [InlineData("/app-api/collection/import/Grimoire-Backup/apply")]
    public async Task AnUnregisteredFormatAnswersTheFallbacksNotFound(string route)
    {
        using var host = CollectionTransportTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, Cancellation);

        using var signedIn = await browser.SendAsync(
            CollectionImportRequests.Multipart(browser, route, [SmallFile], ("mode", "add"), ("previewFingerprint", Fingerprint)),
            Cancellation);
        using var anonymous = await client.SendAsync(
            CollectionImportRequests.Multipart(null, route, [SmallFile], ("mode", "add"), ("previewFingerprint", Fingerprint)),
            Cancellation);

        await AssertProblemAsync(signedIn, HttpStatusCode.NotFound, FallbackNotFoundType);
        await AssertProblemAsync(anonymous, HttpStatusCode.NotFound, FallbackNotFoundType);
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

    /// <summary>Both routes hold a ManaBox CSV body to 2,162,688 bytes, the apply's included.</summary>
    [Theory]
    [MemberData(nameof(Routes))]
    public async Task ABodyOverTheFormatsLimitIsTooLarge(string route)
    {
        using var host = CollectionTransportTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, Cancellation);

        using var response = await browser.SendAsync(
            CollectionImportRequests.Multipart(browser, route, [new byte[2_162_688]], ("mode", "add"), ("previewFingerprint", Fingerprint)),
            Cancellation);

        await AssertProblemAsync(response, HttpStatusCode.RequestEntityTooLarge, "urn:grimoire:problem:payload-too-large");
    }

    /// <summary>
    /// When request protection has already read the form (the token sent as a form field) from a
    /// chunked body that declares no length, the whole form, every field as well as the file, is
    /// still held to the format's limit: a file within it plus a field that takes the form over
    /// it answers <c>413</c>.
    /// </summary>
    [Theory]
    [MemberData(nameof(Routes))]
    public async Task AChunkedFormReadFirstIsHeldToTheFormatsLimit(string route)
    {
        using var host = CollectionTransportTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, Cancellation);
        using var request = CollectionImportRequests.TokenInForm(
            CollectionImportRequests.Multipart(
                browser,
                route,
                [new byte[2_000_000]],
                ("mode", "add"),
                ("previewFingerprint", Fingerprint),
                ("padding", new string('x', 200_000))),
            browser);
        var bytes = await request.Content!.ReadAsByteArrayAsync(Cancellation);
        request.Content = new DeckRequests.ChunkedContent(bytes, request.Content.Headers.ContentType!.ToString());

        using var response = await browser.SendAsync(request, Cancellation);

        await AssertProblemAsync(response, HttpStatusCode.RequestEntityTooLarge, "urn:grimoire:problem:payload-too-large");
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task ARequestNeedsExactlyOneFilePart(string route)
    {
        using var host = CollectionTransportTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, Cancellation);

        using var none = await browser.SendAsync(
            CollectionImportRequests.Multipart(browser, route, [], ("mode", "add"), ("previewFingerprint", Fingerprint)),
            Cancellation);
        using var two = await browser.SendAsync(
            CollectionImportRequests.Multipart(browser, route, [SmallFile, SmallFile], ("mode", "add"), ("previewFingerprint", Fingerprint)),
            Cancellation);

        Assert.Equal(["Choose a ManaBox CSV export file."], await ErrorsAsync(none, "file"));
        Assert.Equal(["Upload one file at a time."], await ErrorsAsync(two, "file"));
    }

    [Theory]
    [MemberData(nameof(ModeCases))]
    public async Task TheModeMustBeOneOfTheFormatsModes(string route, string[] modes, string message)
    {
        using var host = CollectionTransportTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, Cancellation);

        using var response = await browser.SendAsync(
            CollectionImportRequests.Multipart(
                browser,
                route,
                [SmallFile],
                [.. modes.Select(static mode => ("mode", mode)), ("previewFingerprint", Fingerprint)]),
            Cancellation);

        Assert.Equal([message], await ErrorsAsync(response, "mode"));
    }

    public static TheoryData<string, string[], string> ModeCases()
    {
        var cases = new TheoryData<string, string[], string>();
        foreach (var route in new[] { CollectionImportRequests.Preview, CollectionImportRequests.Apply })
        {
            cases.Add(route, [], "can't be blank");
            cases.Add(route, [" "], "can't be blank");
            cases.Add(route, ["merge"], "is invalid");
            cases.Add(route, ["Add"], "is invalid");
            cases.Add(route, ["add", "add"], "is invalid");
        }

        return cases;
    }

    [Theory]
    [InlineData(null, "can't be blank")]
    [InlineData("", "can't be blank")]
    [InlineData("   ", "can't be blank")]
    [InlineData("0000000000000000000000000000000000000000000000000000000000000000a", "is invalid")]
    [InlineData("000000000000000000000000000000000000000000000000000000000000000", "is invalid")]
    [InlineData("ABCDEF0000000000000000000000000000000000000000000000000000000000", "is invalid")]
    [InlineData("g000000000000000000000000000000000000000000000000000000000000000", "is invalid")]
    public async Task AnApplyNeedsAPreviewFingerprintOf64LowercaseHexCharacters(string? fingerprint, string message)
    {
        using var host = CollectionTransportTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, Cancellation);

        using var response = await browser.SendAsync(
            CollectionImportRequests.Multipart(
                browser,
                CollectionImportRequests.Apply,
                [SmallFile],
                [("mode", "add"), .. fingerprint is null ? Array.Empty<(string, string)>() : [("previewFingerprint", fingerprint)]]),
            Cancellation);

        Assert.Equal([message], await ErrorsAsync(response, "previewFingerprint"));
    }

    /// <summary>
    /// <c>noAccountIds</c> is a <c>grimoire-backup</c> part only: any <c>noAccountIds</c> part on
    /// a ManaBox CSV request answers <c>400</c> keyed by it with "is invalid", whether the route
    /// reads the body itself or the form request protection already read.
    /// </summary>
    [Theory]
    [MemberData(nameof(NoAccountIdsCases))]
    public async Task AnyNoAccountIdsPartIsInvalid(string route, string value, bool tokenInForm)
    {
        using var host = CollectionTransportTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, Cancellation);
        var request = route == CollectionImportRequests.Preview
            ? CollectionImportRequests.PreviewRequest(browser, SmallFile, value)
            : CollectionImportRequests.ApplyRequest(browser, SmallFile, Fingerprint, value);

        using var response = await browser.SendAsync(tokenInForm ? CollectionImportRequests.TokenInForm(request, browser) : request, Cancellation);

        var body = await AssertProblemAsync(response, HttpStatusCode.BadRequest, "urn:grimoire:problem:validation");
        Assert.Equal(["noAccountIds"], body.GetProperty("errors").EnumerateObject().Select(static member => member.Name));
        Assert.Equal(["is invalid"], Errors(body, "noAccountIds"));
    }

    public static TheoryData<string, string, bool> NoAccountIdsCases()
    {
        var cases = new TheoryData<string, string, bool>();
        foreach (var route in new[] { CollectionImportRequests.Preview, CollectionImportRequests.Apply })
        {
            foreach (var tokenInForm in new[] { false, true })
            {
                cases.Add(route, "use", tokenInForm);
                cases.Add(route, "new", tokenInForm);
                cases.Add(route, "", tokenInForm);
            }
        }

        return cases;
    }

    /// <summary>Every member's error is collected together under one title.</summary>
    [Fact]
    public async Task TheMembersErrorsAreCollectedTogether()
    {
        using var host = CollectionTransportTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, Cancellation);

        using var response = await browser.SendAsync(
            CollectionImportRequests.Multipart(browser, CollectionImportRequests.Apply, [], ("mode", "merge")),
            Cancellation);

        var body = await AssertProblemAsync(response, HttpStatusCode.BadRequest, "urn:grimoire:problem:validation");
        Assert.Equal("The collection import request is invalid.", body.GetProperty("title").GetString());
        var errors = body.GetProperty("errors");
        Assert.Equal(["file", "mode", "previewFingerprint"], errors.EnumerateObject().Select(static member => member.Name).Order(StringComparer.Ordinal));
        Assert.Equal("Choose a ManaBox CSV export file.", errors.GetProperty("file")[0].GetString());
        Assert.Equal("is invalid", errors.GetProperty("mode")[0].GetString());
        Assert.Equal("can't be blank", errors.GetProperty("previewFingerprint")[0].GetString());
    }

    /// <summary>Today's JSON apply body has no file part, so it fails on every member.</summary>
    [Fact]
    public async Task AJsonApplyIsAValidationProblemKeyedByFile()
    {
        using var host = CollectionTransportTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, Cancellation);

        using var response = await browser.SendAsync(
            CollectionImportRequests.JsonRequest(
                browser,
                CollectionImportRequests.Apply,
                JsonSerializer.Serialize(new { sourceText = "Name,Set code\n", previewFingerprint = Fingerprint })),
            Cancellation);

        var errors = (await AssertProblemAsync(response, HttpStatusCode.BadRequest, "urn:grimoire:problem:validation")).GetProperty("errors");
        Assert.Equal("Choose a ManaBox CSV export file.", errors.GetProperty("file")[0].GetString());
        Assert.Equal("can't be blank", errors.GetProperty("mode")[0].GetString());
        Assert.Equal("can't be blank", errors.GetProperty("previewFingerprint")[0].GetString());
    }

    private static HttpRequestMessage Request(string route, AccountBrowser? browser) =>
        route == CollectionImportRequests.Preview
            ? CollectionImportRequests.PreviewRequest(browser, SmallFile)
            : CollectionImportRequests.ApplyRequest(browser, SmallFile, Fingerprint);

    private static async Task<string[]> ErrorsAsync(HttpResponseMessage response, string field) =>
        Errors(await AssertProblemAsync(response, HttpStatusCode.BadRequest, "urn:grimoire:problem:validation"), field);

    private static string[] Errors(JsonElement body, string field) =>
        [.. body.GetProperty("errors").GetProperty(field).EnumerateArray().Select(static message => message.GetString()!)];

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
