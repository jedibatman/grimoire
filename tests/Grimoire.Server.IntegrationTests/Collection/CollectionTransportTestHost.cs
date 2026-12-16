using System.Text.Json;
using Grimoire.Server.Features.Accounts.Internal.Provider;
using Grimoire.Server.Features.Collection.Contracts;
using Grimoire.Server.Features.Collection.Internal.Mutation;
using Grimoire.Server.Features.Collection.Internal.Persistence;
using Grimoire.Server.Features.Collection.Internal.Portability;
using Grimoire.Server.Features.Collection.Internal.Reading;
using Grimoire.Server.IntegrationTests.Accounts;
using Grimoire.Server.IntegrationTests.Catalog;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Grimoire.Server.IntegrationTests.Collection;

/// <summary>
/// A host for the collection transports with no database: a collection-state double that
/// counts its calls, a recording mutation service (or the stub mutation service), a recording
/// export pipeline that writes a fixed file, the in-memory
/// session store with the gate held open, and the catalog transport tests' bearer stand-in
/// that authenticates <c>Bearer test-scopes:&lt;scopes&gt;</c>.
/// </summary>
internal sealed class CollectionTransportTestHost : IDisposable
{
    public static readonly Guid SessionUserId = Guid.Parse("40000000-0000-0000-0000-000000000002");

    private CollectionTransportTestHost(
        GrimoireWebApplicationFactory factory,
        FakeCollectionStateProbe probe,
        RecordingCollectionMutationService mutations,
        ScriptedCollectionSearchReads searchReads,
        ScriptedCollectionOwnedCountReads ownedCounts,
        RecordingCollectionAddUndo undo,
        RecordingCollectionExportPipeline exports,
        string sessionCookie)
    {
        Factory = factory;
        Probe = probe;
        Mutations = mutations;
        SearchReads = searchReads;
        OwnedCounts = ownedCounts;
        Undo = undo;
        Exports = exports;
        SessionCookie = sessionCookie;
    }

    public GrimoireWebApplicationFactory Factory { get; }

    public FakeCollectionStateProbe Probe { get; }

    public RecordingCollectionMutationService Mutations { get; }

    /// <summary>The default search reads, registered unless a test passes its own; they answer no groups.</summary>
    public ScriptedCollectionSearchReads SearchReads { get; }

    /// <summary>The default owned count reads, registered unless a test passes its own; they answer zero copies.</summary>
    public ScriptedCollectionOwnedCountReads OwnedCounts { get; }

    /// <summary>The default add undo, registered unless a test passes its own; it removes nothing and counts every identifier missing.</summary>
    public RecordingCollectionAddUndo Undo { get; }

    /// <summary>The export pipeline, registered in place of the production one; no in-memory export reaches the database.</summary>
    public RecordingCollectionExportPipeline Exports { get; }

    /// <summary>The cookie value of the signed-in test session.</summary>
    public string SessionCookie { get; }

    /// <param name="state">The collection state the probe answers.</param>
    /// <param name="logs">An optional log capture.</param>
    /// <param name="reads">A read service double to register instead of the production one.</param>
    /// <param name="mutationService">A mutation service double to register instead of the recording service.</param>
    /// <param name="bearerLocale">The saved locale of the bearer test user.</param>
    /// <param name="searchReads">A search reads double to register instead of the scripted one.</param>
    /// <param name="ownedCountReads">An owned count reads double to register instead of the scripted one.</param>
    /// <param name="undo">An add undo double to register instead of the recording one.</param>
    public static CollectionTransportTestHost Create(
        CollectionState state = CollectionState.Available,
        ILoggerProvider? logs = null,
        ICollectionReadService? reads = null,
        ICollectionMutationService? mutationService = null,
        string bearerLocale = TestBearerHandler.DefaultLocale,
        ICollectionSearchReads? searchReads = null,
        ICollectionOwnedCountReads? ownedCountReads = null,
        ICollectionAddUndo? undo = null)
    {
        var probe = new FakeCollectionStateProbe(state);
        var mutations = new RecordingCollectionMutationService();
        var scriptedSearch = new ScriptedCollectionSearchReads();
        var scriptedCounts = new ScriptedCollectionOwnedCountReads();
        var recordingUndo = new RecordingCollectionAddUndo();
        var exports = new RecordingCollectionExportPipeline();
        var holder = new SessionCookieHolder();
        var factory = GrimoireWebApplicationFactory.Unreachable(configure: builder =>
        {
            builder.UseEnvironment(Environments.Development);
            if (logs is not null)
            {
                builder.ConfigureLogging(logging => logging.AddProvider(logs));
            }

            builder.ConfigureTestServices(services =>
            {
                services.AddSingleton<ICollectionStateProbe>(probe);
                if (mutationService is not null)
                {
                    services.AddSingleton(mutationService);
                }
                else
                {
                    services.AddSingleton<ICollectionMutationService>(mutations);
                }

                if (reads is not null)
                {
                    services.AddSingleton(reads);
                }

                // No in-memory test reaches the database through a lookup read or an undo.
                services.AddSingleton(searchReads ?? scriptedSearch);
                services.AddSingleton(ownedCountReads ?? scriptedCounts);
                services.AddSingleton(undo ?? recordingUndo);
                services.AddSingleton<ICollectionExportPipeline>(exports);

                services.AddSingleton(new TestBearerUserLocale(bearerLocale));
                services.Configure<AuthenticationOptions>(options =>
                    options.SchemeMap[ProviderDefaults.ValidationScheme].HandlerType = typeof(TestBearerHandler));
                holder.Value = AccountTestHosts.AddSignedInTestSession(
                    services,
                    new InMemoryBrowserSessionStore(),
                    SessionUserId,
                    "collector@example.test");
            });
        });

        // Building the host runs the service configuration, which fills the cookie.
        _ = factory.Services;
        return new CollectionTransportTestHost(factory, probe, mutations, scriptedSearch, scriptedCounts, recordingUndo, exports, holder.Value!);
    }

