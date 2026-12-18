using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Features.Collection.Contracts;
using Grimoire.Server.Features.Collection.Internal.Portability;
using Grimoire.Server.Infrastructure.Diagnostics;
using Grimoire.Server.IntegrationTests.Accounts;
using Grimoire.Server.IntegrationTests.Catalog;
using Microsoft.Extensions.DependencyInjection;

namespace Grimoire.Server.IntegrationTests.Collection.Portability;

/// <summary>
/// The three export routes with no database (design, Routes, and Decisions 11 and 16): the
/// format, matched during routing before any authorization; the bearer scope or the session;
/// the collection gate before any byte; then the pipeline, here a recording double that writes
/// a fixed file through the real response. The bytes the real pipeline writes are proven over
/// PostgreSQL in <c>CollectionBackupExportPostgreSqlTests</c> and <c>ManaBoxCsvExportPostgreSqlTests</c>.
/// </summary>
public sealed class CollectionExportTransportTests
{
    private const string PublicExport = "/api/v1/collection/export/grimoire-backup";
    private const string BrowserExport = "/app-api/collection/export/grimoire-backup";
    private const string BrowserSummary = "/app-api/collection/export/grimoire-backup/summary";
    private const string BackupMediaType = "application/vnd.grimoire.collection-backup+json";
    private const string PublicManaBoxExport = "/api/v1/collection/export/manabox-csv";
    private const string BrowserManaBoxExport = "/app-api/collection/export/manabox-csv";
    private const string BrowserManaBoxSummary = "/app-api/collection/export/manabox-csv/summary";
    private const string FallbackNotFoundType = "https://www.rfc-editor.org/rfc/rfc9110#section-15.5.5";
    private const string UnavailableDetail = "The collection is unavailable. Run the migrate step.";

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public static TheoryData<string> BrowserRoutes => [BrowserExport, BrowserSummary];

    /// <summary>
    /// Both export routes answer <c>200</c> with the format's media type, an attachment named
    /// for the export date, <c>no-store</c>, no <c>ETag</c>, and the same bytes, each for its
    /// own caller. The bearer route answering at all shows it outranks the <c>/api/v1/{**path}</c>
    /// fallback.
    /// </summary>
    [Fact]
    public async Task BothExportRoutesAnswerTheSameFileWithTheFormatsHeaders()
    {
        using var host = CollectionTransportTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, Cancellation);

        using var bearer = await GetAsync(client, PublicExport, TestBearerHandler.Token(ApiScopes.CardsRead));
        using var session = await browser.SendAsync(new HttpRequestMessage(HttpMethod.Get, BrowserExport), Cancellation);

