using Grimoire.Server.Features.Accounts.Internal.Provider;
using Grimoire.Server.Features.Accounts.Internal.Sessions;
using Grimoire.Server.Features.Decks.Contracts;
using Grimoire.Server.Features.Decks.Internal.Construction;
using Grimoire.Server.Features.Decks.Internal.Http;
using Grimoire.Server.Features.Decks.Internal.Import.Preview;
using Grimoire.Server.Features.Decks.Internal.Persistence;
using Grimoire.Server.IntegrationTests.Accounts;
using Grimoire.Server.IntegrationTests.Catalog;
using Grimoire.Server.IntegrationTests.Diagnostics;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Template;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Grimoire.Server.IntegrationTests.Decks.Http;

/// <summary>
/// A host for <c>/app-api/decks/**</c> with no database: the real pipeline (identity gate,
/// authentication, the session policy, request protection, Problem Details, request
/// diagnostics) over a deck-gate double and <see cref="InMemoryDeckServices"/> standing in for
/// lane S's services. Two signed-in users share it, so ownership is exercised through their
/// sessions; the catalog transport tests' bearer stand-in authenticates
/// <c>Bearer test-scopes:&lt;scopes&gt;</c>.
/// <para>
/// The decks module maps no route until the orchestrator wires it, so
/// <see cref="DeckRouteStartupFilter"/> maps <see cref="DeckEndpoints.Map"/> into its own route
/// table and sets the matched endpoint before the application's routing runs, the way the
/// bearer policy probes do. Routing then keeps it, and the application's own middleware and
/// the endpoint's filters decide exactly as for a mapped route.
/// </para>
/// </summary>
internal sealed class DeckTransportTestHost : IDisposable
{
    public static readonly Guid OwnerId = Guid.Parse("40000000-0000-0000-0000-0000000000d1");
    public static readonly Guid OtherUserId = Guid.Parse("40000000-0000-0000-0000-0000000000d2");

    private const string ApplicationCategory = "Grimoire";
    private const string DoublesCategory = "Grimoire.Server.Features.Decks";

    private DeckTransportTestHost(
        GrimoireWebApplicationFactory factory,
        FakeDecksAvailabilityGate gate,
        InMemoryDeckServices services,
        IReadOnlyDictionary<Guid, string> cookies)
    {
        Factory = factory;
        Gate = gate;
        Services = services;
        Cookies = cookies;
    }

    public GrimoireWebApplicationFactory Factory { get; }

    public FakeDecksAvailabilityGate Gate { get; }

    public InMemoryDeckServices Services { get; }

    private IReadOnlyDictionary<Guid, string> Cookies { get; }

    /// <param name="state">The deck state the gate answers.</param>
    /// <param name="logs">An optional log capture.</param>
    /// <param name="applicationLevel">
    /// The lowest level the capture receives from <c>Grimoire</c> categories. Every other
    /// category keeps the application's own filters, so the capture sees what production logs.
    /// </param>
    public static DeckTransportTestHost Create(
        DecksState state = DecksState.Available,
        TestLogCollectorProvider? logs = null,
        LogLevel applicationLevel = LogLevel.Information)
    {
        var gate = new FakeDecksAvailabilityGate(state);
        var services = new InMemoryDeckServices();
        var cookies = new Dictionary<Guid, string>();
        var factory = GrimoireWebApplicationFactory.Unreachable(configure: builder =>
        {
            builder.UseEnvironment(Environments.Development);
            if (logs is not null)
            {
                builder.ConfigureLogging(logging =>
                {
                    logging.AddProvider(logs);
                    logging.AddFilter<TestLogCollectorProvider>(ApplicationCategory, applicationLevel);
                });
            }

            builder.ConfigureTestServices(collection =>
            {
                collection.AddSingleton<IDecksAvailabilityGate>(gate);
                collection.AddSingleton(services);
                collection.AddSingleton<IDeckWorkspaceReader>(services);
                collection.AddSingleton<IDeckConstructionService>(services);
                collection.AddSingleton<IDeckImportService>(services);
                collection.AddSingleton<IStartupFilter, DeckRouteStartupFilter>();
                collection.Configure<AuthenticationOptions>(options =>
                    options.SchemeMap[ProviderDefaults.ValidationScheme].HandlerType = typeof(TestBearerHandler));

                var store = new InMemoryBrowserSessionStore();
                var protection = AccountTestHosts.AddInMemorySessions(collection, store);
                foreach (var (userId, email) in new[] { (OwnerId, "owner@example.test"), (OtherUserId, "other@example.test") })
                {
                    store.Add(userId, email, out var key);
                    cookies[userId] = WebEncoders.Base64UrlEncode(
                        protection.CreateProtector(AccountSessionDefaults.ProtectorPurpose).Protect(key));
                }
            });
        });

        // Building the host runs the service configuration, which mints the cookies; the
        // doubles then log through the host's own logger factory, as lane S's services will.
        var loggers = factory.Services.GetRequiredService<ILoggerFactory>();
        gate.Logger = loggers.CreateLogger(DoublesCategory);
        services.Logger = loggers.CreateLogger(DoublesCategory);
        return new DeckTransportTestHost(factory, gate, services, cookies);
    }

