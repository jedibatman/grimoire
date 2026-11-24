using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using Grimoire.Server.Features.Accounts.Internal.Mail;
using Grimoire.Server.Features.Decks.Internal.Http;
using Grimoire.Server.Features.Decks.Internal.Import.Preview;
using Grimoire.Server.IntegrationTests.Accounts;
using Grimoire.Server.IntegrationTests.Decks.Construction;
using Grimoire.Server.IntegrationTests.Decks.Http;
using Grimoire.Server.IntegrationTests.Diagnostics;
using Grimoire.Server.IntegrationTests.OpenApi;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using static Grimoire.Server.IntegrationTests.Decks.Construction.DeckCards;
using static Grimoire.Server.IntegrationTests.Decks.Construction.DeckServicesTestHost;

namespace Grimoire.Server.IntegrationTests.Decks.Import;

/// <summary>The HTTP import tests' own PostgreSQL container.</summary>
[CollectionDefinition(Name)]
public sealed class DeckImportHttpPostgreSqlTestGroup : ICollectionFixture<PostgreSqlFixture>
{
    public const string Name = "deck-import-http-postgresql";
}

/// <summary>
/// Import preview and apply over HTTP: the whole application with its real deck services over
/// PostgreSQL holding the catalog fixture and the deck supplement, a browser signed in through
/// the real magic-link session pipeline with its cookie and antiforgery token, and rows of the
/// service-level import tables run through both <c>/import/preview</c> and
/// <c>/import/preview-file</c> and applied through <c>/import/apply</c>. Each test asserts the
/// HTTP answers against the application document and the deck as stored.
/// </summary>
[Collection(DeckImportHttpPostgreSqlTestGroup.Name)]
public sealed class DeckImportHttpPostgreSqlTests(PostgreSqlFixture fixture)
{
    private const string PreviewPath = "/app-api/decks/{id}/import/preview";
    private const string PreviewFilePath = "/app-api/decks/{id}/import/preview-file";
    private const string ApplyPath = "/app-api/decks/{id}/import/apply";

    private static readonly DeckImportSource[] Sources = [DeckImportSource.Text, DeckImportSource.File];

