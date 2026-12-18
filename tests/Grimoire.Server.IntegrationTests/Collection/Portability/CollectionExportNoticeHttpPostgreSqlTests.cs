using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Grimoire.Server.Features.Accounts.Internal.Sessions;
using Grimoire.Server.Features.Collection.Internal.Backup;
using Grimoire.Server.Features.Collection.Internal.Portability;
using Grimoire.Server.IntegrationTests.Accounts;
using Grimoire.Server.IntegrationTests.Catalog.Ingestion;
using Grimoire.Server.IntegrationTests.Collection.Backup;
using Grimoire.Server.IntegrationTests.Collection.Import;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;
using static Grimoire.Server.IntegrationTests.Collection.Backup.CollectionBackupTestFiles;

namespace Grimoire.Server.IntegrationTests.Collection.Portability;

/// <summary>
/// The export-running header on the import apply, through the whole web host over a migrated
/// database with a running export held for the signed-in owner in the host's
/// <see cref="CollectionExportActivity"/> (design, Global Constraints, Export In Progress
/// Notice): a ManaBox CSV apply, a backup merge that creates a copy, and a backup replace that
/// only deletes carry it; a backup merge that changes nothing, a stale or incomplete apply, and
/// either format's preview never do.
/// </summary>
[Collection(CollectionDomainPostgreSqlTestGroup.Name)]
public sealed class CollectionExportNoticeHttpPostgreSqlTests(PostgreSqlFixture fixture)
{
    private const string Header = "X-Grimoire-Collection-Export-Running";

    private const string CsvHeader =
        "Name,Set code,Set name,Collector number,Foil,Rarity,Quantity,ManaBox ID,Scryfall ID,Purchase price," +
        "Misprint,Altered,Signed,Condition,Language,Proxy,Purchase price currency,Added";

    private const string Bolt = "b14fae63-2e82-49c1-8e62-d84a65f27479";

    private static readonly byte[] CsvFile = Encoding.UTF8.GetBytes(
        $"{CsvHeader}\n" +
        $"Lightning Bolt,LDG,Ledger,161,foil,rare,2,1,{CollectionTestDatabase.P1},1.00,false,false,false,near_mint,en,false,USD,x\n");

    private static readonly byte[] BoltFile = File(Copy(
        ("id", Quoted(Id(1))),
        ("game", "\"mtg\""),
        ("name", "\"Lightning Bolt\""),
        ("set_code", "\"STA\""),
        ("collector_number", "\"105\""),
        ("catalog_print_id", Quoted(Bolt))));

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private static Guid Owner => CollectionTransportTestHost.SessionUserId;

    [Fact]
    public async Task AppliesThatChangeCopiesCarryTheHeaderAndOneThatChangesNothingDoesNot()
    {
        using var host = await NoticeHost.CreateAsync(fixture, Cancellation);
        await SeedCatalogAsync();
        var browser = await host.CreateBrowserAsync(Cancellation);
        using var running = host.Activity.Begin(Owner);

        var csvPreview = await CompleteAsync(() => browser.SendAsync(CollectionImportRequests.PreviewRequest(browser, CsvFile), Cancellation));
        using (var csv = await browser.SendAsync(CollectionImportRequests.ApplyRequest(browser, CsvFile, Fingerprint(csvPreview)), Cancellation))
        {
            await AssertOkAsync(csv, header: true);
        }

        Assert.Equal(2, await host.CopyCountAsync());

        var merge = await PreviewAsync(browser, BoltFile, CollectionBackupFormat.MergeMode);
        using (var created = await browser.SendAsync(
                   CollectionBackupImportRequests.ApplyRequest(browser, BoltFile, Fingerprint(merge), CollectionBackupFormat.MergeMode),
                   Cancellation))
        {
            Assert.Contains("\"copiesCreated\":1", await AssertOkAsync(created, header: true), StringComparison.Ordinal);
        }

        var replace = await PreviewAsync(browser, BoltFile, CollectionBackupFormat.ReplaceMode);
        using (var deleted = await browser.SendAsync(
                   CollectionBackupImportRequests.ApplyRequest(browser, BoltFile, Fingerprint(replace), CollectionBackupFormat.ReplaceMode),
                   Cancellation))
        {
            Assert.Contains(
                "\"copiesCreated\":0,\"copiesUpdated\":0,\"copiesDeleted\":2,\"copiesUnchanged\":1",
                await AssertOkAsync(deleted, header: true),
                StringComparison.Ordinal);
        }

        var unchanged = await PreviewAsync(browser, BoltFile, CollectionBackupFormat.MergeMode);
        using (var nothing = await browser.SendAsync(
                   CollectionBackupImportRequests.ApplyRequest(browser, BoltFile, Fingerprint(unchanged), CollectionBackupFormat.MergeMode),
                   Cancellation))
        {
            Assert.Contains("\"copiesCreated\":0,\"copiesUpdated\":0,\"copiesDeleted\":0,\"copiesUnchanged\":1", await AssertOkAsync(nothing, header: false), StringComparison.Ordinal);
        }

        Assert.Equal(1, await host.CopyCountAsync());
    }

