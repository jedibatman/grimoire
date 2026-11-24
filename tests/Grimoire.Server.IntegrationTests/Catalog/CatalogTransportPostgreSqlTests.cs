using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.IntegrationTests.Persistence;

namespace Grimoire.Server.IntegrationTests.Catalog;

/// <summary>
/// modern-dotnet-platform <c>Serve the same result to both transports</c>: the real
/// <c>CatalogReadService</c> over the v2 fixture behind both transports, with readiness
/// available and the production display-locale rule. A signed-in browser and a bearer
/// client with <c>catalog:read</c>, sending the same <c>Accept-Language</c> and holding the
/// same saved locale, receive byte-equal bodies for every catalog read.
/// </summary>
[Collection(CatalogReadPostgreSqlTestGroup.Name)]
public sealed class CatalogTransportPostgreSqlTests(PostgreSqlFixture fixture)
{
    private const string LightningBolt = "4457ed35-7c10-48c8-9776-456485fdf070";
    private const string TamiyosJournal = "20591a83-7138-4876-b088-035bd3788be3";
    private const string TamiyoSoi265 = "b474378c-5fa8-418f-8d76-23e78003ed18";

    public static TheoryData<string> Operations() =>
    [
        "cards",
        "cards?q=lightning%20bolt",
        "cards?sets[]=SOI&rarities[]=rare&page=1",
        $"cards/{LightningBolt}",
        $"cards/{TamiyosJournal}/prints",
        $"prints/{TamiyoSoi265}"
    ];

    [Theory]
    [MemberData(nameof(Operations))]
    public async Task BothTransportsServeTheSameRepresentationFromTheRealReadService(string suffix)
    {
        await using var reads = await CatalogReadTestHost.CreateAsync(fixture);
        using var host = CatalogTransportTestHost.Create(
            signedIn: true,
            productLocaleRule: true,
            readService: reads.Service,
            bearerLocale: "en-US");
        using var client = host.CreateClient();

        using var browserRequest = new HttpRequestMessage(HttpMethod.Get, $"/app-api/catalog/mtg/{suffix}");
        browserRequest.Headers.AcceptLanguage.ParseAdd("en-GB");
        using var browser = await client.SendAsync(browserRequest, TestContext.Current.CancellationToken);
        var browserText = await browser.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        var browserLocale = host.Locales.LastInput;

        using var bearerRequest = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/catalog/mtg/{suffix}");
        bearerRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", TestBearerHandler.Token(ApiScopes.CatalogRead));
        bearerRequest.Headers.AcceptLanguage.ParseAdd("en-GB");

        // The session cookie is injected only when no Cookie header is present; an
        // unrelated one keeps the bearer request cookie-free.
        bearerRequest.Headers.TryAddWithoutValidation("Cookie", "unrelated=1");
        using var bearer = await client.SendAsync(bearerRequest, TestContext.Current.CancellationToken);
        var bearerText = await bearer.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        var bearerLocale = host.Locales.LastInput;

        Assert.Equal(HttpStatusCode.OK, browser.StatusCode);
        Assert.Equal(HttpStatusCode.OK, bearer.StatusCode);

        // Both callers saved en-US and sent the same header, so the saved locale decides.
        Assert.Equal<(string?, string?)?>(("en-US", "en-GB"), browserLocale);
        Assert.Equal(browserLocale, bearerLocale);

        // The read really came from the fixture, not an empty answer.
        using var body = JsonDocument.Parse(bearerText);
        var data = body.RootElement.GetProperty("data");
        Assert.True(
            data.ValueKind == JsonValueKind.Object || data.GetArrayLength() > 0,
            $"The {suffix} read returned no data.");

        // Same wrapper ({"data"}, plus "meta" for search) on both transports, byte for byte.
        Assert.Equal(browserText, bearerText);
    }

    /// <summary>
    /// modern-dotnet-platform <c>Read the catalog without writing</c>: every catalog read
    /// operation on both transports, through the real read service with statement capture,
    /// sends only reads, and no catalog, audit, or job row changes.
    /// </summary>
    [Fact]
    public async Task EveryReadOperationOnBothTransportsSendsOnlyReadsAndChangesNoRow()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var reads = await CatalogReadTestHost.CreateAsync(fixture);
        using var host = CatalogTransportTestHost.Create(
            signedIn: true,
            productLocaleRule: true,
            readService: reads.Service,
            bearerLocale: "en-US");
        using var client = host.CreateClient();
        var catalogBefore = await fixture.CaptureCatalogRowDigestAsync(cancellationToken);
        var jobsBefore = await JobsDigestAsync(cancellationToken);
        reads.Statements.Clear();

