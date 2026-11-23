using System.Net;
using System.Text.Json;
using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.IntegrationTests.Catalog;
using Grimoire.Server.IntegrationTests.OpenApi;
using Grimoire.Server.IntegrationTests.Persistence;
using static Grimoire.Server.IntegrationTests.Collection.CollectionHttp;

namespace Grimoire.Server.IntegrationTests.Collection;

/// <summary>
/// The success contract of both transports through a whole create, read, list, update,
/// and delete cycle (migrate-collection design Decision 7): status codes, the public
/// <c>Location</c>, the <c>data</c> envelope on <c>/api/v1</c> and the bare summary on
/// browser writes, the browser list <c>meta</c> and item <c>print</c>, the sixteen summary
/// members in order with null members present, partial-merge updates through both
/// verbs, an empty <c>204</c>, and each body against its documented schema. Like
/// <see cref="CollectionIdorSuite"/>, it reruns against the real services by subclassing.
/// </summary>
public abstract class CollectionRoundTripSuite
{
    private const string CreateBody = """{"card":{"game":"other","name":"Round Trip","quantity":2,"finish":"nonfoil"}}""";

    private static readonly string[] PricingStatuses = ["fresh", "stale", "missing"];
    private static readonly string ReadToken = TestBearerHandler.Token(ApiScopes.CardsRead);
    private static readonly string WriteToken = TestBearerHandler.Token(ApiScopes.CardsWrite);

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    internal abstract Task<CollectionTransportWorld> CreateWorldAsync();