    public HttpClient CreateClient() => Factory.CreateRawClient();

    /// <summary>A browser signed in as <paramref name="userId"/>, with its antiforgery token and expected user.</summary>
    public async Task<AccountBrowser> CreateBrowserAsync(HttpClient client, Guid userId, CancellationToken cancellationToken)
    {
        var browser = new AccountBrowser(client);
        browser.Cookies[AccountTestHosts.SessionCookie] = Cookies[userId];
        await browser.FetchAntiforgeryAsync(cancellationToken);
        browser.ExpectedUser = userId;
        return browser;
    }

    /// <summary>A browser signed in as <see cref="OwnerId"/>.</summary>
    public Task<AccountBrowser> CreateBrowserAsync(HttpClient client, CancellationToken cancellationToken) =>
        CreateBrowserAsync(client, OwnerId, cancellationToken);

    /// <summary>The deck endpoints as the test host maps them, built against the host's services.</summary>
    public IReadOnlyList<RouteEndpoint> Endpoints() =>
        DeckRouteStartupFilter.Build(Factory.Services);

    public void Dispose()
    {
        Factory.Dispose();
    }
}

/// <summary>
/// Maps <see cref="DeckEndpoints"/> into a private route table and, before the application's
/// routing runs, sets the matching endpoint and its route values on the request. A request
/// that matches no deck route, or matches a path with another method, passes on untouched.
/// </summary>
internal sealed class DeckRouteStartupFilter : IStartupFilter
{
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next)
    {
        return app =>
        {
            var endpoints = Build(app.ApplicationServices)
                .Select(static endpoint => (
                    Endpoint: endpoint,
                    Matcher: new TemplateMatcher(new RouteTemplate(endpoint.RoutePattern), new RouteValueDictionary()),
                    Methods: endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? []))
                .ToArray();
            app.Use((context, nextMiddleware) =>
            {
                foreach (var (endpoint, matcher, methods) in endpoints)
                {
                    var values = new RouteValueDictionary();
                    if (methods.Contains(context.Request.Method, StringComparer.OrdinalIgnoreCase) &&
                        matcher.TryMatch(context.Request.Path, values))
                    {
                        context.Request.RouteValues = values;
                        context.SetEndpoint(endpoint);
                        break;
                    }
                }

                return nextMiddleware(context);
            });
            next(app);
        };
    }

    public static IReadOnlyList<RouteEndpoint> Build(IServiceProvider services)
    {
        var builder = new RouteTable(services);
        DeckEndpoints.Map(builder);
        return [.. builder.DataSources.SelectMany(static source => source.Endpoints).OfType<RouteEndpoint>()];
    }

    private sealed class RouteTable(IServiceProvider services) : IEndpointRouteBuilder
    {
        public IServiceProvider ServiceProvider { get; } = services;

        public ICollection<EndpointDataSource> DataSources { get; } = [];

        public IApplicationBuilder CreateApplicationBuilder() => new ApplicationBuilder(ServiceProvider);
    }
}