    public HttpClient CreateClient()
    {
        return Factory.CreateRawClient();
    }

    /// <summary>A browser signed in as <see cref="SessionUserId"/>, with its antiforgery token and expected user.</summary>
    public async Task<AccountBrowser> CreateBrowserAsync(HttpClient client, CancellationToken cancellationToken)
    {
        var browser = new AccountBrowser(client);
        browser.Cookies[AccountTestHosts.SessionCookie] = SessionCookie;
        await browser.FetchAntiforgeryAsync(cancellationToken);
        browser.ExpectedUser = SessionUserId;
        return browser;
    }

    public void Dispose()
    {
        Factory.Dispose();
    }
}

/// <summary>A fixed collection state that counts how often it is asked.</summary>
internal sealed class FakeCollectionStateProbe(CollectionState state) : ICollectionStateProbe
{
    private int calls;

    public int Calls => Volatile.Read(ref calls);

    public Task<CollectionStateResult> ObserveAsync(CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref calls);
        var reason = state switch
        {
            CollectionState.Available => "collection_available",
            CollectionState.Absent => "collection_shape_absent",
            _ => "collection_shape_incompatible"
        };
        return Task.FromResult(new CollectionStateResult(state, reason));
    }
}

/// <summary>Records what the endpoints pass the mutation service and answers as the stub mutation service does.</summary>
internal sealed class RecordingCollectionMutationService : ICollectionMutationService
{
    private int calls;

    public int Calls => Volatile.Read(ref calls);

    public JsonValueKind? LastCardKind { get; private set; }

    public Guid? LastCardId { get; private set; }

    public string? LastTransport { get; private set; }

    public Task<CollectionMutationOutcome> CreateAsync(
        Guid ownerId,
        JsonElement card,
        string transport,
        string displayLocale,
        CancellationToken cancellationToken)
    {
        Record(card.ValueKind, null, transport);
        return Task.FromResult<CollectionMutationOutcome>(new CollectionMutationOutcome.Conflict());
    }

    public Task<CollectionMutationOutcome> UpdateAsync(
        Guid ownerId,
        Guid cardId,
        JsonElement card,
        string transport,
        string displayLocale,
        CancellationToken cancellationToken)
    {
        Record(card.ValueKind, cardId, transport);
        return Task.FromResult<CollectionMutationOutcome>(new CollectionMutationOutcome.NotFound());
    }

    public Task<CollectionMutationOutcome> DeleteAsync(
        Guid ownerId,
        Guid cardId,
        string transport,
        CancellationToken cancellationToken)
    {
        Record(null, cardId, transport);
        return Task.FromResult<CollectionMutationOutcome>(new CollectionMutationOutcome.NotFound());
    }

    private void Record(JsonValueKind? kind, Guid? cardId, string transport)
    {
        Interlocked.Increment(ref calls);
        LastCardKind = kind;
        LastCardId = cardId;
        LastTransport = transport;
    }
}
