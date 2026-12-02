using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using Grimoire.Server.Features.Accounts.Internal.Authorization;
using Grimoire.Server.Features.Accounts.Internal.Provider;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.Http;
using Grimoire.Server.Features.Catalog.Internal.Persistence;
using Grimoire.Server.Features.Catalog.Internal.Reading;
using Grimoire.Server.Features.Catalog.Internal.Rules;
using Grimoire.Server.IntegrationTests.Accounts;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OpenIddict.Abstractions;

namespace Grimoire.Server.IntegrationTests.Catalog;

/// <summary>
/// A host for the catalog transports with no database: a readiness double, a recording
/// readiness invalidation, a recording read service, a recording locale resolver, the in-memory session store with the gate
/// held open, and a validation-scheme stand-in that authenticates
/// <c>Bearer test-scopes:&lt;scopes&gt;</c> and resolves its user without a database.
/// </summary>
internal sealed class CatalogTransportTestHost : IDisposable
{
    public static readonly Guid SessionUserId = Guid.Parse("40000000-0000-0000-0000-000000000001");

    private CatalogTransportTestHost(
        GrimoireWebApplicationFactory factory,
        FakeCatalogReadiness readiness,
        RecordingReadinessInvalidation invalidations,
        RecordingCatalogReadService reads,
        RecordingDisplayLocaleResolver locales)
    {
        Factory = factory;
        Readiness = readiness;
        Invalidations = invalidations;
        Reads = reads;
        Locales = locales;
    }

    public GrimoireWebApplicationFactory Factory { get; }

    public FakeCatalogReadiness Readiness { get; }

    public RecordingReadinessInvalidation Invalidations { get; }

    public RecordingCatalogReadService Reads { get; }

    public RecordingDisplayLocaleResolver Locales { get; }

    /// <param name="signedIn">Whether every cookie-free request carries the test session (saved locale <c>en-US</c>).</param>
    /// <param name="readiness">The readiness answer; available by default.</param>
    /// <param name="reads">The recording read service the endpoints call.</param>
    /// <param name="logs">An optional log capture.</param>
    /// <param name="productLocaleRule">Resolve the display locale with the production rule instead of always answering <c>en-GB</c>.</param>
    /// <param name="readService">A read service registered in place of <paramref name="reads"/>, such as the real one over a database.</param>
    /// <param name="bearerLocale">The saved locale of the test bearer user.</param>
    /// <param name="configureServices">Registrations made after the host's own, such as the rules support card reads, facts stream, or manifest.</param>
    /// <param name="settings">Host settings, such as <c>Catalog:SeedDirectory</c>.</param>
    /// <param name="readsSeedSupportManifest">Keep the production support manifest loader, which reads the seed directory's manifest.</param>
    public static CatalogTransportTestHost Create(
        bool signedIn,
        FakeCatalogReadiness? readiness = null,
        RecordingCatalogReadService? reads = null,
        ILoggerProvider? logs = null,
        bool productLocaleRule = false,
        ICatalogReadService? readService = null,
        string bearerLocale = TestBearerHandler.DefaultLocale,
        Action<IServiceCollection>? configureServices = null,
        IReadOnlyDictionary<string, string?>? settings = null,
        bool readsSeedSupportManifest = false)
    {
        readiness ??= new FakeCatalogReadiness(CatalogState.Available);
        reads ??= new RecordingCatalogReadService();
        var locales = new RecordingDisplayLocaleResolver { UseProductRule = productLocaleRule };
        var invalidations = new RecordingReadinessInvalidation();
        var factory = GrimoireWebApplicationFactory.Unreachable(settings, configure: builder =>
        {
            builder.UseEnvironment(Environments.Development);
            if (logs is not null)
            {
                builder.ConfigureLogging(logging => logging.AddProvider(logs));
            }

            builder.ConfigureTestServices(services =>
            {
                services.AddSingleton<ICatalogReadiness>(readiness);
                services.AddSingleton<ICatalogReadinessInvalidation>(invalidations);
                services.AddSingleton<ICatalogReadService>(readService ?? reads);
                services.AddSingleton(new TestBearerUserLocale(bearerLocale));
                services.AddSingleton<IDisplayLocaleResolver>(locales);
                services.Configure<AuthenticationOptions>(options =>
                    options.SchemeMap[ProviderDefaults.ValidationScheme].HandlerType = typeof(TestBearerHandler));

                var store = new InMemoryBrowserSessionStore();
                if (signedIn)
                {
                    var cookie = AccountTestHosts.AddSignedInTestSession(
                        services,
                        store,
                        SessionUserId,
                        "reader@example.test");
                    AccountTestHosts.InjectSessionCookie(services, new SessionCookieHolder { Value = cookie });
                }
                else
                {
                    AccountTestHosts.AddInMemorySessions(services, store);
                }

                configureServices?.Invoke(services);
            });
        });
        factory.ReadsSeedSupportManifest = readsSeedSupportManifest;

        return new CatalogTransportTestHost(factory, readiness, invalidations, reads, locales);
    }

