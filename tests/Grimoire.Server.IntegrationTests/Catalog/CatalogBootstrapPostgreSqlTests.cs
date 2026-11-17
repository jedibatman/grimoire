using System.Net;
using System.Text.Json;
using Grimoire.Server.Features.Accounts.Internal.Mail;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.IntegrationTests.Accounts;
using Grimoire.Server.IntegrationTests.Diagnostics;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Grimoire.Server.IntegrationTests.Catalog;

/// <summary>
/// End-to-end bootstrap catalog behavior through the real composition root against
/// the disposable PostgreSQL fixture's legacy catalog.
/// </summary>
[Collection(PersistencePostgreSqlTestGroup.Name)]
public sealed class CatalogBootstrapPostgreSqlTests(PostgreSqlFixture fixture)
{
    private const string ListPath = "/app-api/bootstrap/catalog/cards";
    private const string AlphaId = "20000000-0000-0000-0000-000000000001";
    private const string AlphaAlternateId = "20000000-0000-0000-0000-000000000002";
    private const string AlphaPrintId = "30000000-0000-0000-0000-000000000001";
    private const string FireIceId = "ae92942b-919c-4ea9-b693-85fcef765d5a";
    private const string FireIceFeaturedPrintId = "18303862-4726-4136-814f-157aa7006579";
    private const string CrossSourceId = "50000000-0000-0000-0000-000000000001";

    // mtg/scryfall concepts in tests/Fixtures/catalog/legacy-catalog.v2.sql: five pages.
    private const int MtgScryfallCardCount = 86;

    private readonly CapturingAccountMailer _mailer = new();
    private readonly SessionCookieHolder _session = new();