    /// <summary>
    /// <see cref="DeckImportApplyTests.ModeCases"/>: a complete pasted or uploaded list in each
    /// mode previews identically on both routes and as the service previews it, then applies
    /// its summary and construction.
    /// </summary>
    [Theory]
    [MemberData(nameof(DeckImportApplyTests.ModeCases), MemberType = typeof(DeckImportApplyTests))]
    public async Task ACompletePreviewFromEitherRouteAppliesItsMode(
        string mode,
        string summary,
        string shape,
        (int Inserted, int Updated, int Deleted) counts)
    {
        await using var host = await DeckImportHttpHost.StartAsync(fixture);
        Assert.True(DeckImportModeTokens.TryParse(mode, out var parsed));
        foreach (var source in Sources)
        {
            var deckId = await DeckImportApplyTests.SeedDeckAsync(host.Services, host.Owner);
            var before = await host.Services.ConstructionAsync(host.Owner, deckId);
            var expected = await host.Services.PreviewAsync(host.Owner, deckId, parsed, DeckImportApplyTests.MixedImport, source);

            using var pasted = await host.PreviewAsync(deckId, mode, DeckImportApplyTests.MixedImport, DeckImportSource.Text);
            using var uploaded = await host.PreviewAsync(deckId, mode, DeckImportApplyTests.MixedImport, DeckImportSource.File);
            Assert.Equal(pasted.RootElement.GetRawText(), uploaded.RootElement.GetRawText());
            var preview = (source == DeckImportSource.Text ? pasted : uploaded).RootElement;
            Assert.True(preview.GetProperty("complete").GetBoolean());
            Assert.Empty(preview.GetProperty("issues").EnumerateArray());
            Assert.Equal(mode, preview.GetProperty("mode").GetString());
            Assert.Equal(DeckImportApplyTests.MixedImport, preview.GetProperty("sourceText").GetString());
            Assert.Equal(before.ContentFingerprint, preview.GetProperty("deckFingerprint").GetString());
            Assert.Equal(expected.PreviewFingerprint, preview.GetProperty("previewFingerprint").GetString());
            Assert.Equal(summary, Summary(preview.GetProperty("mutationSummary")));
            Assert.Equal(Shape(before), Shape(await host.Services.ConstructionAsync(host.Owner, deckId)));

            using var response = await host.ApplyAsync(deckId, preview);
            using var applied = await DeckRequests.OkAsync(response);
            AppOpenApiDocument.AssertConformsDeeply(ApplyPath, 200, "application/json", applied.RootElement, "post");

            Assert.Equal(summary, Summary(applied.RootElement.GetProperty("mutationSummary")));
            var after = await host.Services.ConstructionAsync(host.Owner, deckId);
            Assert.Equal(shape, Shape(after));
            var workspace = applied.RootElement.GetProperty("workspace");
            Assert.Equal(deckId, workspace.GetProperty("deck").GetProperty("id").GetGuid());
            Assert.Equal(after.ContentFingerprint, workspace.GetProperty("deckFingerprint").GetString());
            Assert.Equal(
                after.Entries.Select(static entry => entry.Id).Order(),
                workspace.GetProperty("entries").EnumerateArray().Select(static entry => entry.GetProperty("id").GetGuid()).Order());
            Assert.Equal(
                after.Commanders.Select(static commander => (commander.Id, commander.Position, commander.OracleCardId)),
                workspace.GetProperty("commanders").EnumerateArray().Select(static commander => (
                    commander.GetProperty("id").GetGuid(),
                    commander.GetProperty("position").GetInt32(),
                    commander.GetProperty("oracleCardId").GetGuid())));
            Assert.Equal(
                ("applied", mode, counts.Inserted, counts.Updated, counts.Deleted),
                Applied(host.Logs.Entries.Last(static entry => entry.EventId.Id == 1851)));
        }
    }

    /// <summary>
    /// <see cref="DeckImportPreviewTests.IssueCases"/> on both routes: each issue's severity,
    /// line, message, and empty details, and whether the preview is complete.
    /// </summary>
    [Theory]
    [MemberData(nameof(DeckImportPreviewTests.IssueCases), MemberType = typeof(DeckImportPreviewTests))]
    public async Task EachRoutePreviewsTheIssueTable(string format, string text, string[] issues, bool complete)
    {
        await using var host = await DeckImportHttpHost.StartAsync(fixture);
        var deckId = await host.Services.CreateDeckAsync(host.Owner, format: format);

        foreach (var source in Sources)
        {
            using var preview = await host.PreviewAsync(deckId, DeckImportModeTokens.ReplaceAll, text, source);

            var issueElements = preview.RootElement.GetProperty("issues").EnumerateArray().ToList();
            Assert.Equal(issues, issueElements.Select(Describe));
            Assert.Equal(complete, preview.RootElement.GetProperty("complete").GetBoolean());
            Assert.All(
                issueElements.Where(static issue => issue.GetProperty("code").GetString() is not ("commander_entry_duplicate" or "commander_import_not_supported")),
                static issue => Assert.Empty(issue.GetProperty("details").EnumerateObject()));
        }

        Assert.Empty((await host.Services.ConstructionAsync(host.Owner, deckId)).Entries);
    }