    public HttpClient CreateClient()
    {
        return Factory.CreateRawClient();
    }

    public void Dispose()
    {
        Factory.Dispose();
    }
}

/// <summary>A fixed readiness answer that counts how often it is asked.</summary>
internal sealed class FakeCatalogReadiness(CatalogState state, string reason = "catalog_available") : ICatalogReadiness
{
    private int calls;

    public int Calls => Volatile.Read(ref calls);

    public ValueTask<CatalogReadinessSnapshot> GetAsync(CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref calls);
        var available = state == CatalogState.Available;
        return ValueTask.FromResult(new CatalogReadinessSnapshot(state, reason, available, available));
    }
}

/// <summary>Counts readiness invalidations.</summary>
internal sealed class RecordingReadinessInvalidation : ICatalogReadinessInvalidation
{
    private int calls;

    public int Calls => Volatile.Read(ref calls);

    public void Invalidate()
    {
        Interlocked.Increment(ref calls);
    }
}

/// <summary>Records what the endpoints pass the read service, and answers from <see cref="CatalogRepresentationSamples"/> or nothing.</summary>
internal sealed class RecordingCatalogReadService : ICatalogReadService
{
    private int calls;

    /// <summary>Answer every read with a sample; otherwise empty or not found, as the stub does.</summary>
    public bool ReturnSamples { get; init; }

    /// <summary>Throw this from every read.</summary>
    public Exception? Failure { get; init; }

    public int Calls => Volatile.Read(ref calls);

    public CatalogSearchRequest? LastSearch { get; private set; }

    public CatalogIdentifier? LastIdentifier { get; private set; }

    public string? LastLocale { get; private set; }

    public Task<CatalogSearchResponse> SearchAsync(CatalogSearchRequest request, string displayLocale, CancellationToken cancellationToken)
    {
        Record(displayLocale);
        LastSearch = request;
        return Task.FromResult(ReturnSamples
            ? CatalogRepresentationSamples.SearchResponse(request)
            : new CatalogSearchResponse([], new CatalogSearchMeta(request.Page, CatalogSearchRequest.PageSize, 0, 1, false, null, request.Mode)));
    }

    public Task<CatalogOracleCardDetail?> GetCardAsync(CatalogIdentifier cardId, string displayLocale, CancellationToken cancellationToken)
    {
        Record(displayLocale);
        LastIdentifier = cardId;
        return Task.FromResult(ReturnSamples ? CatalogRepresentationSamples.CardDetail() : null);
    }

    public Task<CatalogGroupedPrints?> GetGroupedPrintsAsync(CatalogIdentifier cardId, string displayLocale, CancellationToken cancellationToken)
    {
        Record(displayLocale);
        LastIdentifier = cardId;
        return Task.FromResult(ReturnSamples ? CatalogRepresentationSamples.GroupedPrints() : null);
    }

    public Task<CatalogIndividualPrint?> GetPrintAsync(CatalogIdentifier printId, string displayLocale, CancellationToken cancellationToken)
    {
        Record(displayLocale);
        LastIdentifier = printId;
        return Task.FromResult(ReturnSamples ? CatalogRepresentationSamples.IndividualPrint() : null);
    }

    public Task<CatalogFilterOptions> GetFilterOptionsAsync(string displayLocale, CancellationToken cancellationToken)
    {
        Record(displayLocale);
        return Task.FromResult(ReturnSamples ? CatalogRepresentationSamples.FilterOptions() : new CatalogFilterOptions([], [], []));
    }

    private void Record(string displayLocale)
    {
        Interlocked.Increment(ref calls);
        LastLocale = displayLocale;
        if (Failure is not null)
        {
            throw Failure;
        }
    }
}

/// <summary>
/// Records the resolver inputs and answers en-GB, so a test can see the answer reach the
/// read; with <see cref="UseProductRule"/> it answers with the production rule instead.
/// </summary>
internal sealed class RecordingDisplayLocaleResolver : IDisplayLocaleResolver
{
    public bool UseProductRule { get; init; }

    public (string? Saved, string? AcceptLanguage)? LastInput { get; private set; }

    public string Resolve(string? savedLocale, string? acceptLanguage)
    {
        LastInput = (savedLocale, acceptLanguage);
        return UseProductRule
            ? DisplayLocaleProductRule.Resolve(savedLocale, acceptLanguage)
            : DisplayLocales.EnglishGreatBritain;
    }
}

