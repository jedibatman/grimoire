using System.Net;
using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Features.Collection.Contracts;
using Grimoire.Server.Features.Collection.Internal.Mutation;
using Grimoire.Server.Features.Collection.Internal.Portability;
using Grimoire.Server.IntegrationTests.Accounts;
using Grimoire.Server.IntegrationTests.Catalog;
using Microsoft.Extensions.DependencyInjection;
using static Grimoire.Server.IntegrationTests.Collection.CollectionHttp;

namespace Grimoire.Server.IntegrationTests.Collection.Portability;

/// <summary>
/// The export-running header on the browser card and undo routes, through the in-memory host
/// with the host's <see cref="CollectionExportActivity"/> holding a running export (design,
/// Global Constraints, Export In Progress Notice): each successful change carries
/// <c>X-Grimoire-Collection-Export-Running: true</c> while the signed-in user's export runs,
/// and no other answer carries it.
/// </summary>
public sealed class CollectionExportNoticeTransportTests
{
    private const string Header = "X-Grimoire-Collection-Export-Running";
    private const string CardBody = """{"card":{"quantity":2,"finish":"foil"}}""";
    private const string CardId = "60000000-0000-4000-8000-0000000000b1";
    private const string UndoAdd = "/app-api/collection/undo-add";
    private const string UndoBody = """{"copy_ids":["60000000-0000-4000-8000-0000000000c1"]}""";

    private static readonly Guid OtherOwner = Guid.Parse("40000000-0000-0000-0000-0000000000f0");

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    /// <summary>A host whose card changes succeed and whose undo removes one copy.</summary>
    private static CollectionTransportTestHost ChangingHost(CollectionState state = CollectionState.Available, Func<string, CollectionMutationOutcome>? outcome = null) =>
        CollectionTransportTestHost.Create(
            state,
            reads: new ScriptedCollectionReadService(),
            mutationService: outcome is null ? new ScriptedCollectionMutationService() : new ScriptedCollectionMutationService { Outcome = outcome },
            undo: new RecordingCollectionAddUndo { Answer = static _ => new CollectionUndoOutcome.Undone(1, 0, 0) });

    private static CollectionExportActivity Activity(CollectionTransportTestHost host) =>
        host.Factory.Services.GetRequiredService<CollectionExportActivity>();

    [Fact]
    public async Task EachBrowserChangeCarriesTheHeaderWhileTheUsersExportRuns()
    {
        using var host = ChangingHost();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, Cancellation);
        var running = Activity(host).Begin(CollectionTransportTestHost.SessionUserId);

        foreach (var (response, status) in await ChangesAsync(browser))
        {
            using (response)
            {
                Assert.Equal(status, response.StatusCode);
                Assert.Equal(["true"], response.Headers.GetValues(Header));
            }
        }

        running.Dispose();
        foreach (var (response, status) in await ChangesAsync(browser))
        {
            using (response)
            {
                Assert.Equal(status, response.StatusCode);
                Assert.False(response.Headers.Contains(Header));
            }
        }