    /// <summary>
    /// An incomplete list previews incomplete on both routes, and its apply answers <c>422</c>
    /// with the rebuilt preview and changes nothing.
    /// </summary>
    [Fact]
    public async Task AnIncompletePreviewIsRejectedOnApplyWithItsPreview()
    {
        const string Text = "1 Island\n1 Nonexistent Relic of Nowhere\n1 Glimmer";
        await using var host = await DeckImportHttpHost.StartAsync(fixture);
        var deckId = await DeckImportApplyTests.SeedDeckAsync(host.Services, host.Owner);
        var before = Shape(await host.Services.ConstructionAsync(host.Owner, deckId));
        var expected = await host.Services.PreviewAsync(host.Owner, deckId, DeckImportMode.ReplaceAll, Text);
        Assert.False(expected.Complete);

        foreach (var source in Sources)
        {
            using var preview = await host.PreviewAsync(deckId, DeckImportModeTokens.ReplaceAll, Text, source);
            Assert.False(preview.RootElement.GetProperty("complete").GetBoolean());
            Assert.Equal(expected.PreviewFingerprint, preview.RootElement.GetProperty("previewFingerprint").GetString());
            Assert.Equal(
                expected.Issues.Select(DeckImportPreviewTests.Code),
                preview.RootElement.GetProperty("issues").EnumerateArray().Select(Code));

            using var response = await host.ApplyAsync(deckId, preview.RootElement);
            using var problem = await DeckRequests.ProblemAsync(response, HttpStatusCode.UnprocessableEntity, DeckProblemTypes.ImportIncomplete);
            AppOpenApiDocument.AssertConformsDeeply(ApplyPath, 422, "application/problem+json", problem.RootElement, "post");

            var rebuilt = problem.RootElement.GetProperty(DeckProblemTypes.PreviewMember);
            Assert.Equal(expected.PreviewFingerprint, rebuilt.GetProperty("previewFingerprint").GetString());
            Assert.Equal(
                preview.RootElement.GetProperty("issues").GetRawText(),
                rebuilt.GetProperty("issues").GetRawText());
            Assert.Equal(before, Shape(await host.Services.ConstructionAsync(host.Owner, deckId)));
        }
    }

    /// <summary>
    /// A deck changed through the entry route after the preview makes the apply answer
    /// <c>409</c> <c>deck-import-stale</c> and leaves the deck as the change left it. The one
    /// stale event names the mode and the deck fingerprint and carries the trace identifier
    /// the Problem carries.
    /// </summary>
    [Fact]
    public async Task AChangedDeckIsStaleAndTheEventCarriesTheProblemTraceId()
    {
        await using var host = await DeckImportHttpHost.StartAsync(fixture);
        foreach (var source in Sources)
        {
            var deckId = await DeckImportApplyTests.SeedDeckAsync(host.Services, host.Owner);
            using var preview = await host.PreviewAsync(deckId, DeckImportModeTokens.ReplaceAll, "1 Island", source);
            Assert.True(preview.RootElement.GetProperty("complete").GetBoolean());

            using (var change = await DeckRequests.SendAsync(
                       host.Browser,
                       HttpMethod.Put,
                       $"{DeckRequests.Prefix}/{deckId:D}/entries",
                       DeckRequests.Json(new { section = "maybeboard", oracleCardId = Plains, quantity = 1 })))
            {
                using var changed = await DeckRequests.OkAsync(change);
                Assert.NotEqual(
                    preview.RootElement.GetProperty("deckFingerprint").GetString(),
                    changed.RootElement.GetProperty("deckFingerprint").GetString());
            }

            var afterChange = Shape(await host.Services.ConstructionAsync(host.Owner, deckId));
            var mark = host.Logs.Entries.Count;

            using var response = await host.ApplyAsync(deckId, preview.RootElement);
            using var problem = await DeckRequests.ProblemAsync(response, HttpStatusCode.Conflict, DeckProblemTypes.ImportStale);
            AppOpenApiDocument.AssertConformsDeeply(ApplyPath, 409, "application/problem+json", problem.RootElement, "post");

            Assert.Equal(afterChange, Shape(await host.Services.ConstructionAsync(host.Owner, deckId)));
            var stale = Assert.Single(host.Logs.Entries.Skip(mark), static entry => entry.EventId.Id == 1852).Properties;
            Assert.Equal(
                ("stale", "apply", "replace_all", "deck_fingerprint"),
                (stale["outcome"], stale["operation"], stale["mode"], stale["reason"]));
            Assert.Equal(problem.RootElement.GetProperty("traceId").GetString(), stale["traceId"]);
        }
    }