        string[] browserOnly = ["filter-options"];
        string[] searches = ["cards?q=%25", "cards?colors[]=C&colors[]=R", "cards?colors[]=U&colors[]=R&types[]=creature&q=niv", "cards?page=2"];
        var browserCount = 0;
        foreach (var suffix in Operations().Select(static row => row.Data).Concat(searches).Concat(browserOnly))
        {
            using var browser = await client.GetAsync($"/app-api/catalog/mtg/{suffix}", cancellationToken);
            Assert.True(browser.StatusCode == HttpStatusCode.OK, $"/app-api {suffix}: {browser.StatusCode}");
            browserCount++;
            if (browserOnly.Contains(suffix))
            {
                continue;
            }

            using var bearerRequest = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/catalog/mtg/{suffix}");
            bearerRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", TestBearerHandler.Token(ApiScopes.CatalogRead));
            bearerRequest.Headers.TryAddWithoutValidation("Cookie", "unrelated=1");
            using var bearer = await client.SendAsync(bearerRequest, cancellationToken);
            Assert.True(bearer.StatusCode == HttpStatusCode.OK, $"/api/v1 {suffix}: {bearer.StatusCode}");
        }

        Assert.Equal(Operations().Count + searches.Length + browserOnly.Length, browserCount);
        var statements = reads.Statements.All;
        Assert.NotEmpty(statements);
        Assert.All(statements, static statement =>
        {
            Assert.True(ReadOnlyCommandPolicy.IsRead(statement), statement);
            Assert.StartsWith("SELECT", statement.TrimStart(), StringComparison.Ordinal);
        });
        Assert.Equal(catalogBefore, await fixture.CaptureCatalogRowDigestAsync(cancellationToken));
        Assert.Equal(jobsBefore, await JobsDigestAsync(cancellationToken));
    }

    /// <summary>
    /// catalog-management "Catalog Data Date" on the wire: the stored source time has no
    /// time zone, so both transports must send it as a UTC instant with its offset.
    /// </summary>
    [Fact]
    public async Task BothTransportsSendTheCatalogDataDateAsAUtcInstant()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var latestCompleted = Guid.Parse("10000000-0000-0000-0000-000000000002");
        await using var reads = await CatalogReadTestHost.CreateAsync(fixture);
        using var host = CatalogTransportTestHost.Create(
            signedIn: true,
            productLocaleRule: true,
            readService: reads.Service,
            bearerLocale: "en-US");
        using var client = host.CreateClient();
        try
        {
            await fixture.SetImportSourceUpdatedAtAsync(latestCompleted, new DateTime(2026, 6, 14, 23, 30, 0), cancellationToken);

            using var browser = await client.GetAsync($"/app-api/catalog/mtg/cards/{LightningBolt}", cancellationToken);
            using var bearerRequest = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/catalog/mtg/cards/{LightningBolt}");
            bearerRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", TestBearerHandler.Token(ApiScopes.CatalogRead));
            bearerRequest.Headers.TryAddWithoutValidation("Cookie", "unrelated=1");
            using var bearer = await client.SendAsync(bearerRequest, cancellationToken);

            foreach (var response in new[] { browser, bearer })
            {
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
                var data = body.RootElement.GetProperty("data");
                Assert.Equal("2026-06-14T23:30:00+00:00", data.GetProperty("catalog_data_as_of").GetString());
                Assert.Equal("Jun 14, 2026", data.GetProperty("catalog_data_as_of_display").GetString());
            }
        }
        finally
        {
            await fixture.SetImportSourceUpdatedAtAsync(latestCompleted, null, CancellationToken.None);
        }
    }

    private Task<string> JobsDigestAsync(CancellationToken cancellationToken) =>
        fixture.ScalarAdminAsync<string>(
            "SELECT count(*) || ':' || pg_catalog.md5(COALESCE(pg_catalog.string_agg(j::text, '|' ORDER BY j.id), '')) FROM grimoire_operations.jobs AS j",
            cancellationToken);
}