/// <summary>The saved locale <see cref="TestBearerHandler"/> gives its bearer user.</summary>
internal sealed record TestBearerUserLocale(string Locale);

/// <summary>
/// Stands in for the OpenIddict validation scheme: <c>Bearer test-scopes:a b</c>
/// authenticates a user granted scopes <c>a</c> and <c>b</c>, and records the resolved
/// bearer user so no database is read. Any other header is no result. The user's saved
/// locale comes from a registered <see cref="TestBearerUserLocale"/>, <c>en-GB</c> by default.
/// </summary>
internal sealed class TestBearerHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string Prefix = "test-scopes:";
    public const string DefaultLocale = "en-GB";
    public static readonly Guid UserId = Guid.Parse("50000000-0000-0000-0000-000000000001");

    public static string Token(params string[] scopes) => Prefix + string.Join(' ', scopes);

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var header = Request.Headers.Authorization.ToString();
        const string bearer = "Bearer ";
        if (!header.StartsWith(bearer + Prefix, StringComparison.Ordinal))
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        var scopes = header[(bearer.Length + Prefix.Length)..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var identity = new ClaimsIdentity(Scheme.Name);
        identity.AddClaim(new Claim(OpenIddictConstants.Claims.Subject, UserId.ToString()));
        var principal = new ClaimsPrincipal(identity);
        principal.SetScopes(scopes);
        var locale = Context.RequestServices.GetService<TestBearerUserLocale>()?.Locale ?? DefaultLocale;
        Context.Features.Set(new BearerUserFeature(new RequestUser(UserId, false, "free", locale), principal));
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name)));
    }
}

/// <summary>Representative wire values: every record, both symbol-token shapes, a decimal with its scale.</summary>
internal static class CatalogRepresentationSamples
{
    public static readonly Guid CardId = Guid.Parse("20000000-0000-0000-0000-000000000001");
    public static readonly Guid PrintId = Guid.Parse("30000000-0000-0000-0000-000000000001");
    public static readonly Guid VariationId = Guid.Parse("30000000-0000-0000-0000-000000000002");

    public static CatalogSymbolToken KnownSymbol() => new CatalogKnownSymbolToken(
        "{W}",
        "https://svgs.example.test/W.svg",
        "one white mana",
        RepresentsMana: true,
        Cmc: 1,
        AppearsInManaCosts: true,
        Colors: ["W"],
        Funny: false,
        GathererAlternates: null,
        Hybrid: false,
        LooseVariant: null,
        ManaValue: 1,
        Object: "card_symbol",
        Phyrexian: false,
        Transposable: false);

    public static CatalogSymbolToken UnknownSymbol() => CatalogSymbolToken.Unknown("{Z}");

    public static CatalogSearchResponse SearchResponse(CatalogSearchRequest request) => new(
        [
            new CatalogOracleCardSummary
            {
                Id = CardId,
                Name = "Sample Card",
                FaceNames = ["Sample Card"],
                PrintCount = 2,
                StandardFamilyPrintCount = 1,
                FeaturedPrintId = PrintId,
                DisplayPrintId = PrintId,
                DisplayPrint = IndividualPrint(),
                ImageUri = "https://cards.example.test/normal.jpg",
                ThumbnailUri = null,
                ScryfallUri = null,
                ManaCost = "{W}{Z}",
                ManaSymbols = [KnownSymbol(), UnknownSymbol()],
                TypeLine = "Creature — Sample",
                OracleText = "{W}: Gain 1 life.\n\nDraw.",
                OracleTextSegments = Segments(),
                OracleTextLines = Lines(),
                Keywords = [],
                ColorIdentity = ["W"],
                ColorIdentitySymbols = [KnownSymbol()],
                ReleasedAt = new DateOnly(2024, 2, 9),
                ReleasedAtDisplay = "Feb 9, 2024",
                IsReleased = true,
                ReleaseStatus = CatalogReleaseStatus.Released,
                FaceCount = 1,
                CardFaces = [Face()]
            }
        ],
        new CatalogSearchMeta(request.Page, CatalogSearchRequest.PageSize, 21, 2, request.Page < 2, request.Page < 2 ? request.Page + 1 : null, request.Mode));

