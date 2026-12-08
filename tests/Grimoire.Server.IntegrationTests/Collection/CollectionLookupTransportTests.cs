using System.Net;
using System.Text.Json;
using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Features.Collection.Contracts;
using Grimoire.Server.Features.Collection.Internal.Http;
using Grimoire.Server.Features.Collection.Internal.Mutation;
using Grimoire.Server.Features.Collection.Internal.Reading;
using Grimoire.Server.IntegrationTests.Catalog;
using Grimoire.Server.IntegrationTests.Diagnostics;
using Grimoire.Server.IntegrationTests.OpenApi;
using static Grimoire.Server.IntegrationTests.Collection.CollectionHttp;

namespace Grimoire.Server.IntegrationTests.Collection;

/// <summary>
/// The browser lookup reads with no database: the list's <c>q</c> (bound after the gate,
/// last value, trimmed, at most 200 code points, ignored on <c>/api/v1</c>) and the owned
/// count route (session only, its binder's three refusals, the gate before binding, and its
/// answer). Each refusal logs <c>1741</c> with the route and field keys and never the text.
/// </summary>
public sealed class CollectionLookupTransportTests
{
    private const string OwnedCounts = "/app-api/collection/owned-counts";
    private const string CardA = "0a000000-0000-4000-8000-00000000000a";
    private const string CardB = "0b000000-0000-4000-8000-00000000000b";

    private static readonly string ReadToken = TestBearerHandler.Token(ApiScopes.CardsRead);
    private static readonly string WriteToken = TestBearerHandler.Token(ApiScopes.CardsWrite);

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    // Search on the list.

    [Fact]
    public async Task SearchTextIsTheLastValueTrimmedAndPassedWithTheOrder()
    {
        var reads = new ScriptedCollectionReadService();
        using var host = CollectionTransportTestHost.Create(reads: reads);
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, Cancellation);