    [Fact]
    public async Task ThePublicTransportCreatesReadsListsUpdatesAndDeletes()
    {
        using var world = await CreateWorldAsync();
        string created;
        Guid id;

        using (var response = await SendPublicAsync(world.Client, "POST", PublicCards, WriteToken, CreateBody))
        {
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            Assert.Equal(Json, response.Content.Headers.ContentType?.MediaType);
            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Cancellation));
            Assert.Equal(["data"], body.RootElement.EnumerateObject().Select(static member => member.Name));
            var data = body.RootElement.GetProperty("data");
            AssertManualSummary(data, "Round Trip", 2);
            id = data.GetProperty("id").GetGuid();
            Assert.Equal($"{PublicCards}/{id:D}", response.Headers.Location?.OriginalString);
            Assert.False(string.IsNullOrWhiteSpace(Assert.Single(response.Headers.GetValues(TraceIdHeader))));
            PublicOpenApiDocument.AssertConformsDeeply(PublicCards, 201, Json, body.RootElement, "post");
            created = data.GetRawText();
        }

        using (var response = await SendPublicAsync(world.Client, "GET", $"{PublicCards}/{id:D}", ReadToken))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Cancellation));
            Assert.Equal(["data"], body.RootElement.EnumerateObject().Select(static member => member.Name));
            Assert.Equal(created, body.RootElement.GetProperty("data").GetRawText());
            PublicOpenApiDocument.AssertConformsDeeply($"{PublicCards}/{{id}}", 200, Json, body.RootElement);
        }

        // /api/v1 ignores sort and every other unknown query parameter.
        using (var response = await SendPublicAsync(world.Client, "GET", $"{PublicCards}?sort=value_desc&page=9", ReadToken))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Cancellation));
            Assert.Equal(["data"], body.RootElement.EnumerateObject().Select(static member => member.Name));
            Assert.Equal(created, Assert.Single(body.RootElement.GetProperty("data").EnumerateArray()).GetRawText());
            PublicOpenApiDocument.AssertConformsDeeply(PublicCards, 200, Json, body.RootElement);
        }

        foreach (var (method, card, copies) in new[] { ("PATCH", """{"quantity":3}""", 3), ("PUT", "{}", 3), ("PUT", """{"quantity":"1"}""", 1) })
        {
            using var response = await SendPublicAsync(world.Client, method, $"{PublicCards}/{id:D}", WriteToken, $$"""{"card":{{card}}}""");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Null(response.Headers.Location);
            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Cancellation));
            var data = body.RootElement.GetProperty("data");
            AssertManualSummary(data, "Round Trip", copies);
            Assert.Equal(id, data.GetProperty("id").GetGuid());
            PublicOpenApiDocument.AssertConformsDeeply($"{PublicCards}/{{id}}", 200, Json, body.RootElement, method.ToLowerInvariant());
        }

        using (var response = await SendPublicAsync(world.Client, "DELETE", $"{PublicCards}/{id:D}", WriteToken))
        {
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
            Assert.Empty(await response.Content.ReadAsByteArrayAsync(Cancellation));
            Assert.Null(response.Content.Headers.ContentType);
            Assert.False(string.IsNullOrWhiteSpace(Assert.Single(response.Headers.GetValues(TraceIdHeader))));
        }

        using (var response = await SendPublicAsync(world.Client, "GET", $"{PublicCards}/{id:D}", ReadToken))
        {
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Equal("Not Found", await DetailAsync(response));
        }
    }

    [Fact]
    public async Task TheBrowserTransportCreatesReadsListsUpdatesAndDeletes()
    {
        using var world = await CreateWorldAsync();
        var browser = await world.CreateBrowserAsync(Cancellation);
        string created;
        Guid id;

        using (var response = await SendBrowserAsync(browser, "POST", BrowserCards, CreateBody))
        {
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Cancellation));
            AssertManualSummary(body.RootElement, "Round Trip", 2);
            id = body.RootElement.GetProperty("id").GetGuid();
            Assert.Equal($"{BrowserCards}/{id:D}", response.Headers.Location?.OriginalString);
            TargetOpenApiDocument.AssertConformsDeeply(BrowserCards, 201, Json, body.RootElement, "post");
            created = body.RootElement.GetRawText();
        }

        using (var response = await SendBrowserAsync(browser, "GET", $"{BrowserCards}/{id:D}"))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Cancellation));
            Assert.Equal(["data", "print"], body.RootElement.EnumerateObject().Select(static member => member.Name));
            Assert.Equal(created, body.RootElement.GetProperty("data").GetRawText());

            // A manual group has no print, and the member is present as null.
            Assert.Equal(JsonValueKind.Null, body.RootElement.GetProperty("print").ValueKind);
            TargetOpenApiDocument.AssertConformsDeeply($"{BrowserCards}/{{id}}", 200, Json, body.RootElement);
        }

        foreach (var (query, sort) in new[]
                 {
                     ("", "name_identity"), ("?sort=value_desc", "value_desc"), ("?sort=VALUE_DESC", "name_identity"),
                     ("?sort=name_identity&sort=value_desc", "value_desc"), ("?sort=value_desc&sort=x", "name_identity")
                 })
        {
            using var response = await SendBrowserAsync(browser, "GET", BrowserCards + query);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Cancellation));
            Assert.Equal(["data", "meta"], body.RootElement.EnumerateObject().Select(static member => member.Name));
            Assert.Equal(created, Assert.Single(body.RootElement.GetProperty("data").EnumerateArray()).GetRawText());
            var meta = body.RootElement.GetProperty("meta");
            Assert.Equal(["sort", "stats", "pricing"], meta.EnumerateObject().Select(static member => member.Name));
            Assert.Equal(sort, meta.GetProperty("sort").GetString());
            var stats = meta.GetProperty("stats");
            Assert.Equal(
                ["total_value_usd", "total_value_usd_display", "total_copies", "unique_cards", "priced_groups", "missing_finish_groups", "missing_price_groups"],
                stats.EnumerateObject().Select(static member => member.Name));
            Assert.Equal(2, stats.GetProperty("total_copies").GetInt32());
            Assert.Equal(1, stats.GetProperty("unique_cards").GetInt32());
            Assert.Equal(1, stats.GetProperty("missing_price_groups").GetInt32());
            Assert.Equal(JsonValueKind.String, stats.GetProperty("total_value_usd").ValueKind);
            var pricing = meta.GetProperty("pricing");
            Assert.Equal(["status", "refreshed_at", "refreshed_at_display"], pricing.EnumerateObject().Select(static member => member.Name));
            Assert.Contains(pricing.GetProperty("status").GetString(), PricingStatuses);
            TargetOpenApiDocument.AssertConformsDeeply(BrowserCards, 200, Json, body.RootElement);
        }

        using (var response = await SendBrowserAsync(browser, "PATCH", $"{BrowserCards}/{id:D}", """{"card":{"quantity":3}}"""))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Cancellation));
            AssertManualSummary(body.RootElement, "Round Trip", 3);
            Assert.Equal(id, body.RootElement.GetProperty("id").GetGuid());
            TargetOpenApiDocument.AssertConformsDeeply($"{BrowserCards}/{{id}}", 200, Json, body.RootElement, "patch");
        }

        using (var response = await SendBrowserAsync(browser, "DELETE", $"{BrowserCards}/{id:D}"))
        {
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
            Assert.Empty(await response.Content.ReadAsByteArrayAsync(Cancellation));
        }

        using (var response = await SendBrowserAsync(browser, "GET", $"{BrowserCards}/{id:D}"))
        {
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }
    }

    /// <summary>A manual group's summary: the sixteen members in order, the unset ones present as null.</summary>
    private static void AssertManualSummary(JsonElement data, string name, int copies)
    {
        Assert.Equal(CollectionSamples.SummaryMembers, data.EnumerateObject().Select(static member => member.Name));
        Assert.Equal(JsonValueKind.String, data.GetProperty("id").ValueKind);
        Assert.Equal("other", data.GetProperty("game").GetString());
        Assert.Equal(name, data.GetProperty("name").GetString());
        Assert.Equal(copies, data.GetProperty("copy_count").GetInt32());
        Assert.Equal(copies, data.GetProperty("quantity").GetInt32());
        Assert.Equal("nonfoil", data.GetProperty("finish").GetString());
        Assert.Equal("near_mint", data.GetProperty("condition").GetString());
        Assert.Equal("missing_price", data.GetProperty("valuation_status").GetString());
        foreach (var member in new[]
                 {
                     "catalog_print_id", "set_code", "collector_number", "notes", "unit_price_usd",
                     "unit_price_usd_display", "estimated_value_usd", "estimated_value_usd_display"
                 })
        {
            Assert.Equal(JsonValueKind.Null, data.GetProperty(member).ValueKind);
        }
    }
}

/// <summary>The round-trip suite against the in-memory services (Slice 3 Lane T).</summary>
public sealed class CollectionRoundTripInMemoryTests : CollectionRoundTripSuite
{
    internal override Task<CollectionTransportWorld> CreateWorldAsync() =>
        Task.FromResult<CollectionTransportWorld>(new InMemoryCollectionTransportWorld());
}

/// <summary>The round-trip suite against the real services over PostgreSQL.</summary>
[Collection(CollectionDomainPostgreSqlTestGroup.Name)]
public sealed class CollectionRoundTripPostgreSqlTests(PostgreSqlFixture fixture) : CollectionRoundTripSuite
{
    internal override async Task<CollectionTransportWorld> CreateWorldAsync() =>
        await PostgreSqlCollectionTransportWorld.CreateAsync(fixture, TestContext.Current.CancellationToken);
}
