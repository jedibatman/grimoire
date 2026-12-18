using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Features.Accounts.Internal.Provider;
using Grimoire.Server.Features.Accounts.Internal.Sessions;
using Grimoire.Server.IntegrationTests.Accounts;
using Grimoire.Server.IntegrationTests.Catalog;
using Grimoire.Server.IntegrationTests.Catalog.Ingestion;
using Grimoire.Server.IntegrationTests.Collection.Import;
using Grimoire.Server.IntegrationTests.Diagnostics;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Grimoire.Server.IntegrationTests.Collection.Portability;

/// <summary>
/// The import and export routes through the whole web host over a migrated database, with one
/// owner signed in on both transports and the host's log captured: the ManaBox CSV import logs
/// the same events and fields through the moved routes as before the move and no backup event,
/// and one owner's collection exports the same bytes through the bearer and the browser route.
/// </summary>
[Collection(CollectionDomainPostgreSqlTestGroup.Name)]
public sealed partial class CollectionPortabilityHttpPostgreSqlTests(PostgreSqlFixture fixture)
{
    private const string CsvHeader =
        "Name,Set code,Set name,Collector number,Foil,Rarity,Quantity,ManaBox ID,Scryfall ID,Purchase price," +
        "Misprint,Altered,Signed,Condition,Language,Proxy,Purchase price currency,Added";

    private static readonly byte[] CsvFile = Encoding.UTF8.GetBytes(
        $"{CsvHeader}\n" +
        $"Lightning Bolt,LDG,Ledger,161,foil,rare,2,1,{CollectionTestDatabase.P1},1.00,false,false,false,near_mint,en,false,USD,x\n" +
        "Lightning Bolt,LDG,Ledger,162,foil,rare,1,2,,1.00,false,false,false,near_mint,en,false,USD,x\n");

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    /// <summary>One owner on both transports: the bearer stand-in's user, also signed in in the browser.</summary>
    private static Guid Owner => TestBearerHandler.UserId;

    /// <summary>
    /// A ManaBox CSV preview, a stale apply, and an apply through the moved routes log
    /// <c>1730</c>, <c>1732</c>, and <c>1731</c> with the fields the CSV import logged before the
    /// move, and, as before it, no <c>1710</c> to <c>1719</c> mutation event (those belong to the
    /// create, update, and delete routes); no request logs a <c>1752</c> to <c>1754</c> backup event.
    /// </summary>
    [Fact]
    public async Task TheCsvImportRoutesLogTheirEventsAndNoBackupEvent()
    {
        using var logs = new TestLogCollectorProvider();
        using var host = await PortabilityHost.CreateAsync(fixture, logs, Cancellation);
        await SeedCatalogAsync();
        var browser = await host.CreateBrowserAsync(Cancellation);
        await SyncedPreviewAsync(browser);
        var start = logs.Entries.Count;

        var preview = await OkAsync(await browser.SendAsync(CollectionImportRequests.PreviewRequest(browser, CsvFile), Cancellation));
        using (var stale = await browser.SendAsync(CollectionImportRequests.ApplyRequest(browser, CsvFile, new string('0', 64)), Cancellation))
        {
            Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        }

        await OkAsync(await browser.SendAsync(
            CollectionImportRequests.ApplyRequest(browser, CsvFile, preview.GetProperty("previewFingerprint").GetString()!),
            Cancellation));

        var window = logs.Entries.Skip(start).ToList();
        var imports = window.Where(static entry => entry.EventId.Id is >= 1730 and <= 1739).ToList();
        Assert.Equal([1730, 1732, 1731], imports.Select(static entry => entry.EventId.Id));
        Assert.Equal(
            ["traceId", "route", "outcome", "rowsRead", "importableRows", "skippedRows", "skippedCodes", "fileCodes", "elapsedMs"],
            Fields(imports[0]));
        Assert.Equal(
            ["traceId", "route", "outcome", "reason", "rowsRead", "importableRows", "skippedRows", "skippedCodes", "fileCodes", "elapsedMs"],
            Fields(imports[1]));
        Assert.Equal(
            ["traceId", "route", "outcome", "rowsRead", "importableRows", "skippedRows", "skippedCodes", "copiesAdded", "elapsedMs"],
            Fields(imports[2]));
        Assert.All(imports, static entry => Assert.Equal("collection_import", entry.Properties["route"]));
        Assert.Contains("outcome=complete rowsRead=2 importableRows=1 skippedRows=1", imports[0].Message, StringComparison.Ordinal);
        Assert.Contains("outcome=stale reason=preview_fingerprint", imports[1].Message, StringComparison.Ordinal);
        Assert.Contains("outcome=committed", imports[2].Message, StringComparison.Ordinal);
        Assert.Contains("copiesAdded=2", imports[2].Message, StringComparison.Ordinal);
        Assert.DoesNotContain(window, static entry => entry.EventId.Id is >= 1710 and <= 1719);
        Assert.DoesNotContain(logs.Entries, static entry => entry.EventId.Id is >= 1752 and <= 1754);
        Assert.Equal(2, await host.CopyCountAsync(Cancellation));
    }