    public static TheoryData<string, string> ModeMismatches => new()
    {
        { DeckImportModeTokens.MergeAdd, DeckImportModeTokens.ReplaceAll },
        { DeckImportModeTokens.ReplaceAll, DeckImportModeTokens.ReplaceTouchedSections },
        { DeckImportModeTokens.ReplaceTouchedSections, DeckImportModeTokens.MergeAdd }
    };

    /// <summary>
    /// A held preview applied in another mode answers <c>409</c> stale on the preview
    /// fingerprint and changes nothing, from either route.
    /// </summary>
    [Theory]
    [MemberData(nameof(ModeMismatches))]
    public async Task AnApplyInAnotherModeIsStale(string previewMode, string applyMode)
    {
        await using var host = await DeckImportHttpHost.StartAsync(fixture);
        var deckId = await DeckImportApplyTests.SeedDeckAsync(host.Services, host.Owner);
        var before = Shape(await host.Services.ConstructionAsync(host.Owner, deckId));

        foreach (var source in Sources)
        {
            using var preview = await host.PreviewAsync(deckId, previewMode, DeckImportApplyTests.MixedImport, source);
            Assert.True(preview.RootElement.GetProperty("complete").GetBoolean());
            var mark = host.Logs.Entries.Count;

            using var response = await host.ApplyAsync(deckId, preview.RootElement, applyMode);
            using var problem = await DeckRequests.ProblemAsync(response, HttpStatusCode.Conflict, DeckProblemTypes.ImportStale);

            Assert.Equal(before, Shape(await host.Services.ConstructionAsync(host.Owner, deckId)));
            var stale = Assert.Single(host.Logs.Entries.Skip(mark), static entry => entry.EventId.Id == 1852).Properties;
            Assert.Equal((applyMode, "preview_fingerprint"), (stale["mode"], stale["reason"]));
        }
    }

