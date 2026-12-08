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
/// answer), and the exact add undo route (session and request protection only, its body
/// limit and binder, the gate before binding, and its answers). Each refusal logs <c>1741</c>
/// with the route and field keys and never the text.
/// </summary>
public sealed class CollectionLookupTransportTests
{
    private const string OwnedCounts = "/app-api/collection/owned-counts";
    private const string UndoAdd = "/app-api/collection/undo-add";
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

    // The exact add undo route.

    /// <summary>
    /// The identifiers bind in any letter case, in request order with duplicates, for the
    /// session's user; the answer is the three counts the undo reports.
    /// </summary>
    [Fact]
    public async Task UndoAddPassesTheIdentifiersAndAnswersTheCounts()
    {
        var undo = new RecordingCollectionAddUndo { Answer = static _ => new CollectionUndoOutcome.Undone(2, 1, 0) };
        using var logs = new TestLogCollectorProvider();
        using var host = CollectionTransportTestHost.Create(logs: logs, undo: undo);
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, Cancellation);

        using var response = await SendBrowserAsync(browser, "POST", UndoAdd, $$"""{"copy_ids":["{{CardA.ToUpperInvariant()}}","{{CardB}}","{{CardA}}"]}""");
        using var body = await JsonAsync(response);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("""{"removed_copies":2,"changed_copies":1,"missing_copies":0}""", body.RootElement.GetRawText());
        AppOpenApiDocument.AssertConformsDeeply(UndoAdd, 200, Json, body.RootElement, "post");
        var received = Assert.Single(undo.Received);
        Assert.Equal(CollectionTransportTestHost.SessionUserId, received.Owner);
        Assert.Equal([Guid.Parse(CardA), Guid.Parse(CardB), Guid.Parse(CardA)], received.CopyIds);
        Assert.DoesNotContain(logs.Entries, static entry => entry.EventId.Id == 1741);
    }

    public static TheoryData<string, string?, string> RefusedUndoBodies() => new()
    {
        { "{}", Json, "can't be blank" },
        { """{"copy_ids":null}""", Json, "can't be blank" },
        { """{"copy_ids":[]}""", Json, "can't be blank" },
        { $$"""{"copy_ids":[{{string.Join(',', Enumerable.Repeat($"\"{CardA}\"", 5001))}}]}""", Json, "should have at most 5000 item(s)" },
        { $$"""{"copy_ids":[{{string.Join(',', Enumerable.Repeat("1", 5001))}}]}""", Json, "should have at most 5000 item(s)" },
        { $$"""[{"copy_ids":["{{CardA}}"]}]""", Json, "is invalid" },
        { "\"copy_ids\"", Json, "is invalid" },
        { $$"""{"copy_ids":["{{CardA}}",1]}""", Json, "is invalid" },
        { $$"""{"copy_ids":["{{CardA}}",null]}""", Json, "is invalid" },
        { $$"""{"copy_ids":"{{CardA}}"}""", Json, "is invalid" },
        { $$$"""{"copy_ids":{"id":"{{{CardA}}}"}}""", Json, "is invalid" },
        { """{"copy_ids":["Secretbolt"]}""", Json, "is invalid" },
        { $$"""{"copy_ids":["{{Guid.Parse(CardA):N}}"]}""", Json, "is invalid" },
        { $$"""{"copy_ids":[" {{CardA}}"]}""", Json, "is invalid" },
        { "{\"copy_ids\":[\"" + CardA + "\"", Json, "is invalid" },
        { "", Json, "is invalid" },
        { $$"""{"copy_ids":["{{CardA}}"]}""", "text/plain", "is invalid" },
    };

    /// <summary>
    /// Every refused body answers one message under <c>copy_ids</c> and logs <c>1741</c> with
    /// route <c>undo_add</c> and that key only; the undo is never called and no submitted
    /// value reaches the log.
    /// </summary>
    [Theory]
    [MemberData(nameof(RefusedUndoBodies))]
    public async Task UndoAddRefusesABadBody(string body, string? contentType, string message)
    {
        using var logs = new TestLogCollectorProvider();
        using var host = CollectionTransportTestHost.Create(logs: logs);
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, Cancellation);

        using var response = await SendBrowserAsync(browser, "POST", UndoAdd, body, contentType);
        using var problem = await ReadProblemAsync(response);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("urn:grimoire:problem:validation", problem.RootElement.GetProperty("type").GetString());
        AssertErrors(problem, "copy_ids", message);
        AssertDocumentedUndoProblem(400, problem);
        Assert.Equal(0, host.Undo.Calls);
        var refused = Assert.Single(logs.Entries, static entry => entry.EventId.Id == 1741);
        Assert.Equal(("undo_add", "copy_ids"), (refused.Properties["route"] as string, refused.Properties["fields"] as string));
        Assert.All(logs.Entries, static entry =>
        {
            Assert.DoesNotContain("Secretbolt", entry.SearchableText, StringComparison.Ordinal);
            Assert.DoesNotContain(CardA, entry.SearchableText, StringComparison.OrdinalIgnoreCase);
        });
    }

    [Fact]
    public async Task FiveThousandIdentifiersAreUndoneBeforeDuplicatesAreRemoved()
    {
        using var host = CollectionTransportTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, Cancellation);

        using var response = await SendBrowserAsync(
            browser,
            "POST",
            UndoAdd,
            $$"""{"copy_ids":[{{string.Join(',', Enumerable.Repeat($"\"{CardA}\"", 5000))}}]}""");
        using var body = await JsonAsync(response);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(5000, Assert.Single(host.Undo.Received).CopyIds.Length);
        Assert.Equal("""{"removed_copies":0,"changed_copies":0,"missing_copies":1}""", body.RootElement.GetRawText());
    }

    /// <summary>A body over 262,144 bytes answers <c>413</c> before it is bound; one at the limit is read.</summary>
    [Fact]
    public async Task AnUndoBodyOverItsLimitIsTooLarge()
    {
        using var host = CollectionTransportTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, Cancellation);
        var ids = $$"""{"copy_ids":["{{CardA}}"]}""";

        using (var response = await SendBrowserAsync(browser, "POST", UndoAdd, ids + new string(' ', 262_144 - ids.Length)))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        using (var response = await SendBrowserAsync(browser, "POST", UndoAdd, ids + new string(' ', 262_145 - ids.Length)))
        {
            Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
            using var problem = await ReadProblemAsync(response);
            Assert.Equal("urn:grimoire:problem:payload-too-large", problem.RootElement.GetProperty("type").GetString());
            AppOpenApiDocument.AssertConformsToResponse(UndoAdd, 413, ProblemJson, problem.RootElement, "post");
        }

        Assert.Equal(1, host.Undo.Calls);
    }

    /// <summary>
    /// Request protection answers before the gate: a missing antiforgery token is <c>400</c>
    /// <c>antiforgery</c>, and a session for another user is <c>409</c> <c>principal-changed</c>.
    /// </summary>
    [Fact]
    public async Task UndoAddIsUnderRequestProtection()
    {
        using var host = CollectionTransportTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, Cancellation);
        var body = $$"""{"copy_ids":["{{CardA}}"]}""";

        var token = browser.AntiforgeryToken;
        browser.AntiforgeryToken = null;
        using (var response = await SendBrowserAsync(browser, "POST", UndoAdd, body))
        {
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            using var problem = await ReadProblemAsync(response);
            Assert.Equal("urn:grimoire:problem:antiforgery", problem.RootElement.GetProperty("type").GetString());
            AssertDocumentedUndoProblem(400, problem);
        }

        browser.AntiforgeryToken = token;
        browser.ExpectedUser = Guid.Parse("40000000-0000-0000-0000-0000000000ff");
        using (var response = await SendBrowserAsync(browser, "POST", UndoAdd, body))
        {
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            using var problem = await ReadProblemAsync(response);
            Assert.Equal("urn:grimoire:problem:principal-changed", problem.RootElement.GetProperty("type").GetString());
            AppOpenApiDocument.AssertConformsToResponse(UndoAdd, 409, ProblemJson, problem.RootElement, "post");
        }

        Assert.Equal((0, 0), (host.Probe.Calls, host.Undo.Calls));
    }

    /// <summary>Signed out answers <c>401</c> before the gate; a missing shape row answers <c>503</c> before binding.</summary>
    [Fact]
    public async Task UndoAddChecksTheSessionThenTheGateBeforeBinding()
    {
        using var host = CollectionTransportTestHost.Create(CollectionState.Absent);
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, Cancellation);

        using (var anonymous = await client.PostAsync(UndoAdd, Content($$"""{"copy_ids":["{{CardA}}"]}""", Json), Cancellation))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
            using var problem = await ReadProblemAsync(anonymous);
            Assert.Equal("urn:grimoire:problem:unauthenticated", problem.RootElement.GetProperty("type").GetString());
            Assert.Equal(0, host.Probe.Calls);
        }

        using (var unavailable = await SendBrowserAsync(browser, "POST", UndoAdd, "not json"))
        {
            Assert.Equal(HttpStatusCode.ServiceUnavailable, unavailable.StatusCode);
            using var problem = await ReadProblemAsync(unavailable);
            Assert.Equal("absent", problem.RootElement.GetProperty("collectionState").GetString());
            AppOpenApiDocument.AssertConformsToResponse(UndoAdd, 503, ProblemJson, problem.RootElement, "post");
        }

        Assert.Equal(0, host.Undo.Calls);
    }

    [Fact]
    public async Task AnExhaustedUndoAnswersTheCollectionConflict()
    {
        var undo = new RecordingCollectionAddUndo { Answer = static _ => new CollectionUndoOutcome.Conflict() };
        using var host = CollectionTransportTestHost.Create(undo: undo);
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, Cancellation);

        using var response = await SendBrowserAsync(browser, "POST", UndoAdd, $$"""{"copy_ids":["{{CardA}}"]}""");
        using var problem = await ReadProblemAsync(response);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("urn:grimoire:problem:collection-conflict", problem.RootElement.GetProperty("type").GetString());
        AppOpenApiDocument.AssertConformsToResponse(UndoAdd, 409, ProblemJson, problem.RootElement, "post");
    }

    [Fact]
    public async Task AnUnavailableUndoAnswersTheCollectionUnavailableProblem()
    {
        var undo = new RecordingCollectionAddUndo { Answer = static _ => new CollectionUndoOutcome.Unavailable(CollectionState.Incompatible) };
        using var host = CollectionTransportTestHost.Create(undo: undo);
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, Cancellation);

        using var response = await SendBrowserAsync(browser, "POST", UndoAdd, $$"""{"copy_ids":["{{CardA}}"]}""");
        using var problem = await ReadProblemAsync(response);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("incompatible", problem.RootElement.GetProperty("collectionState").GetString());
    }

    /// <summary>
    /// The undo route has no bearer transport: <c>/api/v1/cards/undo-add</c> is no route, and
    /// a bearer token alone does not open the browser route.
    /// </summary>
    [Fact]
    public async Task UndoAddHasNoBearerTransport()
    {
        using var host = CollectionTransportTestHost.Create();
        using var client = host.CreateClient();
        var body = $$"""{"copy_ids":["{{CardA}}"]}""";

        using var publicPath = await SendPublicAsync(client, "POST", $"{PublicCards}/undo-add", WriteToken, body);
        using var browserPath = await SendPublicAsync(client, "POST", UndoAdd, WriteToken, body);

        Assert.Equal(HttpStatusCode.NotFound, publicPath.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, browserPath.StatusCode);
        Assert.Equal((0, 0), (host.Probe.Calls, host.Undo.Calls));
    }

    /// <summary>
    /// The undo's <c>400</c> is either problem shape (validation or antiforgery), so the
    /// document lists the problem's type for the status rather than one schema.
    /// </summary>
    private static void AssertDocumentedUndoProblem(int status, JsonDocument problem)
    {
        using var document = AppOpenApiDocument.Load();
        var response = document.RootElement.GetProperty("paths").GetProperty(UndoAdd).GetProperty("post")
            .GetProperty("responses").GetProperty(status.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Assert.True(response.GetProperty("content").TryGetProperty(ProblemJson, out _));
        Assert.Contains(
            problem.RootElement.GetProperty("type").GetString(),
            response.GetProperty("x-grimoire-problem-types").EnumerateArray().Select(static type => type.GetString()));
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