    public static CatalogOracleCardDetail CardDetail() => new()
    {
        Id = CardId,
        Name = "Sample Card",
        FaceNames = ["Sample Card"],
        PrintCount = 2,
        StandardFamilyPrintCount = 1,
        FeaturedPrintId = null,
        ImageUri = null,
        ThumbnailUri = null,
        ScryfallUri = "https://scryfall.example.test/card",
        ManaCost = null,
        ManaSymbols = [],
        TypeLine = null,
        OracleText = "",
        OracleTextSegments = [],
        OracleTextLines = [],
        Keywords = ["Flying"],
        ColorIdentity = [],
        ColorIdentitySymbols = [],
        ReleasedAt = null,
        ReleasedAtDisplay = null,
        IsReleased = false,
        ReleaseStatus = CatalogReleaseStatus.Preview,
        Legalities = [new CatalogLegalityRow("standard", "Standard", "legal", "Legal")],
        FaceCount = 1,
        CardFaces = [Face()],
        Payload = Payload(),
        CatalogDataAsOf = new DateTimeOffset(2026, 6, 14, 23, 30, 0, TimeSpan.Zero),
        CatalogDataAsOfDisplay = "Jun 14, 2026"
    };

    public static CatalogGroupedPrints GroupedPrints() => new(
        CardId,
        PrintId,
        [new CatalogPrintFamily(PrintId, IndividualPrint(), [IndividualPrint() with { Id = VariationId, IsVariation = true, VariationOfPrintId = PrintId, VariationRootPrintId = PrintId }])],
        [IndividualPrint() with { IsSpecialPrint = true, TreatmentLabels = ["Showcase"] }]);

    public static CatalogFilterOptions FilterOptions() => new(
        [new CatalogSetFilterOption("NEO", "Kamigawa: Neon Dynasty", null, new DateOnly(2022, 2, 18))],
        ["common", "rare"],
        ["creature"]);

    public static CatalogIndividualPrint IndividualPrint() => new()
    {
        Id = PrintId,
        OracleCardId = CardId,
        Name = "Sample Card",
        FaceNames = ["Sample Card"],
        SetCode = "NEO",
        SetName = "Kamigawa: Neon Dynasty",
        CollectorNumber = "1",
        ReleasedAt = new DateOnly(2022, 2, 18),
        ReleasedAtDisplay = "Feb 18, 2022",
        SetType = "expansion",
        ParentSetCode = null,
        StandardReleaseRootCode = "NEO",
        TypeLine = "Creature — Sample",
        ManaCost = "{W}",
        ManaSymbols = [KnownSymbol()],
        ColorIdentitySymbols = [KnownSymbol()],
        ThumbnailUri = null,
        Layout = "normal",
        Rarity = "rare",
        Prices = new CatalogPrices(1.50m, null, null, 0.90m, null, 0.02m),
        PricesDisplay = new CatalogPricesDisplay(Usd: "$1.50"),
        AvailableFinishes = ["nonfoil", "foil"],
        ImageUri = "https://cards.example.test/normal.jpg",
        IconSvgUri = null,
        ScryfallUri = null,
        IsReleased = true,
        ReleaseStatus = CatalogReleaseStatus.Released,
        IsStandardFamilyPrint = true,
        IsVariation = false,
        VariationOfPrintId = null,
        VariationRootPrintId = null,
        IsSpecialPrint = false,
        TreatmentLabels = [],
        PrintedText = null,
        FlavorText = "A sample.",
        FaceCount = 1,
        CardFaces = [Face()],
        PurchaseLinks = new Dictionary<string, string>(StringComparer.Ordinal) { ["tcgplayer"] = "https://shop.example.test/1" },
        Payload = Payload()
    };

    private static CatalogCardFace Face() => new()
    {
        Index = 0,
        Name = "Sample Card",
        ManaCost = "{W}",
        ManaSymbols = [KnownSymbol()],
        TypeLine = "Creature — Sample",
        OracleText = "{W}: Gain 1 life.\n\nDraw.",
        OracleTextLines = Lines(),
        OracleTextSegments = Segments(),
        ImageUri = null,
        ModalImageUri = null,
        ThumbnailUri = null
    };

    private static IReadOnlyList<CatalogOracleTextLine> Lines() =>
    [
        new(false, "{W}: Gain 1 life.", [CatalogOracleTextSegment.ForSymbol(KnownSymbol()), CatalogOracleTextSegment.ForText(": Gain 1 life.")]),
        new(true, "", []),
        new(false, "Draw.", [CatalogOracleTextSegment.ForText("Draw.")])
    ];

    private static IReadOnlyList<IReadOnlyList<CatalogOracleTextSegment>> Segments() =>
    [
        [CatalogOracleTextSegment.ForSymbol(KnownSymbol()), CatalogOracleTextSegment.ForText(": Gain 1 life.")],
        [],
        [CatalogOracleTextSegment.ForSymbol(UnknownSymbol()), CatalogOracleTextSegment.ForText("Draw.")]
    ];

    private static JsonElement Payload()
    {
        using var document = JsonDocument.Parse("""{"object":"card","prices":{"usd":"1.50"},"nested":[1,null]}""");
        return document.RootElement.Clone();
    }
}