    [Fact]
    public async Task VerifiedCatalogServesBoundedDeterministicResultsWithoutChangingLegacyRows()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacySchemaVariant.Ready, cancellationToken);
        var legacyBefore = await fixture.CaptureLegacyInvariantSnapshotAsync(cancellationToken);
        await PrepareTargetAsync(fixture.LegacyReaderBaseConnectionString, inspect: true, cancellationToken);
        using var factory = CreateFactory(fixture.LegacyReaderBaseConnectionString);
        using var client = factory.CreateClient();

        // Anonymous: the AuthenticatedUser policy answers 401 Problem Details.
        using (var anonymous = await client.GetAsync(ListPath, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
            using var problem = JsonDocument.Parse(await anonymous.Content.ReadAsStringAsync(cancellationToken));
            Assert.Equal("urn:grimoire:problem:unauthenticated", problem.RootElement.GetProperty("type").GetString());
        }

        await SignInAsync(factory, cancellationToken);

        var firstBody = await GetOkBodyAsync(client, ListPath);
        var repeatedBody = await GetOkBodyAsync(client, $"{ListPath}?page=1");
        Assert.Equal(firstBody, repeatedBody);

        using var first = JsonDocument.Parse(firstBody);
        using var second = JsonDocument.Parse(await GetOkBodyAsync(client, $"{ListPath}?page=2"));
        using var last = JsonDocument.Parse(await GetOkBodyAsync(client, $"{ListPath}?page=5"));
        using var beyond = JsonDocument.Parse(await GetOkBodyAsync(client, $"{ListPath}?page=6"));
        AssertMeta(first, page: 1, hasMore: true, query: null);
        AssertMeta(second, page: 2, hasMore: true, query: null);
        AssertMeta(last, page: 5, hasMore: false, query: null);
        AssertMeta(beyond, page: 6, hasMore: false, query: null);

        var firstIds = Ids(first);
        var secondIds = Ids(second);
        var lastIds = Ids(last);
        Assert.Equal(20, firstIds.Length);
        Assert.Equal(20, secondIds.Length);
        Assert.Equal(MtgScryfallCardCount - 80, lastIds.Length);
        Assert.Empty(Ids(beyond));
        Assert.Empty(firstIds.Intersect(secondIds));
        Assert.Empty(firstIds.Intersect(lastIds));
        Assert.DoesNotContain(CrossSourceId, firstIds.Concat(secondIds).Concat(lastIds));
        Assert.Equal([AlphaId, AlphaAlternateId], firstIds.Where(static id => id is AlphaId or AlphaAlternateId));

        var alpha = Card(first, AlphaId);
        var alphaPrint = alpha.GetProperty("featuredPrint");
        Assert.Equal("Alpha Card", alpha.GetProperty("name").GetString());
        Assert.Equal(AlphaPrintId, alphaPrint.GetProperty("id").GetString());
        Assert.Equal("TST", alphaPrint.GetProperty("setCode").GetString());
        Assert.Equal("Test Set", alphaPrint.GetProperty("setName").GetString());
        Assert.Equal("1", alphaPrint.GetProperty("collectorNumber").GetString());
        Assert.Equal("2026-01-15", alphaPrint.GetProperty("releasedAt").GetString());
        Assert.Equal(
            $"https://cards.scryfall.io/normal/front/3/0/{AlphaPrintId}.jpg?1767225600",
            alphaPrint.GetProperty("imageUri").GetString());
        Assert.False(alphaPrint.TryGetProperty("scryfallUri", out _));

        using var ice = JsonDocument.Parse(
            await GetOkBodyAsync(client, $"{ListPath}?q=%20FIRE%20//%20ICE%20"));
        AssertMeta(ice, page: 1, hasMore: false, query: "FIRE // ICE");
        Assert.Equal([FireIceId], Ids(ice));
        Assert.Equal(
            ["Fire", "Ice"],
            Card(ice, FireIceId)
                .GetProperty("faceNames")
                .EnumerateArray()
                .Select(static name => name.GetString()!));

        using var percent = JsonDocument.Parse(await GetOkBodyAsync(client, $"{ListPath}?q=%25"));
        Assert.Equal(
            "Percent % Mage",
            Assert.Single(percent.RootElement.GetProperty("data").EnumerateArray())
                .GetProperty("name")
                .GetString());

        using var pagedFirst = JsonDocument.Parse(await GetOkBodyAsync(client, $"{ListPath}?q=paged"));
        using var pagedSecond = JsonDocument.Parse(
            await GetOkBodyAsync(client, $"{ListPath}?q=paged&page=2"));
        AssertMeta(pagedFirst, page: 1, hasMore: true, query: "paged");
        AssertMeta(pagedSecond, page: 2, hasMore: false, query: "paged");
        Assert.Equal(20, Ids(pagedFirst).Length);
        Assert.Equal(
            ["40000000-0000-0000-0000-000000000021", "40000000-0000-0000-0000-000000000022"],
            Ids(pagedSecond));

        using var crossSource = JsonDocument.Parse(
            await GetOkBodyAsync(client, $"{ListPath}?q=Cross%20Source%20Sentinel"));
        Assert.Empty(Ids(crossSource));

        // PostgreSQL text cannot hold NUL; the boundary rejects it before any query runs.
        foreach (var controlQuery in new[] { "%00", "fire%00ice" })
        {
            using var response = await client.GetAsync($"{ListPath}?q={controlQuery}", cancellationToken);
            using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.True(problem.RootElement.GetProperty("errors").TryGetProperty("q", out _));
        }

        using var alphaDetail = JsonDocument.Parse(await GetOkBodyAsync(client, $"{ListPath}/{AlphaId}"));
        Assert.Equal(AlphaId, alphaDetail.RootElement.GetProperty("id").GetString());
        Assert.Equal(
            "https://scryfall.com/card/tst/1/alpha-card",
            alphaDetail.RootElement.GetProperty("featuredPrint").GetProperty("scryfallUri").GetString());

        using var fireIceDetail = JsonDocument.Parse(await GetOkBodyAsync(client, $"{ListPath}/{FireIceId}"));
        Assert.Equal("Fire // Ice", fireIceDetail.RootElement.GetProperty("name").GetString());
        var fireIcePrint = fireIceDetail.RootElement.GetProperty("featuredPrint");
        Assert.Equal(FireIceFeaturedPrintId, fireIcePrint.GetProperty("id").GetString());
        Assert.Equal("Dominaria Remastered", fireIcePrint.GetProperty("setName").GetString());

        foreach (var missing in new[] { CrossSourceId, Guid.NewGuid().ToString() })
        {
            using var response = await client.GetAsync($"{ListPath}/{missing}", cancellationToken);
            using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Equal(
                "urn:grimoire:problem:catalog-card-not-found",
                problem.RootElement.GetProperty("type").GetString());
        }

        Assert.Equal(
            legacyBefore,
            await fixture.CaptureLegacyInvariantSnapshotAsync(cancellationToken));
    }

    [Theory]
    [InlineData(LegacySchemaVariant.Ready, false, false, "absent")]
    [InlineData(LegacySchemaVariant.Ready, true, false, "incompatible")]
    [InlineData(LegacySchemaVariant.TypeDrift, true, true, "incompatible")]
    [InlineData(LegacySchemaVariant.NotReady, true, true, "not_ready")]
    [InlineData(LegacySchemaVariant.MissingPrivilege, true, true, "incompatible")]
    public async Task UnavailableCatalogReturns503WithoutPayloadOrLegacyChanges(
        LegacySchemaVariant variant,
        bool connectLegacy,
        bool inspect,
        string expectedState)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(variant, cancellationToken);
        var legacyBefore = await fixture.CaptureLegacyInvariantSnapshotAsync(cancellationToken);
        var legacyConnection = connectLegacy ? fixture.LegacyReaderBaseConnectionString : null;
        await PrepareTargetAsync(legacyConnection, inspect, cancellationToken);
        using var factory = CreateFactory(legacyConnection);
        using var client = factory.CreateClient();
        await SignInAsync(factory, cancellationToken);

        foreach (var path in new[] { ListPath, $"{ListPath}?q=alpha&page=1", $"{ListPath}/{AlphaId}" })
        {
            using var response = await client.GetAsync(path, cancellationToken);
            var body = await response.Content.ReadAsStringAsync(cancellationToken);

            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
            Assert.DoesNotContain("Alpha Card", body, StringComparison.Ordinal);
            Assert.DoesNotContain(fixture.LegacyReaderBaseConnectionString, body, StringComparison.Ordinal);
            using var problem = JsonDocument.Parse(body);
            var root = problem.RootElement;
            Assert.Equal("urn:grimoire:problem:catalog-unavailable", root.GetProperty("type").GetString());
            Assert.Equal(expectedState, root.GetProperty("catalogState").GetString());
            Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("traceId").GetString()));
            Assert.False(root.TryGetProperty("data", out _));
        }

        Assert.Equal(
            legacyBefore,
            await fixture.CaptureLegacyInvariantSnapshotAsync(cancellationToken));
    }

    /// <summary>
    /// A verification recorded under an older manifest version no longer vouches for the
    /// connection: the bootstrap reader and the browser catalog transport both answer the
    /// catalog-unavailable <c>503</c>.
    /// </summary>
    [Fact]
    public async Task OutdatedVerificationManifestVersionReturns503OnBothReadPaths()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacySchemaVariant.Ready, cancellationToken);
        await PrepareTargetAsync(fixture.LegacyReaderBaseConnectionString, inspect: true, cancellationToken);
        await fixture.SetVerificationManifestVersionAsMigratorAsync("v1", cancellationToken);
        using var factory = CreateFactory(fixture.LegacyReaderBaseConnectionString);
        using var client = factory.CreateClient();
        await SignInAsync(factory, cancellationToken);

        foreach (var path in new[] { ListPath, $"{ListPath}/{AlphaId}", "/app-api/catalog/mtg/cards" })
        {
            using var response = await client.GetAsync(path, cancellationToken);
            var body = await response.Content.ReadAsStringAsync(cancellationToken);

            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            Assert.DoesNotContain("Alpha Card", body, StringComparison.Ordinal);
            using var problem = JsonDocument.Parse(body);
            var root = problem.RootElement;
            Assert.Equal("urn:grimoire:problem:catalog-unavailable", root.GetProperty("type").GetString());
            Assert.Equal("incompatible", root.GetProperty("catalogState").GetString());
            if (path.StartsWith("/app-api/catalog/", StringComparison.Ordinal))
            {
                Assert.Equal(
                    "legacy_catalog_verification_required",
                    root.GetProperty("catalogReason").GetString());
            }
        }
    }

    [Fact]
    public async Task RequestAbortCancelsTheBlockedLegacyQuery()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacySchemaVariant.Ready, cancellationToken);
        var legacyBefore = await fixture.CaptureLegacyInvariantSnapshotAsync(cancellationToken);
        using var logs = new TestLogCollectorProvider();
        await PrepareTargetAsync(fixture.LegacyReaderBaseConnectionString, inspect: true, cancellationToken);
        using var factory = CreateFactory(fixture.LegacyReaderBaseConnectionString, logs);
        using var client = factory.CreateClient();
        await SignInAsync(factory, cancellationToken);

        await using (await fixture.AcquireCatalogAccessExclusiveLockAsync(cancellationToken))
        {
            using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cancellation.CancelAfter(TimeSpan.FromMilliseconds(300));

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                client.GetAsync(ListPath, cancellation.Token));

            // The server can finish only by cancelling its command: the table lock is still held.
            var completion = await WaitForLogAsync(
                logs,
                TargetLogEvents.IsRequestFailed,
                cancellationToken);
            Assert.Equal("cancelled", completion.Properties["outcome"]);
            Assert.Equal("/app-api/bootstrap/catalog/cards", completion.Properties["route"]);
        }

        Assert.Equal(
            legacyBefore,
            await fixture.CaptureLegacyInvariantSnapshotAsync(cancellationToken));
    }

    private TargetWebApplicationFactory CreateFactory(
        string? legacyConnectionString,
        ILoggerProvider? logs = null)
    {
        return new TargetWebApplicationFactory(
            fixture.TargetWebConnectionString,
            new Dictionary<string, string?>
            {
                ["ConnectionStrings:LegacyCatalog"] = legacyConnectionString
            },
            builder =>
            {
                builder.UseEnvironment(Environments.Development);
                if (logs is not null)
                {
                    builder.ConfigureLogging(logging => logging.AddProvider(logs));
                }

                builder.ConfigureTestServices(services =>
                {
                    services.AddSingleton<IAccountMailer>(_mailer);
                    AccountTestHosts.InjectSessionCookie(services, _session);
                });
            });
    }

    /// <summary>
    /// Signs in through the real magic-link flow; the test's plain client then presents
    /// the session cookie on every request.
    /// </summary>
    private async Task SignInAsync(TargetWebApplicationFactory factory, CancellationToken cancellationToken)
    {
        using var raw = factory.CreateRawClient();
        await AccountTestHosts.WaitUntilReadyAsync(raw, cancellationToken);
        var browser = new AccountBrowser(raw);
        await browser.SignInAsync(_mailer, "catalog-reader@example.test", cancellationToken);
        _session.Value = browser.SessionCookie;
    }

    /// <summary>
    /// Runs the full <c>migrate</c>, then, when asked, the catalog inspection in its own
    /// guarded <c>inspect-legacy</c> provider, before the web host starts.
    /// </summary>
    private async Task PrepareTargetAsync(
        string? legacyConnectionString,
        bool inspect,
        CancellationToken cancellationToken)
    {
        await fixture.MigrateAsync(cancellationToken, legacyCatalogConnectionString: legacyConnectionString);

        if (inspect)
        {
            await using var inspection = await TargetServices.CreateGuardedInspectionAsync(
                fixture.TargetSettings(legacyConnectionString),
                cancellationToken);
            await inspection
                .GetRequiredService<ILegacyCatalogInspectionRunner>()
                .RunAsync(cancellationToken);
        }
    }

    private static async Task<string> GetOkBodyAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(path, TestContext.Current.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{path} returned {(int)response.StatusCode}: {body}");
        return body;
    }

    private static void AssertMeta(JsonDocument document, int page, bool hasMore, string? query)
    {
        var meta = document.RootElement.GetProperty("meta");
        Assert.Equal(page, meta.GetProperty("page").GetInt32());
        Assert.Equal(20, meta.GetProperty("pageSize").GetInt32());
        Assert.Equal(hasMore, meta.GetProperty("hasMore").GetBoolean());
        if (query is null)
        {
            Assert.Equal(JsonValueKind.Null, meta.GetProperty("query").ValueKind);
        }
        else
        {
            Assert.Equal(query, meta.GetProperty("query").GetString());
        }
    }

    private static string[] Ids(JsonDocument document)
    {
        return document.RootElement
            .GetProperty("data")
            .EnumerateArray()
            .Select(static card => card.GetProperty("id").GetString()!)
            .ToArray();
    }

    private static JsonElement Card(JsonDocument document, string id)
    {
        return document.RootElement
            .GetProperty("data")
            .EnumerateArray()
            .Single(card => card.GetProperty("id").GetString() == id);
    }

    private static async Task<CapturedLogEntry> WaitForLogAsync(
        TestLogCollectorProvider logs,
        Func<CapturedLogEntry, bool> predicate,
        CancellationToken cancellationToken)
    {
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (DateTime.UtcNow < deadline)
        {
            var entry = logs.Entries.SingleOrDefault(predicate);
            if (entry is not null)
            {
                return entry;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(25), cancellationToken);
        }

        throw new TimeoutException("The expected request completion log was not written.");
    }
}