        using (Activity(host).Begin(OtherOwner))
        {
            foreach (var (response, status) in await ChangesAsync(browser))
            {
                using (response)
                {
                    Assert.Equal(status, response.StatusCode);
                    Assert.False(response.Headers.Contains(Header));
                }
            }
        }
    }

    /// <summary>An undo that removed nothing, every read, and every bearer change answer without the header while the export runs.</summary>
    [Fact]
    public async Task ReadsBearerChangesAndAnEmptyUndoNeverCarryTheHeader()
    {
        using var host = CollectionTransportTestHost.Create(
            reads: new ScriptedCollectionReadService(),
            mutationService: new ScriptedCollectionMutationService());
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, Cancellation);
        using var session = Activity(host).Begin(CollectionTransportTestHost.SessionUserId);
        using var bearer = Activity(host).Begin(TestBearerHandler.UserId);
        var writeToken = TestBearerHandler.Token(ApiScopes.CardsWrite);

        var responses = new List<(HttpResponseMessage Response, HttpStatusCode Status)>
        {
            (await SendBrowserAsync(browser, "POST", UndoAdd, UndoBody), HttpStatusCode.OK),
            (await SendBrowserAsync(browser, "GET", BrowserCards), HttpStatusCode.OK),
            (await SendBrowserAsync(browser, "GET", $"{BrowserCards}/{CardId}"), HttpStatusCode.OK),
            (await SendBrowserAsync(browser, "GET", "/app-api/collection/owned-counts?oracle_card_ids=20000000-0000-4000-8000-000000000001"), HttpStatusCode.OK),
            (await SendBrowserAsync(browser, "GET", "/app-api/collection/export/grimoire-backup"), HttpStatusCode.OK),
            (await SendBrowserAsync(browser, "GET", "/app-api/collection/export/grimoire-backup/summary"), HttpStatusCode.OK),
            (await SendPublicAsync(client, "POST", PublicCards, writeToken, CardBody), HttpStatusCode.Created),
            (await SendPublicAsync(client, "PATCH", $"{PublicCards}/{CardId}", writeToken, CardBody), HttpStatusCode.OK),
            (await SendPublicAsync(client, "DELETE", $"{PublicCards}/{CardId}", writeToken), HttpStatusCode.NoContent)
        };

        AssertNone(responses);
        Assert.Single(host.Undo.Received);
    }

    /// <summary>A validation problem, a not-found, a conflict, and an unavailable collection never carry the header.</summary>
    [Fact]
    public async Task RefusalsAndFailuresNeverCarryTheHeader()
    {
        var responses = new List<(HttpResponseMessage Response, HttpStatusCode Status)>();
        var refusals = new (Func<string, CollectionMutationOutcome> Outcome, HttpStatusCode Status)[]
        {
            (static _ => new CollectionMutationOutcome.Invalid(new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal) { ["quantity"] = ["is invalid"] }), HttpStatusCode.BadRequest),
            (static _ => new CollectionMutationOutcome.NotFound(), HttpStatusCode.NotFound),
            (static _ => new CollectionMutationOutcome.Conflict(), HttpStatusCode.Conflict)
        };
        foreach (var (outcome, status) in refusals)
        {
            using var host = ChangingHost(outcome: outcome);
            using var client = host.CreateClient();
            var browser = await host.CreateBrowserAsync(client, Cancellation);
            using var running = Activity(host).Begin(CollectionTransportTestHost.SessionUserId);
            responses.Add((await SendBrowserAsync(browser, "POST", BrowserCards, CardBody), status));
            responses.Add((await SendBrowserAsync(browser, "PATCH", $"{BrowserCards}/{CardId}", CardBody), status));
            if (status != HttpStatusCode.BadRequest)
            {
                responses.Add((await SendBrowserAsync(browser, "DELETE", $"{BrowserCards}/{CardId}"), status));
            }
        }

        using (var host = ChangingHost(CollectionState.Absent))
        {
            using var client = host.CreateClient();
            var browser = await host.CreateBrowserAsync(client, Cancellation);
            using var running = Activity(host).Begin(CollectionTransportTestHost.SessionUserId);
            foreach (var (response, _) in await ChangesAsync(browser))
            {
                responses.Add((response, HttpStatusCode.ServiceUnavailable));
            }
        }

        AssertNone(responses);
    }

    /// <summary>The four browser changes and the success status each answers on the changing host.</summary>
    private static async Task<List<(HttpResponseMessage Response, HttpStatusCode Status)>> ChangesAsync(AccountBrowser browser) =>
    [
        (await SendBrowserAsync(browser, "POST", BrowserCards, CardBody), HttpStatusCode.Created),
        (await SendBrowserAsync(browser, "PATCH", $"{BrowserCards}/{CardId}", CardBody), HttpStatusCode.OK),
        (await SendBrowserAsync(browser, "DELETE", $"{BrowserCards}/{CardId}"), HttpStatusCode.NoContent),
        (await SendBrowserAsync(browser, "POST", UndoAdd, UndoBody), HttpStatusCode.OK)
    ];

    private static void AssertNone(List<(HttpResponseMessage Response, HttpStatusCode Status)> responses)
    {
        foreach (var (response, status) in responses)
        {
            using (response)
            {
                Assert.True(status == response.StatusCode, $"{response.RequestMessage?.Method} {response.RequestMessage?.RequestUri}: {response.StatusCode}");
                Assert.False(response.Headers.Contains(Header), $"{response.RequestMessage?.Method} {response.RequestMessage?.RequestUri}");
            }
        }
    }
}