    private static string Summary(JsonElement summary) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"insert {summary.GetProperty("entriesToInsert").GetInt32()}, update {summary.GetProperty("entriesToUpdate").GetInt32()}, " +
            $"delete {summary.GetProperty("entriesToDelete").GetInt32()}, commanders +{summary.GetProperty("commandersToInsert").GetInt32()} " +
            $"-{summary.GetProperty("commandersToDelete").GetInt32()}, touched ") +
        string.Join(",", summary.GetProperty("touchedSections").EnumerateArray().Select(static section => section.GetString()));

    private static string Code(JsonElement issue) =>
        $"{issue.GetProperty("severity").GetString()}:{issue.GetProperty("code").GetString()}@" +
        (issue.GetProperty("lineNumber").ValueKind == JsonValueKind.Null
            ? "-"
            : issue.GetProperty("lineNumber").GetInt32().ToString(CultureInfo.InvariantCulture));

    private static string Describe(JsonElement issue) => $"{Code(issue)}:{issue.GetProperty("message").GetString()}";

    private static (object?, object?, object?, object?, object?) Applied(CapturedLogEntry entry) =>
        (entry.Properties["outcome"], entry.Properties["mode"], entry.Properties["inserted"], entry.Properties["updated"], entry.Properties["deleted"]);

    /// <summary>
    /// The application over the fixture database with its production deck registrations, a
    /// capture mailer for the magic link, and a log capture; one browser signed in through the
    /// SPA flow; and the lane S service host over the same database for seeding and reading
    /// stored decks.
    /// </summary>
    private sealed class DeckImportHttpHost : IAsyncDisposable
    {
        private readonly GrimoireWebApplicationFactory _factory;
        private readonly HttpClient _client;

        private DeckImportHttpHost(
            GrimoireWebApplicationFactory factory,
            HttpClient client,
            AccountBrowser browser,
            Guid owner,
            DeckServicesTestHost services,
            TestLogCollectorProvider logs)
        {
            _factory = factory;
            _client = client;
            Browser = browser;
            Owner = owner;
            Services = services;
            Logs = logs;
        }

        public AccountBrowser Browser { get; }

        public Guid Owner { get; }

        public DeckServicesTestHost Services { get; }

        public TestLogCollectorProvider Logs { get; }

        public static async Task<DeckImportHttpHost> StartAsync(PostgreSqlFixture fixture)
        {
            // The service host prepares the database once per container: migrated, with the
            // catalog fixture, the deck supplement, and the banlist fixture.
            var services = await CreateAsync(fixture);
            var mailer = new CapturingAccountMailer();
            var logs = new TestLogCollectorProvider();
            var factory = new GrimoireWebApplicationFactory(
                fixture.WebConnectionString,
                new Dictionary<string, string?> { ["Platform:ReadinessPollInterval"] = "00:00:00.100" },
                builder =>
                {
                    builder.UseEnvironment(Environments.Development);
                    builder.ConfigureLogging(logging =>
                    {
                        logging.AddProvider(logs);
                        logging.AddFilter<TestLogCollectorProvider>("Grimoire", LogLevel.Information);
                    });
                    builder.ConfigureTestServices(collection => collection.AddSingleton<IAccountMailer>(mailer));
                });
            var client = factory.CreateRawClient();
            try
            {
                await AccountTestHosts.WaitUntilReadyAsync(client, Cancellation);
                var browser = new AccountBrowser(client);
                var owner = await browser.SignInAsync(mailer, $"importer-{Guid.NewGuid():N}@example.test", Cancellation);
                return new DeckImportHttpHost(factory, client, browser, owner, services, logs);
            }
            catch
            {
                client.Dispose();
                await factory.DisposeAsync();
                await services.DisposeAsync();
                throw;
            }
        }

        /// <summary>A preview through the pasted-text or the upload route that must answer <c>200</c>, checked against the document.</summary>
        public async Task<JsonDocument> PreviewAsync(Guid deckId, string mode, string text, DeckImportSource source)
        {
            var path = source == DeckImportSource.File ? PreviewFilePath : PreviewPath;
            HttpContent content = source == DeckImportSource.File
                ? DeckRequests.Upload(mode, ("deck.txt", Encoding.UTF8.GetBytes(text)))
                : DeckRequests.Json(new { mode, text });
            using var response = await DeckRequests.SendAsync(Browser, HttpMethod.Post, Path(path, deckId), content);
            var body = await DeckRequests.OkAsync(response);

            // The document's row quantity is an unbounded integer; the deep check reads an
            // integer as a 64-bit value, so a longer one is checked at the top level only.
            if (body.RootElement.GetProperty("rows").EnumerateArray().All(static row => row.GetProperty("quantity").TryGetInt64(out _)))
            {
                AppOpenApiDocument.AssertConformsDeeply(path, 200, "application/json", body.RootElement, "post");
            }
            else
            {
                AppOpenApiDocument.AssertConformsToResponse(path, 200, "application/json", body.RootElement, "post");
            }

            return body;
        }

        /// <summary>Applies a held preview as the browser does: its source text and both fingerprints, in its mode unless one is given.</summary>
        public Task<HttpResponseMessage> ApplyAsync(Guid deckId, JsonElement preview, string? mode = null) =>
            DeckRequests.SendAsync(
                Browser,
                HttpMethod.Post,
                Path(ApplyPath, deckId),
                DeckRequests.Json(new
                {
                    mode = mode ?? preview.GetProperty("mode").GetString(),
                    text = preview.GetProperty("sourceText").GetString(),
                    deckFingerprint = preview.GetProperty("deckFingerprint").GetString(),
                    previewFingerprint = preview.GetProperty("previewFingerprint").GetString()
                }));

        public async ValueTask DisposeAsync()
        {
            _client.Dispose();
            await _factory.DisposeAsync();
            await Services.DisposeAsync();
        }

        private static string Path(string template, Guid deckId) =>
            template.Replace("{id}", deckId.ToString("D"), StringComparison.Ordinal);
    }
}