        foreach (var response in new[] { bearer, session })
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(BackupMediaType, response.Content.Headers.ContentType?.ToString());
            Assert.Equal(
                "attachment; filename=\"grimoire-2026-12-08.grimoirebackup\"",
                Assert.Single(response.Content.Headers.GetValues("Content-Disposition")));
            Assert.Equal("no-store", Assert.Single(response.Headers.GetValues("Cache-Control")));
            Assert.Null(response.Headers.ETag);
            Assert.Equal(RecordingCollectionExportPipeline.File, await response.Content.ReadAsByteArrayAsync(Cancellation));
        }

        Assert.Equal(
            [
                ("grimoire-backup", TestBearerHandler.UserId, "api_v1"),
                ("grimoire-backup", CollectionTransportTestHost.SessionUserId, "app_api")
            ],
            host.Exports.Exports);
        Assert.Equal(2, host.Probe.Calls);
    }

    /// <summary>
    /// Both <c>manabox-csv</c> export routes answer <c>200</c> with the format's media type, an
    /// attachment named <c>grimoire-manabox-YYYY-MM-DD.csv</c>, <c>no-store</c>, no <c>ETag</c>,
    /// and the same bytes, each through the one pipeline for its own caller.
    /// </summary>
    [Fact]
    public async Task BothManaBoxCsvExportRoutesAnswerTheSameFileWithTheFormatsHeaders()
    {
        using var host = CollectionTransportTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, Cancellation);

        using var bearer = await GetAsync(client, PublicManaBoxExport, TestBearerHandler.Token(ApiScopes.CardsRead));
        using var session = await browser.SendAsync(new HttpRequestMessage(HttpMethod.Get, BrowserManaBoxExport), Cancellation);

        foreach (var response in new[] { bearer, session })
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("text/csv; charset=utf-8", response.Content.Headers.ContentType?.ToString());
            Assert.Equal(
                "attachment; filename=\"grimoire-manabox-2026-12-08.csv\"",
                Assert.Single(response.Content.Headers.GetValues("Content-Disposition")));
            Assert.Equal("no-store", Assert.Single(response.Headers.GetValues("Cache-Control")));
            Assert.Null(response.Headers.ETag);
            Assert.Equal(RecordingCollectionExportPipeline.File, await response.Content.ReadAsByteArrayAsync(Cancellation));
        }

        Assert.Equal(
            [
                ("manabox-csv", TestBearerHandler.UserId, DiagnosticEvents.CollectionPublicTransport),
                ("manabox-csv", CollectionTransportTestHost.SessionUserId, DiagnosticEvents.CollectionBrowserTransport)
            ],
            host.Exports.Exports);
        Assert.Equal(2, host.Probe.Calls);
    }

    /// <summary>
    /// The <c>manabox-csv</c> summary answers the pipeline's counts with the left-out reasons it
    /// lists, in that order; the provider lists only reasons with a copy, in the format's reason
    /// order (proven over PostgreSQL in <c>ManaBoxCsvExportPostgreSqlTests</c>).
    /// </summary>
    [Fact]
    public async Task TheManaBoxCsvSummaryListsItsLeftOutReasonsInOrder()
    {
        using var host = CollectionTransportTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, Cancellation);
        host.Exports.Summary = new CollectionExportSummary(
            120,
            100,
            [new CollectionExportLeftOut("not_magic", 12), new CollectionExportLeftOut("no_print", 8)]);

        using var response = await browser.SendAsync(new HttpRequestMessage(HttpMethod.Get, BrowserManaBoxSummary), Cancellation);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(
            "{\"format\":\"manabox-csv\",\"copies\":120,\"copiesIncluded\":100," +
            "\"leftOut\":[{\"reason\":\"not_magic\",\"copies\":12},{\"reason\":\"no_print\",\"copies\":8}]}",
            await response.Content.ReadAsStringAsync(Cancellation));
        Assert.Equal([("manabox-csv", CollectionTransportTestHost.SessionUserId)], host.Exports.Summaries);
    }

    /// <summary>
    /// Both export routes call the host's one registered pipeline, once each, with the
    /// <c>public</c> and <c>browser</c> transport tokens, so a bearer export counts as running
    /// exactly as a browser one does (design, Decision 21; the timing is proven for both tokens
    /// in <c>CollectionExportActivityPostgreSqlTests</c>).
    /// </summary>
    [Fact]
    public async Task BothExportRoutesReachTheOneRegisteredPipeline()
    {
        using var host = CollectionTransportTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, Cancellation);
        Assert.Same(host.Exports, host.Factory.Services.GetRequiredService<ICollectionExportPipeline>());

        using (var bearer = await GetAsync(client, PublicExport, TestBearerHandler.Token(ApiScopes.CardsRead)))
        {
            Assert.Equal(HttpStatusCode.OK, bearer.StatusCode);
        }

        Assert.Equal([("grimoire-backup", TestBearerHandler.UserId, DiagnosticEvents.CollectionPublicTransport)], host.Exports.Exports);

        using (var session = await browser.SendAsync(new HttpRequestMessage(HttpMethod.Get, BrowserExport), Cancellation))
        {
            Assert.Equal(HttpStatusCode.OK, session.StatusCode);
        }

        Assert.Equal(
            [
                ("grimoire-backup", TestBearerHandler.UserId, DiagnosticEvents.CollectionPublicTransport),
                ("grimoire-backup", CollectionTransportTestHost.SessionUserId, DiagnosticEvents.CollectionBrowserTransport)
            ],
            host.Exports.Exports);
    }

    [Fact]
    public async Task TheBearerRouteNeedsATokenWithCardsRead()
    {
        using var host = CollectionTransportTestHost.Create();
        using var client = host.CreateClient();

        using (var anonymous = await GetAsync(client, PublicExport, token: null))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
            Assert.Equal(PublicApiFailures.InvalidTokenChallenge, Assert.Single(anonymous.Headers.GetValues("WWW-Authenticate")));
            Assert.Equal(PublicApiFailures.InvalidTokenDetail, (await EnvelopeAsync(anonymous)).GetProperty("detail").GetString());
        }

        using (var writeOnly = await GetAsync(client, PublicExport, TestBearerHandler.Token(ApiScopes.CardsWrite)))
        {
            Assert.Equal(HttpStatusCode.Forbidden, writeOnly.StatusCode);
            Assert.Equal(PublicApiFailures.InsufficientScopeChallenge, Assert.Single(writeOnly.Headers.GetValues("WWW-Authenticate")));
            var errors = await EnvelopeAsync(writeOnly);
            Assert.Equal(PublicApiFailures.InsufficientScopeDetail, errors.GetProperty("detail").GetString());
            Assert.Equal([ApiScopes.CardsRead], errors.GetProperty("required_scopes").EnumerateArray().Select(static scope => scope.GetString()));
        }

        // A signed-in browser's session cookie does not authenticate /api/v1.
        using (var cookie = await GetAsync(client, PublicExport, token: null, cookie: $"{AccountTestHosts.SessionCookie}={host.SessionCookie}"))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, cookie.StatusCode);
            Assert.Equal(PublicApiFailures.InvalidTokenDetail, (await EnvelopeAsync(cookie)).GetProperty("detail").GetString());
        }

        Assert.Equal(0, host.Probe.Calls);
        Assert.Equal(0, host.Exports.Calls);
    }

    [Theory]
    [MemberData(nameof(BrowserRoutes))]
    public async Task TheBrowserRoutesNeedASession(string route)
    {
        using var host = CollectionTransportTestHost.Create();
        using var client = host.CreateClient();

        using var anonymous = await GetAsync(client, route, token: null);
        using var bearer = await GetAsync(client, route, TestBearerHandler.Token(ApiScopes.CardsRead, ApiScopes.CardsWrite));

        await AssertProblemAsync(anonymous, HttpStatusCode.Unauthorized, "urn:grimoire:problem:unauthenticated");
        await AssertProblemAsync(bearer, HttpStatusCode.Unauthorized, "urn:grimoire:problem:unauthenticated");
        Assert.Equal(0, host.Probe.Calls);
        Assert.Equal(0, host.Exports.Calls);
    }

    /// <summary>While the gate fails, each route answers its transport's <c>503</c>, and no file header or byte is sent.</summary>
    [Fact]
    public async Task AnUnavailableCollectionAnswers503BeforeAnyByte()
    {
        using var host = CollectionTransportTestHost.Create(CollectionState.Absent);
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, Cancellation);

        using (var bearer = await GetAsync(client, PublicExport, TestBearerHandler.Token(ApiScopes.CardsRead)))
        {
            Assert.Equal(HttpStatusCode.ServiceUnavailable, bearer.StatusCode);
            Assert.Equal("application/json", bearer.Content.Headers.ContentType?.MediaType);
            Assert.False(bearer.Content.Headers.Contains("Content-Disposition"));
            Assert.Equal(UnavailableDetail, (await EnvelopeAsync(bearer)).GetProperty("detail").GetString());
        }

        foreach (var route in new[] { BrowserExport, BrowserSummary })
        {
            using var response = await browser.SendAsync(new HttpRequestMessage(HttpMethod.Get, route), Cancellation);
            Assert.False(response.Content.Headers.Contains("Content-Disposition"));
            var problem = await AssertProblemAsync(response, HttpStatusCode.ServiceUnavailable, "urn:grimoire:problem:collection-unavailable");
            Assert.Equal("absent", problem.GetProperty("collectionState").GetString());
        }

        Assert.Equal(3, host.Probe.Calls);
        Assert.Equal(0, host.Exports.Calls);
    }

    /// <summary>The backup summary includes every copy and lists no reason.</summary>
    [Fact]
    public async Task TheBackupSummaryIncludesEveryCopy()
    {
        using var host = CollectionTransportTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, Cancellation);

        using var response = await browser.SendAsync(new HttpRequestMessage(HttpMethod.Get, BrowserSummary), Cancellation);
        var text = await response.Content.ReadAsStringAsync(Cancellation);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("{\"format\":\"grimoire-backup\",\"copies\":3,\"copiesIncluded\":3,\"leftOut\":[]}", text);
        Assert.Equal([("grimoire-backup", CollectionTransportTestHost.SessionUserId)], host.Exports.Summaries);
    }

    /// <summary>
    /// The format is matched during routing, before authorization: an unregistered id (ids
    /// match ordinally, so a registered id in another case is one) is an unknown path with a
    /// valid token or session and anonymously alike, and nothing reaches the gate or the
    /// pipeline.
    /// </summary>
    [Theory]
    [InlineData("/api/v1/collection/export/zip")]
    [InlineData("/api/v1/collection/export/ManaBox-CSV")]
    [InlineData("/api/v1/collection/export/GRIMOIRE-BACKUP")]
    public async Task AnUnregisteredPublicExportFormatIsTheFallbacksNotFound(string route)
    {
        using var host = CollectionTransportTestHost.Create();
        using var client = host.CreateClient();

        using var withToken = await GetAsync(client, route, TestBearerHandler.Token(ApiScopes.CardsRead));
        using var anonymous = await GetAsync(client, route, token: null);

        await AssertNotFoundEnvelopeAsync(withToken);
        await AssertNotFoundEnvelopeAsync(anonymous);
        Assert.Equal(0, host.Probe.Calls);
        Assert.Equal(0, host.Exports.Calls);
    }

    [Theory]
    [InlineData("/app-api/collection/export/zip")]
    [InlineData("/app-api/collection/export/zip/summary")]
    [InlineData("/app-api/collection/export/MANABOX-CSV")]
    public async Task AnUnregisteredBrowserExportFormatIsTheFallbacksNotFound(string route)
    {
        using var host = CollectionTransportTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, Cancellation);

        using var signedIn = await browser.SendAsync(new HttpRequestMessage(HttpMethod.Get, route), Cancellation);
        using var anonymous = await GetAsync(client, route, token: null);

        await AssertProblemAsync(signedIn, HttpStatusCode.NotFound, FallbackNotFoundType);
        await AssertProblemAsync(anonymous, HttpStatusCode.NotFound, FallbackNotFoundType);
        Assert.Equal(0, host.Probe.Calls);
        Assert.Equal(0, host.Exports.Calls);
    }

    /// <summary>No bearer route imports a backup: the path is an unknown public path.</summary>
    [Fact]
    public async Task NoPublicRouteImportsABackup()
    {
        using var host = CollectionTransportTestHost.Create();
        using var client = host.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/collection/import/grimoire-backup/preview")
        {
            Content = new ByteArrayContent(RecordingCollectionExportPipeline.File)
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", TestBearerHandler.Token(ApiScopes.CardsRead, ApiScopes.CardsWrite));

        using var response = await client.SendAsync(request, Cancellation);

        await AssertNotFoundEnvelopeAsync(response);
        Assert.Equal(0, host.Probe.Calls);
    }

    private static async Task<HttpResponseMessage> GetAsync(HttpClient client, string route, string? token, string? cookie = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, route);
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        if (cookie is not null)
        {
            request.Headers.Add("Cookie", cookie);
        }

        return await client.SendAsync(request, Cancellation);
    }

    private static async Task<JsonElement> EnvelopeAsync(HttpResponseMessage response)
    {
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        return JsonElement.Parse(await response.Content.ReadAsStringAsync(Cancellation)).GetProperty("errors");
    }

    private static async Task AssertNotFoundEnvelopeAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("{\"errors\":{\"detail\":\"Not Found\"}}", await response.Content.ReadAsStringAsync(Cancellation));
    }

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