    /// <summary>
    /// One owner's collection, a linked copy with notes, two of another finish, an unlinked
    /// copy of finish <c>unknown</c>, and another game's copy, exports the same bytes through
    /// <c>/api/v1/collection/export/{format}</c> and <c>/app-api/collection/export/{format}</c>,
    /// the backup's <c>exported_at</c> aside when the two requests fall in different seconds.
    /// </summary>
    [Theory]
    [InlineData("grimoire-backup")]
    [InlineData("manabox-csv")]
    public async Task OneOwnersCollectionExportsTheSameBytesOnBothTransports(string format)
    {
        using var host = await PortabilityHost.CreateAsync(fixture, logs: null, Cancellation);
        await SeedCatalogAsync();
        await host.ExecuteAsync(
            $"""
            INSERT INTO public.cards (id, game, name, set_code, collector_number, quantity, finish, condition, notes,
                                      catalog_print_id, user_id, inserted_at, updated_at)
            VALUES
                ('0c0c0002-0000-4000-8000-000000000001', 'mtg', 'Lightning Bolt', 'LDG', '161', 1, 'foil', 'light_played',
                 'binder page 3', '{CollectionTestDatabase.P1}', '{Owner}', '2026-03-01 08:00:00', '2026-04-01 09:00:00'),
                ('0c0c0002-0000-4000-8000-000000000002', 'mtg', 'Lightning Bolt', 'LDG', '161', 1, 'nonfoil', 'near_mint',
                 NULL, '{CollectionTestDatabase.P1}', '{Owner}', '2026-03-02 08:00:00', '2026-03-02 08:00:00'),
                ('0c0c0002-0000-4000-8000-000000000003', 'mtg', 'Lightning Bolt', 'LDG', '161', 1, 'nonfoil', 'near_mint',
                 NULL, '{CollectionTestDatabase.P1}', '{Owner}', '2026-03-02 08:00:01', '2026-03-02 08:00:01'),
                ('0c0c0002-0000-4000-8000-000000000004', 'mtg', 'Lightning Bolt', 'LDG', '162', 1, 'unknown', 'near_mint',
                 NULL, NULL, '{Owner}', '2026-03-03 08:00:00', '2026-03-03 08:00:00'),
                ('0c0c0002-0000-4000-8000-000000000005', 'other', 'Pika', NULL, NULL, 1, 'nonfoil', 'damaged',
                 'trade', NULL, '{Owner}', '2026-03-04 08:00:00', '2026-03-04 08:00:00')
            """,
            Cancellation);
        var browser = await host.CreateBrowserAsync(Cancellation);

        using var bearerRequest = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/collection/export/{format}");
        bearerRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", TestBearerHandler.Token(ApiScopes.CardsRead));
        using var bearer = await host.Client.SendAsync(bearerRequest, Cancellation);
        using var session = await browser.SendAsync(new HttpRequestMessage(HttpMethod.Get, $"/app-api/collection/export/{format}"), Cancellation);

        Assert.Equal(HttpStatusCode.OK, bearer.StatusCode);
        Assert.Equal(HttpStatusCode.OK, session.StatusCode);
        var bearerText = await bearer.Content.ReadAsStringAsync(Cancellation);
        var sessionText = await session.Content.ReadAsStringAsync(Cancellation);
        Assert.Contains("Lightning Bolt", bearerText, StringComparison.Ordinal);
        Assert.Equal(WithoutExportedAt(bearerText), WithoutExportedAt(sessionText));
    }

    [GeneratedRegex("\"exported_at\":\"[^\"]*\"")]
    private static partial Regex ExportedAt();

    /// <summary>The text with the backup header's <c>exported_at</c> value blanked; a CSV has none.</summary>
    private static string WithoutExportedAt(string text) => ExportedAt().Replace(text, "\"exported_at\":\"\"");

    /// <summary>An event's field names in template order, without the template itself.</summary>
    private static string[] Fields(CapturedLogEntry entry) =>
        [.. entry.Properties.Keys.Where(static key => key != "{OriginalFormat}")];

    /// <summary>Previews until the host has observed the seeded catalog; 30 seconds covers a slow runner.</summary>
    private static async Task SyncedPreviewAsync(AccountBrowser browser)
    {
        for (var attempt = 0; attempt < 300; attempt++)
        {
            var preview = await OkAsync(await browser.SendAsync(CollectionImportRequests.PreviewRequest(browser, CsvFile), Cancellation));
            if (preview.GetProperty("complete").GetBoolean())
            {
                return;
            }

            await Task.Delay(100, Cancellation);
        }

        Assert.Fail("The host never observed the seeded catalog.");
    }

