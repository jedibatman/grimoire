using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.IntegrationTests.Catalog;
using Grimoire.Server.IntegrationTests.OpenApi;
using Grimoire.Server.IntegrationTests.Persistence;
using static Grimoire.Server.IntegrationTests.Collection.CollectionHttp;

namespace Grimoire.Server.IntegrationTests.Collection;

/// <summary>
/// The success contract of both transports through a whole create, read, list, update,
/// and delete cycle: status codes, the public
/// <c>Location</c>, the <c>data</c> envelope on <c>/api/v1</c>, the browser create's
/// <c>data</c> with its added copy identifiers, the bare summary on the browser update, the
/// browser list <c>meta</c> and item <c>print</c>, the sixteen summary members in order
/// with null members present, partial-merge updates through both verbs, an empty <c>204</c>, and each body against its documented schema. Like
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
            Assert.Equal(["data", "added_copy_ids", "print_copy_count"], body.RootElement.EnumerateObject().Select(static member => member.Name));
            var data = body.RootElement.GetProperty("data");
            AssertManualSummary(data, "Round Trip", 2);
            id = data.GetProperty("id").GetGuid();
            Assert.Equal(2, body.RootElement.GetProperty("added_copy_ids").GetArrayLength());
            Assert.Equal(JsonValueKind.Null, body.RootElement.GetProperty("print_copy_count").ValueKind);
            Assert.Equal($"{BrowserCards}/{id:D}", response.Headers.Location?.OriginalString);
            AppOpenApiDocument.AssertConformsDeeply(BrowserCards, 201, Json, body.RootElement, "post");
            created = data.GetRawText();
        }

        using (var response = await SendBrowserAsync(browser, "GET", $"{BrowserCards}/{id:D}"))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Cancellation));
            Assert.Equal(["data", "print"], body.RootElement.EnumerateObject().Select(static member => member.Name));
            Assert.Equal(created, body.RootElement.GetProperty("data").GetRawText());

            // A manual group has no print, and the member is present as null.
            Assert.Equal(JsonValueKind.Null, body.RootElement.GetProperty("print").ValueKind);
            AppOpenApiDocument.AssertConformsDeeply($"{BrowserCards}/{{id}}", 200, Json, body.RootElement);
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
                ["total_value_usd", "total_value_usd_display", "total_copies", "unique_cards", "different_cards", "priced_groups", "missing_finish_groups", "missing_price_groups"],
                stats.EnumerateObject().Select(static member => member.Name));
            Assert.Equal(2, stats.GetProperty("total_copies").GetInt32());
            Assert.Equal(1, stats.GetProperty("unique_cards").GetInt32());
            Assert.Equal(1, stats.GetProperty("different_cards").GetInt32());
            Assert.Equal(1, stats.GetProperty("missing_price_groups").GetInt32());
            Assert.Equal(JsonValueKind.String, stats.GetProperty("total_value_usd").ValueKind);
            var pricing = meta.GetProperty("pricing");
            Assert.Equal(["status", "refreshed_at", "refreshed_at_display"], pricing.EnumerateObject().Select(static member => member.Name));
            Assert.Contains(pricing.GetProperty("status").GetString(), PricingStatuses);
            AppOpenApiDocument.AssertConformsDeeply(BrowserCards, 200, Json, body.RootElement);
        }

        using (var response = await SendBrowserAsync(browser, "PATCH", $"{BrowserCards}/{id:D}", """{"card":{"quantity":3}}"""))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Cancellation));
            AssertManualSummary(body.RootElement, "Round Trip", 3);
            Assert.Equal(id, body.RootElement.GetProperty("id").GetGuid());
            AppOpenApiDocument.AssertConformsDeeply($"{BrowserCards}/{{id}}", 200, Json, body.RootElement, "patch");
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

    /// <summary>
    /// A <c>quantity</c> sent as a base-10 string casts to that integer ("String quantity"):
    /// <c>201</c>, a summary whose <c>copy_count</c> and <c>quantity</c> are both 3, and three
    /// stored copies.
    /// </summary>
    [Fact]
    public async Task AStringQuantityCreatesThatManyCopies()
    {
        using var world = await CreateWorldAsync();

        using var response = await SendPublicAsync(
            world.Client,
            "POST",
            PublicCards,
            WriteToken,
            """{"card":{"game":"other","name":"Q","quantity":"3","finish":"nonfoil"}}""");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Cancellation));
        Assert.Equal(["data"], body.RootElement.EnumerateObject().Select(static member => member.Name));
        var data = body.RootElement.GetProperty("data");
        AssertManualSummary(data, "Q", 3);
        Assert.Equal(JsonValueKind.Number, data.GetProperty("quantity").ValueKind);
        Assert.Equal($"{PublicCards}/{data.GetProperty("id").GetGuid():D}", response.Headers.Location?.OriginalString);
        Assert.Equal(3, await world.CopyCountAsync(world.BearerOwner, Cancellation));
    }

    /// <summary>
    /// PATCH and PUT with only <c>notes</c> are the same partial merge ("Partially update
    /// with PATCH" and "with PUT"): <c>200</c>, the <c>data</c> envelope, <c>notes</c>
    /// changed, every other summary member byte for byte as before, the same member list
    /// from both verbs, and a later read that returns the last answer.
    /// </summary>
    [Fact]
    public async Task PatchAndPutWithOnlyNotesChangeOnlyNotes()
    {
        using var world = await CreateWorldAsync();
        var id = await world.SeedGroupAsync(world.BearerOwner, "Notes Group", 2, Cancellation);
        var before = await ReadSummaryAsync(world, id);
        var memberLists = new List<string[]>();
        string last = before;

        foreach (var (method, notes) in new[] { ("PATCH", "patched"), ("PUT", "put") })
        {
            using var response = await SendPublicAsync(world.Client, method, $"{PublicCards}/{id:D}", WriteToken, $$$"""{"card":{"notes":"{{{notes}}}"}}""");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(Json, response.Content.Headers.ContentType?.MediaType);
            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Cancellation));
            Assert.Equal(["data"], body.RootElement.EnumerateObject().Select(static member => member.Name));
            var data = body.RootElement.GetProperty("data");
            Assert.Equal(notes, data.GetProperty("notes").GetString());
            Assert.Equal(WithoutNotes(before), WithoutNotes(data.GetRawText()));
            memberLists.Add([.. data.EnumerateObject().Select(static member => member.Name)]);
            PublicOpenApiDocument.AssertConformsDeeply($"{PublicCards}/{{id}}", 200, Json, body.RootElement, method.ToLowerInvariant());
            last = data.GetRawText();
        }

        Assert.Equal(CollectionSamples.SummaryMembers, memberLists[0]);
        Assert.Equal(memberLists[0], memberLists[1]);
        Assert.Equal(last, await ReadSummaryAsync(world, id));
        Assert.Equal(2, await world.CopyCountAsync(world.BearerOwner, Cancellation));
    }

    /// <summary>
    /// An empty <c>card</c> object on either verb is <c>200</c> with the existing summary
    /// ("Submit an empty partial-update object"): <c>data</c> byte for byte as before.
    /// </summary>
    [Theory]
    [InlineData("PATCH")]
    [InlineData("PUT")]
    public async Task AnEmptyCardAnswersTheSummaryBefore(string method)
    {
        using var world = await CreateWorldAsync();
        var id = await world.SeedGroupAsync(world.BearerOwner, "Empty Update", 2, Cancellation);
        var before = await ReadSummaryAsync(world, id);

        using var response = await SendPublicAsync(world.Client, method, $"{PublicCards}/{id:D}", WriteToken, """{"card":{}}""");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Cancellation));
        Assert.Equal(["data"], body.RootElement.EnumerateObject().Select(static member => member.Name));
        Assert.Equal(before, body.RootElement.GetProperty("data").GetRawText());
        Assert.Equal(before, await ReadSummaryAsync(world, id));
        Assert.Equal(2, await world.CopyCountAsync(world.BearerOwner, Cancellation));
    }

    /// <summary>The raw <c>data</c> of a public read of <paramref name="id"/>.</summary>
    private static async Task<string> ReadSummaryAsync(CollectionTransportWorld world, Guid id)
    {
        using var response = await SendPublicAsync(world.Client, "GET", $"{PublicCards}/{id:D}", ReadToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Cancellation));
        return body.RootElement.GetProperty("data").GetRawText();
    }

    /// <summary>The summary with <c>notes</c> set to null, so every other member compares byte for byte.</summary>
    private static string WithoutNotes(string summary)
    {
        var node = JsonNode.Parse(summary)!.AsObject();
        Assert.True(node.ContainsKey("notes"));
        node["notes"] = null;
        return node.ToJsonString();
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

/// <summary>The round-trip suite against the in-memory services.</summary>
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