        using (var response = await SendBrowserAsync(browser, "GET", $"{BrowserCards}?q=ignored&sort=value_desc&q=%20%20Bolt%09"))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var body = await JsonAsync(response);
            Assert.Equal(["data", "meta"], body.RootElement.EnumerateObject().Select(static member => member.Name));
            Assert.Equal(["sort", "stats", "pricing"], body.RootElement.GetProperty("meta").EnumerateObject().Select(static member => member.Name));
            AppOpenApiDocument.AssertConformsDeeply(BrowserCards, 200, Json, body.RootElement);
        }

        var received = Assert.Single(host.SearchReads.Received);
        Assert.Equal((CollectionTransportTestHost.SessionUserId, CollectionSort.ValueDesc, "Bolt"), (received.Owner, received.Sort, received.Query));
        Assert.Equal(0, reads.Calls);
    }

    [Theory]
    [InlineData("")]
    [InlineData("?q=")]
    [InlineData("?q=%20%20%20")]
    [InlineData("?q=Bolt&q=%20")]
    public async Task BlankOrAbsentSearchTextListsEveryGroup(string query)
    {
        var reads = new ScriptedCollectionReadService();
        using var host = CollectionTransportTestHost.Create(reads: reads);
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, Cancellation);

        using var response = await SendBrowserAsync(browser, "GET", BrowserCards + query);
        using var body = await JsonAsync(response);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(2, body.RootElement.GetProperty("data").GetArrayLength());
        Assert.Equal(1, reads.Calls);
        Assert.Equal(0, host.SearchReads.Calls);
    }

    /// <summary>
    /// 200 code points pass however many UTF-16 units they take; 201 answer the bound under
    /// <c>q</c>, and the refusal logs <c>1741</c> with route <c>list</c> and field <c>q</c>, never the text.
    /// </summary>
    [Fact]
    public async Task SearchTextLongerThan200CodePointsIsRefused()
    {
        using var logs = new TestLogCollectorProvider();
        using var host = CollectionTransportTestHost.Create(logs: logs);
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, Cancellation);
        var astral = string.Concat(Enumerable.Repeat("\U0001F0A1", 200));
        var tooLong = "Secretbolt" + new string('x', 191);

        using (var response = await SendBrowserAsync(browser, "GET", $"{BrowserCards}?q={Uri.EscapeDataString(" " + astral + " ")}"))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        using (var response = await SendBrowserAsync(browser, "GET", $"{BrowserCards}?q={Uri.EscapeDataString(tooLong)}"))
        {
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            using var problem = await ReadProblemAsync(response);
            Assert.Equal("urn:grimoire:problem:validation", problem.RootElement.GetProperty("type").GetString());
            AssertErrors(problem, "q", "should be at most 200 character(s)");
            AppOpenApiDocument.AssertConformsToResponse(BrowserCards, 400, ProblemJson, problem.RootElement);
        }

        Assert.Equal(astral, Assert.Single(host.SearchReads.Received).Query);
        var refused = Assert.Single(logs.Entries, static entry => entry.EventId.Id == 1741);
        Assert.Equal(("list", "q"), (refused.Properties["route"] as string, refused.Properties["fields"] as string));
        Assert.All(logs.Entries, static entry => Assert.DoesNotContain("Secretbolt", entry.SearchableText, StringComparison.Ordinal));
    }

    [Fact]
    public async Task TheGateAnswersBeforeTheSearchTextIsRead()
    {
        using var host = CollectionTransportTestHost.Create(CollectionState.Absent);
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, Cancellation);

        using var response = await SendBrowserAsync(browser, "GET", $"{BrowserCards}?q={new string('x', 201)}");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal(0, host.SearchReads.Calls);
    }

    [Fact]
    public async Task ThePublicListIgnoresSearchText()
    {
        var reads = new ScriptedCollectionReadService();
        using var host = CollectionTransportTestHost.Create(reads: reads);
        using var client = host.CreateClient();

        using var bolt = await SendPublicAsync(client, "GET", $"{PublicCards}?q=bolt", ReadToken);
        using var tooLong = await SendPublicAsync(client, "GET", $"{PublicCards}?q={new string('x', 201)}", ReadToken);
        using var body = await JsonAsync(bolt);

        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.OK), (bolt.StatusCode, tooLong.StatusCode));
        Assert.Equal(2, body.RootElement.GetProperty("data").GetArrayLength());
        Assert.Equal(2, reads.Calls);
        Assert.Equal(0, host.SearchReads.Calls);
    }

    // The owned count route.

    /// <summary>
    /// The last value wins; each identifier is trimmed and read in any letter case; the
    /// service receives them in request order with duplicates; the answer is lower-case.
    /// </summary>
    [Fact]
    public async Task OwnedCountsBindTheLastValueAndAnswerLowerCase()
    {
        var printId = Guid.Parse("a1000000-0000-4000-8000-000000000001");
        var counts = new ScriptedCollectionOwnedCountReads
        {
            Answer = static ids => new CollectionOwnedCountsResult.Counted(
            [
                new CollectionOwnedCountEntry(ids[0], 5, [new CollectionOwnedPrintCount(Guid.Parse("a1000000-0000-4000-8000-000000000001"), 4), new CollectionOwnedPrintCount(Guid.Parse("a2000000-0000-4000-8000-000000000002"), 1)]),
                new CollectionOwnedCountEntry(ids[1], 0, [])
            ])
        };
        using var host = CollectionTransportTestHost.Create(ownedCountReads: counts);
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, Cancellation);
        var upperA = CardA.ToUpperInvariant();

        using var response = await SendBrowserAsync(browser, "GET", $"{OwnedCounts}?oracle_card_ids=abc&oracle_card_ids={upperA},%20{CardB}%20,{CardA}");
        using var body = await JsonAsync(response);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var received = Assert.Single(counts.Received);
        Assert.Equal(CollectionTransportTestHost.SessionUserId, received.Owner);
        Assert.Equal([Guid.Parse(CardA), Guid.Parse(CardB), Guid.Parse(CardA)], received.OracleCardIds);
        Assert.Equal(
            $$"""{"data":[{"oracle_card_id":"{{CardA}}","copies":5,"prints":[{"catalog_print_id":"{{printId}}","copies":4},{"catalog_print_id":"a2000000-0000-4000-8000-000000000002","copies":1}]},{"oracle_card_id":"{{CardB}}","copies":0,"prints":[]}]}""",
            body.RootElement.GetRawText());
        AppOpenApiDocument.AssertConformsDeeply(OwnedCounts, 200, Json, body.RootElement);
    }

    public static TheoryData<string, string> RefusedIdentifiers() => new()
    {
        { "", "can't be blank" },
        { "?oracle_card_ids=", "can't be blank" },
        { "?oracle_card_ids=%20%20", "can't be blank" },
        { $"?oracle_card_ids={CardA}&oracle_card_ids=", "can't be blank" },
        { $"?oracle_card_ids={string.Join(',', Enumerable.Repeat(CardA, 51))}", "should have at most 50 item(s)" },
        { $"?oracle_card_ids={CardA},abc,{CardB}", "is invalid" },
        { $"?oracle_card_ids={CardA},,{CardB}", "is invalid" },
        { $"?oracle_card_ids={Guid.Parse(CardA):N}", "is invalid" },
        { $"?oracle_card_ids={{{CardA}}}", "is invalid" },
    };

    [Theory]
    [MemberData(nameof(RefusedIdentifiers))]
    public async Task OwnedCountsRefuseABadIdentifierList(string query, string message)
    {
        using var logs = new TestLogCollectorProvider();
        using var host = CollectionTransportTestHost.Create(logs: logs);
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, Cancellation);

        using var response = await SendBrowserAsync(browser, "GET", OwnedCounts + query);
        using var problem = await ReadProblemAsync(response);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("urn:grimoire:problem:validation", problem.RootElement.GetProperty("type").GetString());
        AssertErrors(problem, "oracle_card_ids", message);
        AppOpenApiDocument.AssertConformsToResponse(OwnedCounts, 400, ProblemJson, problem.RootElement);
        Assert.Equal(0, host.OwnedCounts.Calls);
        var refused = Assert.Single(logs.Entries, static entry => entry.EventId.Id == 1741);
        Assert.Equal(("owned_counts", "oracle_card_ids"), (refused.Properties["route"] as string, refused.Properties["fields"] as string));
    }

    [Fact]
    public async Task FiftyIdentifiersAreCountedBeforeDuplicatesAreRemoved()
    {
        using var host = CollectionTransportTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, Cancellation);

        using var response = await SendBrowserAsync(browser, "GET", $"{OwnedCounts}?oracle_card_ids={string.Join(',', Enumerable.Repeat(CardA, 50))}");
        using var body = await JsonAsync(response);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(50, Assert.Single(host.OwnedCounts.Received).OracleCardIds.Length);
        Assert.Equal(1, body.RootElement.GetProperty("data").GetArrayLength());
    }

    /// <summary>Signed out answers <c>401</c> before the gate; a missing shape row answers <c>503</c> before binding.</summary>
    [Fact]
    public async Task OwnedCountsCheckTheSessionThenTheGateBeforeBinding()
    {
        using var host = CollectionTransportTestHost.Create(CollectionState.Absent);
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, Cancellation);

        using (var anonymous = await client.GetAsync($"{OwnedCounts}?oracle_card_ids={CardA}", Cancellation))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
            using var problem = await ReadProblemAsync(anonymous);
            Assert.Equal("urn:grimoire:problem:unauthenticated", problem.RootElement.GetProperty("type").GetString());
            Assert.Equal(0, host.Probe.Calls);
        }

        using (var unavailable = await SendBrowserAsync(browser, "GET", $"{OwnedCounts}?oracle_card_ids=abc"))
        {
            Assert.Equal(HttpStatusCode.ServiceUnavailable, unavailable.StatusCode);
            using var problem = await ReadProblemAsync(unavailable);
            Assert.Equal("absent", problem.RootElement.GetProperty("collectionState").GetString());
            AppOpenApiDocument.AssertConformsToResponse(OwnedCounts, 503, ProblemJson, problem.RootElement);
        }

        Assert.Equal(0, host.OwnedCounts.Calls);
    }

    [Fact]
    public async Task AnUnavailableCountAnswersTheCollectionUnavailableProblem()
    {
        var counts = new ScriptedCollectionOwnedCountReads
        {
            Answer = static _ => new CollectionOwnedCountsResult.Unavailable(CollectionState.Incompatible)
        };
        using var host = CollectionTransportTestHost.Create(ownedCountReads: counts);
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, Cancellation);

        using var response = await SendBrowserAsync(browser, "GET", $"{OwnedCounts}?oracle_card_ids={CardA}");
        using var problem = await ReadProblemAsync(response);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("incompatible", problem.RootElement.GetProperty("collectionState").GetString());
    }

    /// <summary>
    /// The owned count route has no bearer transport: a bearer client's
    /// <c>/api/v1/cards/owned-counts</c> reaches the single card read, whose identifier it is
    /// not, and a bearer token alone does not open the browser route.
    /// </summary>
    [Fact]
    public async Task OwnedCountsHaveNoBearerTransport()
    {
        using var host = CollectionTransportTestHost.Create(reads: new ScriptedCollectionReadService());
        using var client = host.CreateClient();

        using var publicPath = await SendPublicAsync(client, "GET", $"{PublicCards}/owned-counts?oracle_card_ids={CardA}", ReadToken);
        using var browserPath = await SendPublicAsync(client, "GET", $"{OwnedCounts}?oracle_card_ids={CardA}", ReadToken);

        Assert.Equal(HttpStatusCode.BadRequest, publicPath.StatusCode);
        Assert.Equal(CollectionFailureText.BadRequestDetail, await DetailAsync(publicPath));
        Assert.Equal(HttpStatusCode.Unauthorized, browserPath.StatusCode);
        Assert.Equal(0, host.OwnedCounts.Calls);
    }

    // The browser create answer.

    /// <summary>
    /// The browser create answers <c>data</c>, the summary the public create answers under
    /// <c>data</c>, beside <c>added_copy_ids</c> and <c>print_copy_count</c>; the public create
    /// answers the <c>data</c> envelope alone, as it always has.
    /// </summary>
    [Fact]
    public async Task TheBrowserCreateAnswersTheAddedCopiesBesideThePublicData()
    {
        var mutations = new ScriptedCollectionMutationService
        {
            Outcome = static _ => new CollectionMutationOutcome.Succeeded(CollectionSamples.Priced())
            {
                AddedCopyIds = [Guid.Parse(CardA), Guid.Parse(CardB)],
                PrintCopyCount = 5,
            },
        };
        using var host = CollectionTransportTestHost.Create(mutationService: mutations);
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, Cancellation);
        var summary = JsonSerializer.Serialize(CollectionSamples.Priced());
        const string body = """{"card":{"quantity":2,"finish":"foil"}}""";

        string publicData;
        using (var response = await SendPublicAsync(client, "POST", PublicCards, WriteToken, body))
        {
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            var text = await response.Content.ReadAsStringAsync(Cancellation);
            Assert.Equal($$"""{"data":{{summary}}}""", text);
            using var document = JsonDocument.Parse(text);
            publicData = document.RootElement.GetProperty("data").GetRawText();
        }

        using (var response = await SendBrowserAsync(browser, "POST", BrowserCards, body))
        {
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            Assert.Equal($"{BrowserCards}/{CollectionSamples.CardId:D}", response.Headers.Location?.OriginalString);
            using var document = await JsonAsync(response);
            Assert.Equal(
                $$"""{"data":{{summary}},"added_copy_ids":["{{CardA}}","{{CardB}}"],"print_copy_count":5}""",
                document.RootElement.GetRawText());
            Assert.Equal(publicData, document.RootElement.GetProperty("data").GetRawText());
            AppOpenApiDocument.AssertConformsDeeply(BrowserCards, 201, Json, document.RootElement, "post");
        }
    }

    /// <summary>A create with no catalog print answers <c>print_copy_count</c> as <c>null</c>, present.</summary>
    [Fact]
    public async Task ABrowserCreateWithNoPrintAnswersANullPrintCount()
    {
        var mutations = new ScriptedCollectionMutationService
        {
            Outcome = static _ => new CollectionMutationOutcome.Succeeded(CollectionSamples.Manual())
            {
                AddedCopyIds = [Guid.Parse(CardA)],
            },
        };
        using var host = CollectionTransportTestHost.Create(mutationService: mutations);
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, Cancellation);

        using var response = await SendBrowserAsync(browser, "POST", BrowserCards, """{"card":{"game":"other","name":"Manual Card","quantity":1,"finish":"unknown"}}""");
        using var document = await JsonAsync(response);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(["data", "added_copy_ids", "print_copy_count"], document.RootElement.EnumerateObject().Select(static member => member.Name));
        Assert.Equal([CardA], document.RootElement.GetProperty("added_copy_ids").EnumerateArray().Select(static id => id.GetString()));
        Assert.Equal(JsonValueKind.Null, document.RootElement.GetProperty("print_copy_count").ValueKind);
        AppOpenApiDocument.AssertConformsDeeply(BrowserCards, 201, Json, document.RootElement, "post");
    }

    /// <summary>The validation problem names exactly one field with exactly one message.</summary>
    private static void AssertErrors(JsonDocument problem, string field, string message)
    {
        var errors = problem.RootElement.GetProperty("errors");
        Assert.Equal([field], errors.EnumerateObject().Select(static member => member.Name));
        Assert.Equal([message], errors.GetProperty(field).EnumerateArray().Select(static value => value.GetString()));
    }

    private static async Task<JsonDocument> JsonAsync(HttpResponseMessage response)
    {
        using (response)
        {
            return JsonDocument.Parse(await response.Content.ReadAsStringAsync(Cancellation));
        }
    }
}