    /// <summary>Before any catalog import every preview is incomplete, so the apply answers 422; a forged fingerprint answers 409.</summary>
    [Fact]
    public async Task RefusedAppliesAndPreviewsNeverCarryTheHeader()
    {
        using var host = await NoticeHost.CreateAsync(fixture, Cancellation);
        var browser = await host.CreateBrowserAsync(Cancellation);
        using var running = host.Activity.Begin(Owner);

        using (var csvPreview = await browser.SendAsync(CollectionImportRequests.PreviewRequest(browser, CsvFile), Cancellation))
        {
            await AssertOkAsync(csvPreview, header: false);
        }

        JsonElement preview;
        using (var backupPreview = await browser.SendAsync(CollectionBackupImportRequests.PreviewRequest(browser, BoltFile), Cancellation))
        {
            preview = JsonElement.Parse(await AssertOkAsync(backupPreview, header: false));
        }

        Assert.False(preview.GetProperty("complete").GetBoolean());
        using (var incomplete = await browser.SendAsync(
                   CollectionBackupImportRequests.ApplyRequest(browser, BoltFile, Fingerprint(preview)),
                   Cancellation))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, incomplete.StatusCode);
            Assert.False(incomplete.Headers.Contains(Header));
        }

        using (var stale = await browser.SendAsync(
                   CollectionBackupImportRequests.ApplyRequest(browser, BoltFile, new string('0', 64)),
                   Cancellation))
        {
            Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
            Assert.False(stale.Headers.Contains(Header));
        }

        Assert.Equal(0, await host.CopyCountAsync());
    }

    /// <summary>Seeds the backup contract's catalog and the ManaBox tests' Ledger print as one seed bundle.</summary>
    private async Task SeedCatalogAsync()
    {
        await using var catalog = await CatalogImportDatabase.ConnectAsync(fixture, Cancellation);
        var sets = JsonNode.Parse(CollectionBackupDatabase.CatalogSets())!.AsObject();
        foreach (var set in JsonNode.Parse(CollectionTestDatabase.SetsBody())!["data"]!.AsArray())
        {
            sets["data"]!.AsArray().Add(set!.DeepClone());
        }

        catalog.WriteSeedBundle(
            IngestionTestSupport.JsonArray([.. CollectionBackupDatabase.CatalogCards(), CollectionTestDatabase.PrintA1]),
            Encoding.UTF8.GetBytes(sets.ToJsonString()));
        await catalog.SeedAsync(Cancellation);
    }

    private static async Task<JsonElement> PreviewAsync(AccountBrowser browser, byte[] file, string mode) =>
        await CompleteAsync(() => browser.SendAsync(CollectionBackupImportRequests.PreviewRequest(browser, file, mode), Cancellation));

    /// <summary>Previews until the host has observed the seeded catalog (30 seconds covers a slow runner); a preview never carries the header.</summary>
    private static async Task<JsonElement> CompleteAsync(Func<Task<HttpResponseMessage>> send)
    {
        JsonElement preview = default;
        for (var attempt = 0; attempt < 300; attempt++)
        {
            using var response = await send();
            preview = JsonElement.Parse(await AssertOkAsync(response, header: false));
            if (preview.GetProperty("complete").GetBoolean())
            {
                return preview;
            }

            await Task.Delay(100, Cancellation);
        }

        Assert.Fail(preview.ToString());
        return preview;
    }

    private static string Fingerprint(JsonElement preview) => preview.GetProperty("previewFingerprint").GetString()!;

    private static async Task<string> AssertOkAsync(HttpResponseMessage response, bool header)
    {
        var text = await response.Content.ReadAsStringAsync(Cancellation);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{response.StatusCode}: {text}");
        if (header)
        {
            Assert.Equal(["true"], response.Headers.GetValues(Header));
        }
        else
        {
            Assert.False(response.Headers.Contains(Header));
        }

        return text;
    }

    /// <summary>
    /// The whole web host over the freshly reset and migrated fixture database, with the session
    /// owner's <c>users</c> row and a signed-in session whose cookie the host's own key ring
    /// protects, as <see cref="PostgreSqlCollectionTransportWorld"/> does, and the host's
    /// <see cref="CollectionExportActivity"/> in reach.
    /// </summary>
    private sealed class NoticeHost : IDisposable
    {
        private readonly PostgreSqlFixture _fixture;
        private readonly InMemoryBrowserSessionStore _sessions = new();
        private readonly GrimoireWebApplicationFactory _factory;
        private HttpClient? _client;
        private string? _cookie;

        private NoticeHost(PostgreSqlFixture fixture)
        {
            _fixture = fixture;
            _factory = new GrimoireWebApplicationFactory(
                fixture.WebConnectionString,
                new Dictionary<string, string?> { ["Platform:ReadinessPollInterval"] = "00:00:00.100" },
                builder =>
                {
                    builder.UseEnvironment(Environments.Development);
                    builder.ConfigureTestServices(services => services.AddSingleton<IBrowserSessionStore>(_sessions));
                });
        }

        public CollectionExportActivity Activity => _factory.Services.GetRequiredService<CollectionExportActivity>();

        public static async Task<NoticeHost> CreateAsync(PostgreSqlFixture fixture, CancellationToken cancellationToken)
        {
            await fixture.ResetAsync(cancellationToken);
            await fixture.MigrateAsync(cancellationToken);
            var host = new NoticeHost(fixture);
            try
            {
                await using (var connection = new NpgsqlConnection(fixture.AdminConnectionString))
                {
                    await connection.OpenAsync(cancellationToken);
                    await using var command = new NpgsqlCommand(
                        "INSERT INTO public.users (id, email, confirmed_at, inserted_at, updated_at) VALUES (@id, @email, now(), now(), now())",
                        connection);
                    command.Parameters.AddWithValue("id", Owner);
                    command.Parameters.AddWithValue("email", "collector@example.test");
                    await command.ExecuteNonQueryAsync(cancellationToken);
                }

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
            var browser = new AccountBrowser(_client!);
            browser.Cookies[AccountTestHosts.SessionCookie] = _cookie!;
            await browser.FetchAntiforgeryAsync(cancellationToken);
            browser.ExpectedUser = Owner;
            return browser;
        }

        public async Task<int> CopyCountAsync()
        {
            await using var connection = new NpgsqlConnection(_fixture.AdminConnectionString);
            await connection.OpenAsync(Cancellation);
            await using var command = new NpgsqlCommand("SELECT count(*)::int FROM public.cards WHERE user_id = @owner", connection);
            command.Parameters.AddWithValue("owner", Owner);
            return (int)(await command.ExecuteScalarAsync(Cancellation))!;
        }

        public void Dispose()
        {
            _client?.Dispose();
            _factory.Dispose();
        }
    }
}