    private static async Task<JsonElement> OkAsync(HttpResponseMessage response)
    {
        using (response)
        {
            var text = await response.Content.ReadAsStringAsync(Cancellation);
            Assert.True(response.StatusCode == HttpStatusCode.OK, $"{response.StatusCode}: {text}");
            return JsonElement.Parse(text);
        }
    }

    /// <summary>Seeds the ManaBox tests' Ledger prints as the catalog.</summary>
    private async Task SeedCatalogAsync()
    {
        await using var catalog = await CatalogImportDatabase.ConnectAsync(fixture, Cancellation);
        catalog.WriteSeedBundle(
            IngestionTestSupport.JsonArray([CollectionTestDatabase.PrintA1, CollectionTestDatabase.PrintA2]),
            CollectionTestDatabase.SetsBody());
        await catalog.SeedAsync(Cancellation);
    }

    /// <summary>
    /// The whole web host over the freshly reset and migrated fixture database, with the bearer
    /// stand-in, the owner's <c>users</c> row, a browser session for the same owner whose cookie
    /// the host's own key ring protects (as <see cref="PostgreSqlCollectionTransportWorld"/>
    /// does), and an optional log capture.
    /// </summary>
    private sealed class PortabilityHost : IDisposable
    {
        private readonly PostgreSqlFixture _fixture;
        private readonly InMemoryBrowserSessionStore _sessions = new();
        private readonly GrimoireWebApplicationFactory _factory;
        private HttpClient? _client;
        private string? _cookie;

        private PortabilityHost(PostgreSqlFixture fixture, ILoggerProvider? logs)
        {
            _fixture = fixture;
            _factory = new GrimoireWebApplicationFactory(
                fixture.WebConnectionString,
                new Dictionary<string, string?> { ["Platform:ReadinessPollInterval"] = "00:00:00.100" },
                builder =>
                {
                    builder.UseEnvironment(Environments.Development);
                    if (logs is not null)
                    {
                        builder.ConfigureLogging(logging => logging.AddProvider(logs));
                    }

                    builder.ConfigureTestServices(services =>
                    {
                        services.AddSingleton<IBrowserSessionStore>(_sessions);
                        services.Configure<AuthenticationOptions>(options =>
                            options.SchemeMap[ProviderDefaults.ValidationScheme].HandlerType = typeof(TestBearerHandler));
                    });
                });
        }

        public HttpClient Client => _client ?? throw new InvalidOperationException("The host is not started.");

        public static async Task<PortabilityHost> CreateAsync(PostgreSqlFixture fixture, ILoggerProvider? logs, CancellationToken cancellationToken)
        {
            await fixture.ResetAsync(cancellationToken);
            await fixture.MigrateAsync(cancellationToken);
            var host = new PortabilityHost(fixture, logs);
            try
            {
                await host.ExecuteAsync(
                    $"INSERT INTO public.users (id, email, confirmed_at, inserted_at, updated_at) VALUES ('{Owner}', 'collector@example.test', now(), now(), now())",
                    cancellationToken);
                host._client = host._factory.CreateRawClient();
                await AccountTestHosts.WaitUntilReadyAsync(host._client, cancellationToken);
                host._sessions.Add(Owner, "collector@example.test", out var key);
                host._cookie = WebEncoders.Base64UrlEncode(host._factory.Services
                    .GetRequiredService<IDataProtectionProvider>()
                    .CreateProtector(AccountSessionDefaults.ProtectorPurpose)
                    .Protect(key));
                return host;
            }
            catch
            {
                host.Dispose();
                throw;
            }
        }

        public async Task<AccountBrowser> CreateBrowserAsync(CancellationToken cancellationToken)
        {
            var browser = new AccountBrowser(Client);
            browser.Cookies[AccountTestHosts.SessionCookie] = _cookie!;
            await browser.FetchAntiforgeryAsync(cancellationToken);
            browser.ExpectedUser = Owner;
            return browser;
        }

        /// <summary>Runs <paramref name="sql"/> as the cluster administrator.</summary>
        public async Task ExecuteAsync(string sql, CancellationToken cancellationToken)
        {
            await using var connection = new NpgsqlConnection(_fixture.AdminConnectionString);
            await connection.OpenAsync(cancellationToken);
            await using var command = new NpgsqlCommand(sql, connection);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        public async Task<int> CopyCountAsync(CancellationToken cancellationToken)
        {
            await using var connection = new NpgsqlConnection(_fixture.AdminConnectionString);
            await connection.OpenAsync(cancellationToken);
            await using var command = new NpgsqlCommand("SELECT count(*)::int FROM public.cards WHERE user_id = @owner", connection);
            command.Parameters.AddWithValue("owner", Owner);
            return (int)(await command.ExecuteScalarAsync(cancellationToken))!;
        }

        public void Dispose()
        {
            _client?.Dispose();
            _factory.Dispose();
        }
    }
}
