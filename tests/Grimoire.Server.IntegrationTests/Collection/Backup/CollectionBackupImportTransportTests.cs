using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Features.Collection.Internal.Backup;
using Grimoire.Server.Features.Collection.Internal.Portability;
using Grimoire.Server.Infrastructure.Diagnostics;
using Grimoire.Server.IntegrationTests.Accounts;
using Grimoire.Server.IntegrationTests.Catalog;
using Grimoire.Server.IntegrationTests.Catalog.Ingestion;
using Grimoire.Server.IntegrationTests.Collection.Import;
using Grimoire.Server.IntegrationTests.Persistence;
using static Grimoire.Server.IntegrationTests.Catalog.Ingestion.IngestionTestSupport;
using static Grimoire.Server.IntegrationTests.Collection.Backup.CollectionBackupTestFiles;

namespace Grimoire.Server.IntegrationTests.Collection.Backup;

/// <summary>
/// Requests to the two <c>grimoire-backup</c> import routes as a signed-in browser sends them:
/// one multipart body whose file part carries the name and media type a test gives, with the
/// antiforgery header and the expected-user header unless a test leaves them out.
/// </summary>
internal static class CollectionBackupImportRequests
{
    public const string Preview = "/app-api/collection/import/grimoire-backup/preview";
    public const string Apply = "/app-api/collection/import/grimoire-backup/apply";

    public const string BackupName = "grimoire-backup-2026-12-01.grimoirebackup";
    public const string BackupMediaType = "application/vnd.grimoire.collection-backup+json";

    /// <summary>A preview body: the file, the mode, and a <c>noAccountIds</c> part when given.</summary>
    public static HttpRequestMessage PreviewRequest(
        AccountBrowser? browser,
        byte[] file,
        string mode = CollectionBackupFormat.MergeMode,
        string? noAccountIds = null) =>
        Multipart(
            browser,
            Preview,
            [(file, BackupName, BackupMediaType)],
            [("mode", mode), .. CollectionImportRequests.NoAccountIdsPart(noAccountIds)]);

    /// <summary>An apply body: the file, the mode, the preview's fingerprint, and a <c>noAccountIds</c> part when given.</summary>
    public static HttpRequestMessage ApplyRequest(
        AccountBrowser? browser,
        byte[] file,
        string previewFingerprint,
        string mode = CollectionBackupFormat.MergeMode,
        string? noAccountIds = null) =>
        Multipart(
            browser,
            Apply,
            [(file, BackupName, BackupMediaType)],
            [("mode", mode), ("previewFingerprint", previewFingerprint), .. CollectionImportRequests.NoAccountIdsPart(noAccountIds)]);

    /// <summary>A multipart body to <paramref name="route"/>: one <c>file</c> part per file, then the fields in order.</summary>
    public static HttpRequestMessage Multipart(
        AccountBrowser? browser,
        string route,
        (byte[] Bytes, string Name, string MediaType)[] files,
        params (string Name, string Value)[] fields)
    {
        var content = new MultipartFormDataContent();
        foreach (var (bytes, name, mediaType) in files)
        {
            var part = new ByteArrayContent(bytes);
            part.Headers.ContentType = new MediaTypeHeaderValue(mediaType);
            content.Add(part, "file", name);
        }

        foreach (var (name, value) in fields)
        {
            content.Add(new StringContent(value, Encoding.UTF8), name);
        }

        return CollectionImportRequests.Protect(new HttpRequestMessage(HttpMethod.Post, route) { Content = content }, browser);
    }

    public static async Task<JsonElement> OkAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        var text = await response.Content.ReadAsStringAsync(cancellationToken);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{response.StatusCode}: {text}");
        return JsonElement.Parse(text);
    }

    public static async Task<JsonElement> ProblemAsync(
        HttpResponseMessage response,
        HttpStatusCode status,
        string type,
        CancellationToken cancellationToken)
    {
        var text = await response.Content.ReadAsStringAsync(cancellationToken);
        Assert.True(response.StatusCode == status, $"{response.StatusCode}: {text}");
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var body = JsonElement.Parse(text);
        Assert.Equal(type, body.GetProperty("type").GetString());
        return body;
    }
}

/// <summary>
/// The <c>grimoire-backup</c> import routes' refusals that come before the import pipeline, with
/// no database (design Decisions 15 and 16, Import Requests): request protection, the session
/// policy (a bearer token authenticates neither route), the format's body limit of 67,174,400
/// bytes, and the request members with the backup's own file message. None reaches the pipeline.
/// </summary>
public sealed class CollectionBackupImportTransportTests
{
    private static readonly byte[] SmallFile = File();
    private static readonly string Fingerprint = new('0', 64);

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public static TheoryData<string> Routes => [CollectionBackupImportRequests.Preview, CollectionBackupImportRequests.Apply];

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task ARequestForAnotherSignedInUserIsAPrincipalChange(string route)
    {
        using var host = CollectionTransportTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, Cancellation);
        browser.ExpectedUser = Guid.Parse("40000000-0000-0000-0000-0000000000ff");

        using var response = await browser.SendAsync(Request(route, browser), Cancellation);

        await CollectionBackupImportRequests.ProblemAsync(response, HttpStatusCode.Conflict, "urn:grimoire:problem:principal-changed", Cancellation);
        Assert.Equal(0, host.Probe.Calls);
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task ARequestWithoutTheAntiforgeryTokenIsRefused(string route)
    {
        using var host = CollectionTransportTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, Cancellation);
        browser.AntiforgeryToken = null;

        using var response = await browser.SendAsync(Request(route, browser), Cancellation);

        await CollectionBackupImportRequests.ProblemAsync(response, HttpStatusCode.BadRequest, "urn:grimoire:problem:antiforgery", Cancellation);
        Assert.Equal(0, host.Probe.Calls);
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task ABearerTokenAuthenticatesNeitherRoute(string route)
    {
        using var host = CollectionTransportTestHost.Create();
        using var client = host.CreateClient();
        using var request = Request(route, null);
        request.Headers.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            TestBearerHandler.Token(ApiScopes.CardsRead, ApiScopes.CardsWrite));

        using var response = await client.SendAsync(request, Cancellation);

        await CollectionBackupImportRequests.ProblemAsync(response, HttpStatusCode.Unauthorized, "urn:grimoire:problem:unauthenticated", Cancellation);
        Assert.Equal(0, host.Probe.Calls);
    }

    /// <summary>Both routes hold a backup body to 67,174,400 bytes, the apply's included.</summary>
    [Theory]
    [MemberData(nameof(Routes))]
    public async Task ABodyOverTheBackupLimitIsTooLarge(string route)
    {
        using var host = CollectionTransportTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, Cancellation);

        using var response = await browser.SendAsync(
            CollectionBackupImportRequests.Multipart(
                browser,
                route,
                [(new byte[67_174_400], CollectionBackupImportRequests.BackupName, CollectionBackupImportRequests.BackupMediaType)],
                ("mode", CollectionBackupFormat.MergeMode),
                ("previewFingerprint", Fingerprint)),
            Cancellation);

        await CollectionBackupImportRequests.ProblemAsync(response, HttpStatusCode.RequestEntityTooLarge, "urn:grimoire:problem:payload-too-large", Cancellation);
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task ARequestNeedsExactlyOneFilePart(string route)
    {
        using var host = CollectionTransportTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, Cancellation);
        var file = (SmallFile, CollectionBackupImportRequests.BackupName, CollectionBackupImportRequests.BackupMediaType);

        using var none = await browser.SendAsync(
            CollectionBackupImportRequests.Multipart(browser, route, [], ("mode", CollectionBackupFormat.MergeMode), ("previewFingerprint", Fingerprint)),
            Cancellation);
        using var two = await browser.SendAsync(
            CollectionBackupImportRequests.Multipart(browser, route, [file, file], ("mode", CollectionBackupFormat.MergeMode), ("previewFingerprint", Fingerprint)),
            Cancellation);

        Assert.Equal(["Choose a Grimoire backup file."], await ErrorsAsync(none, "file"));
        Assert.Equal(["Upload one file at a time."], await ErrorsAsync(two, "file"));
    }

    [Theory]
    [MemberData(nameof(ModeCases))]
    public async Task TheModeMustBeMergeOrReplace(string route, string[] modes, string message)
    {
        using var host = CollectionTransportTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, Cancellation);

        using var response = await browser.SendAsync(
            CollectionBackupImportRequests.Multipart(
                browser,
                route,
                [(SmallFile, CollectionBackupImportRequests.BackupName, CollectionBackupImportRequests.BackupMediaType)],
                [.. modes.Select(static mode => ("mode", mode)), ("previewFingerprint", Fingerprint)]),
            Cancellation);

        Assert.Equal([message], await ErrorsAsync(response, "mode"));
    }

    public static TheoryData<string, string[], string> ModeCases()
    {
        var cases = new TheoryData<string, string[], string>();
        foreach (var route in new[] { CollectionBackupImportRequests.Preview, CollectionBackupImportRequests.Apply })
        {
            cases.Add(route, [], "can't be blank");
            cases.Add(route, ["add"], "is invalid");
            cases.Add(route, ["Merge"], "is invalid");
        }

        return cases;
    }

    [Theory]
    [InlineData("ABCDEF0000000000000000000000000000000000000000000000000000000000")]
    [InlineData("000000000000000000000000000000000000000000000000000000000000000")]
    public async Task AnApplyNeedsAWellFormedPreviewFingerprint(string fingerprint)
    {
        using var host = CollectionTransportTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, Cancellation);

        using var response = await browser.SendAsync(
            CollectionBackupImportRequests.ApplyRequest(browser, SmallFile, fingerprint),
            Cancellation);

        Assert.Equal(["is invalid"], await ErrorsAsync(response, "previewFingerprint"));
    }

    /// <summary>
    /// A blank <c>noAccountIds</c>, any value but <c>use</c> or <c>new</c>, or two parts answer
    /// <c>400</c> keyed by <c>noAccountIds</c> with "is invalid", whether the route reads the body
    /// itself or the form request protection already read.
    /// </summary>
    [Theory]
    [MemberData(nameof(NoAccountIdsCases))]
    public async Task TheNoAccountIdsPartMustBeOneUseOrNew(string route, string[] values, bool tokenInForm)
    {
        using var host = CollectionTransportTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, Cancellation);
        var request = CollectionBackupImportRequests.Multipart(
            browser,
            route,
            [(SmallFile, CollectionBackupImportRequests.BackupName, CollectionBackupImportRequests.BackupMediaType)],
            [("mode", CollectionBackupFormat.MergeMode), ("previewFingerprint", Fingerprint), .. values.Select(static value => ("noAccountIds", value))]);

        using var response = await browser.SendAsync(tokenInForm ? CollectionImportRequests.TokenInForm(request, browser) : request, Cancellation);

        var body = await CollectionBackupImportRequests.ProblemAsync(response, HttpStatusCode.BadRequest, "urn:grimoire:problem:validation", Cancellation);
        Assert.Equal(["noAccountIds"], body.GetProperty("errors").EnumerateObject().Select(static member => member.Name));
        Assert.Equal(["is invalid"], body.GetProperty("errors").GetProperty("noAccountIds").EnumerateArray().Select(static message => message.GetString()));
    }

    public static TheoryData<string, string[], bool> NoAccountIdsCases()
    {
        var cases = new TheoryData<string, string[], bool>();
        foreach (var route in new[] { CollectionBackupImportRequests.Preview, CollectionBackupImportRequests.Apply })
        {
            foreach (var tokenInForm in new[] { false, true })
            {
                cases.Add(route, [""], tokenInForm);
                cases.Add(route, [" "], tokenInForm);
                cases.Add(route, ["keep"], tokenInForm);
                cases.Add(route, ["NEW"], tokenInForm);
                cases.Add(route, ["use", "new"], tokenInForm);
                cases.Add(route, ["new", "new"], tokenInForm);
            }
        }

        return cases;
    }

    private static HttpRequestMessage Request(string route, AccountBrowser? browser) =>
        route == CollectionBackupImportRequests.Preview
            ? CollectionBackupImportRequests.PreviewRequest(browser, SmallFile)
            : CollectionBackupImportRequests.ApplyRequest(browser, SmallFile, Fingerprint);

    private static async Task<string[]> ErrorsAsync(HttpResponseMessage response, string field)
    {
        var body = await CollectionBackupImportRequests.ProblemAsync(response, HttpStatusCode.BadRequest, "urn:grimoire:problem:validation", Cancellation);
        Assert.Equal("The collection import request is invalid.", body.GetProperty("title").GetString());
        return [.. body.GetProperty("errors").GetProperty(field).EnumerateArray().Select(static message => message.GetString()!)];
    }
}

/// <summary>
/// The <c>grimoire-backup</c> import routes through the whole web host over a migrated
/// database (design Decisions 14 to 16): a file over 67,108,864 bytes but within the body limit
/// previews as <c>file_too_large</c>; a backup renamed to <c>.json</c> previews the same; a
/// complete preview applies, and an owner change between preview and apply is stale; an
/// incomplete rebuild answers <c>422</c> with the rebuilt envelope as <c>preview</c>, after the
/// stale check; and the preview and the apply of 100,000 copies each issue a bounded number of
/// catalog commands.
/// </summary>
[Collection(CollectionDomainPostgreSqlTestGroup.Name)]
public sealed class CollectionBackupImportHttpPostgreSqlTests(PostgreSqlFixture fixture)
{
    private const string Bolt = "b14fae63-2e82-49c1-8e62-d84a65f27479";

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private static string BoltCopy(int number) =>
        Copy(
            ("id", Quoted(Id(number))),
            ("game", "\"mtg\""),
            ("name", "\"Lightning Bolt\""),
            ("set_code", "\"STA\""),
            ("collector_number", "\"105\""),
            ("catalog_print_id", Quoted(Bolt)));

    [Fact]
    public async Task AFileOverTheFileLimitButWithinTheBodyLimitPreviewsAsTooLarge()
    {
        using var world = await PostgreSqlCollectionTransportWorld.CreateAsync(fixture, Cancellation);
        var browser = await world.CreateBrowserAsync(Cancellation);
        var file = new byte[67_108_865];
        Array.Fill(file, (byte)' ');

        using var response = await browser.SendAsync(CollectionBackupImportRequests.PreviewRequest(browser, file), Cancellation);
        var preview = await CollectionBackupImportRequests.OkAsync(response, Cancellation);

        Assert.Equal(
            ["format", "mode", "complete", "previewFingerprint", "sourceHash", "manaBoxCsv", "grimoireBackup"],
            preview.EnumerateObject().Select(static member => member.Name));
        Assert.Equal("grimoire-backup", preview.GetProperty("format").GetString());
        Assert.Equal("merge", preview.GetProperty("mode").GetString());
        Assert.Equal(JsonValueKind.Null, preview.GetProperty("manaBoxCsv").ValueKind);
        Assert.False(preview.GetProperty("complete").GetBoolean());
        Assert.Equal(["file_too_large"], Codes(preview));
        Assert.Empty(Section(preview).GetProperty("changes").EnumerateArray());
    }

    [Fact]
    public async Task ABackupRenamedToJsonPreviewsTheSameAsTheBackupFile()
    {
        using var world = await PostgreSqlCollectionTransportWorld.CreateAsync(fixture, Cancellation);
        var browser = await world.CreateBrowserAsync(Cancellation);
        var file = File(BoltCopy(1));

        using var backup = await browser.SendAsync(CollectionBackupImportRequests.PreviewRequest(browser, file), Cancellation);
        using var renamed = await browser.SendAsync(
            CollectionBackupImportRequests.Multipart(
                browser,
                CollectionBackupImportRequests.Preview,
                [(file, "grimoire-backup-2026-12-01.json", "application/json")],
                ("mode", CollectionBackupFormat.MergeMode)),
            Cancellation);

        Assert.Equal(
            (await CollectionBackupImportRequests.OkAsync(backup, Cancellation)).GetRawText(),
            (await CollectionBackupImportRequests.OkAsync(renamed, Cancellation)).GetRawText());
    }

    /// <summary>
    /// With the catalog seeded, a complete preview's section holds the design's members; a copy
    /// the owner adds before the apply makes it stale; previewed again, it applies and answers the
    /// six counts.
    /// </summary>
    [Fact]
    public async Task ACompletePreviewAppliesAndAnOwnerChangeFirstMakesItStale()
    {
        using var world = await PostgreSqlCollectionTransportWorld.CreateAsync(fixture, Cancellation);
        await using (var catalog = await CatalogImportDatabase.ConnectAsync(fixture, Cancellation))
        {
            catalog.WriteSeedBundle(JsonArray(CollectionBackupDatabase.CatalogCards()), CollectionBackupDatabase.CatalogSets());
            await catalog.SeedAsync(Cancellation);
        }

        var browser = await world.CreateBrowserAsync(Cancellation);
        var file = File(BoltCopy(1));
        var preview = await CompletePreviewAsync(browser, file);
        Assert.Equal(
            ["document", "totals", "issueCounts", "issues", "issuesTruncated", "changes", "changesTruncated"],
            Section(preview).EnumerateObject().Select(static member => member.Name));
        Assert.Equal(
            """{"version":1,"exportedAt":"2026-12-01T09:30:00Z","source":"web","account":"none","copies":1}""",
            Section(preview).GetProperty("document").GetRawText());
        Assert.Equal("create", Section(preview).GetProperty("changes")[0].GetProperty("action").GetString());

        await world.SeedGroupAsync(world.SessionOwner, "Counterspell", 1, Cancellation);
        using var stale = await browser.SendAsync(
            CollectionBackupImportRequests.ApplyRequest(browser, file, preview.GetProperty("previewFingerprint").GetString()!),
            Cancellation);

        var problem = await CollectionBackupImportRequests.ProblemAsync(stale, HttpStatusCode.Conflict, "urn:grimoire:problem:collection-import-stale", Cancellation);
        Assert.Equal("The preview is out of date. Preview the file again.", problem.GetProperty("title").GetString());
        Assert.False(problem.TryGetProperty("preview", out _));
        Assert.Equal(1, await world.CopyCountAsync(world.SessionOwner, Cancellation));

        var again = await CompletePreviewAsync(browser, file);
        using var applied = await browser.SendAsync(
            CollectionBackupImportRequests.ApplyRequest(browser, file, again.GetProperty("previewFingerprint").GetString()!),
            Cancellation);

        Assert.Equal(
            """{"format":"grimoire-backup","manaBoxCsv":null,"grimoireBackup":{"copiesCreated":1,"copiesUpdated":0,"copiesDeleted":0,"copiesUnchanged":0,"copiesKeptNewer":0,"copiesSkipped":0}}""",
            (await CollectionBackupImportRequests.OkAsync(applied, Cancellation)).GetRawText());
        Assert.Equal(2, await world.CopyCountAsync(world.SessionOwner, Cancellation));
    }

    /// <summary>
    /// The preview's <c>document.account</c> is <c>same</c> for the session user's own export,
    /// <c>other</c> for another account's, <c>none</c> for a file with no marker, null with
    /// <c>invalid_document</c> for an invalid marker, and null for a <c>newer_version</c> file
    /// with a valid marker; the answer never holds the marker's text.
    /// </summary>
    [Fact]
    public async Task ThePreviewSaysWhoseAccountTheFileNamesAndNeverTheMarker()
    {
        using var world = await PostgreSqlCollectionTransportWorld.CreateAsync(fixture, Cancellation);
        var browser = await world.CreateBrowserAsync(Cancellation);
        var own = CollectionBackupFormat.IdText(CollectionBackupAccount.Marker(world.SessionOwner));
        var other = CollectionBackupFormat.IdText(CollectionBackupAccount.Marker(Guid.NewGuid()));
        (byte[] File, string? Account, string FileIssue)[] cases =
        [
            (FileWithAccount(Quoted(own), "1", BoltCopy(1)), "same", "catalog_not_synced"),
            (FileWithAccount(Quoted(own.ToUpperInvariant()), "1", BoltCopy(1)), "same", "catalog_not_synced"),
            (FileWithAccount(Quoted(other), "1", BoltCopy(1)), "other", "catalog_not_synced"),
            (File(BoltCopy(1)), "none", "catalog_not_synced"),
            (FileWithAccount("null", "1", BoltCopy(1)), "none", "catalog_not_synced"),
            (FileWithAccount("\"34c20e5a\"", "1", BoltCopy(1)), null, "invalid_document"),
            (FileWithAccount(Quoted(own), "2", BoltCopy(1)), null, "newer_version")
        ];

        foreach (var (file, account, fileIssue) in cases)
        {
            using var response = await browser.SendAsync(CollectionBackupImportRequests.PreviewRequest(browser, file), Cancellation);
            var text = await response.Content.ReadAsStringAsync(Cancellation);
            var preview = await CollectionBackupImportRequests.OkAsync(response, Cancellation);

            var document = Section(preview).GetProperty("document");
            Assert.Equal(account, document.GetProperty("account").GetString());
            Assert.Equal(fileIssue, Codes(preview)[0]);
            Assert.DoesNotContain(own, text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(other, text, StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>
    /// A file that names no account previews and applies with <c>noAccountIds</c> absent the same
    /// as with <c>use</c>, matching its copy by id; with <c>new</c> the same file is planned as
    /// another account's, so its copy is created again under a fresh id, while its
    /// <c>document.account</c> stays <c>none</c>. The part is read the same from a form request
    /// protection already read.
    /// </summary>
    [Fact]
    public async Task TheNoAccountIdsPartChoosesWhetherAFileWithNoAccountKeepsItsIds()
    {
        using var world = await PostgreSqlCollectionTransportWorld.CreateAsync(fixture, Cancellation);
        await using (var catalog = await CatalogImportDatabase.ConnectAsync(fixture, Cancellation))
        {
            catalog.WriteSeedBundle(JsonArray(CollectionBackupDatabase.CatalogCards()), CollectionBackupDatabase.CatalogSets());
            await catalog.SeedAsync(Cancellation);
        }

        var browser = await world.CreateBrowserAsync(Cancellation);
        var file = File(BoltCopy(1));
        var first = await CompletePreviewAsync(browser, file);
        using (var applied = await browser.SendAsync(
            CollectionBackupImportRequests.ApplyRequest(browser, file, first.GetProperty("previewFingerprint").GetString()!),
            Cancellation))
        {
            await CollectionBackupImportRequests.OkAsync(applied, Cancellation);
        }

        var absent = await PreviewAsync(browser, CollectionBackupImportRequests.PreviewRequest(browser, file));
        var use = await PreviewAsync(browser, CollectionBackupImportRequests.PreviewRequest(browser, file, noAccountIds: "use"));
        var asNew = await PreviewAsync(browser, CollectionBackupImportRequests.PreviewRequest(browser, file, noAccountIds: "new"));
        var asNewFromForm = await PreviewAsync(
            browser,
            CollectionImportRequests.TokenInForm(CollectionBackupImportRequests.PreviewRequest(browser, file, noAccountIds: "new"), browser));
        var useFromForm = await PreviewAsync(
            browser,
            CollectionImportRequests.TokenInForm(CollectionBackupImportRequests.PreviewRequest(browser, file, noAccountIds: "use"), browser));

        Assert.Equal(absent.GetRawText(), use.GetRawText());
        Assert.Equal(absent.GetRawText(), useFromForm.GetRawText());
        Assert.Equal(asNew.GetRawText(), asNewFromForm.GetRawText());
        Assert.Equal(1, Section(use).GetProperty("totals").GetProperty("copiesUnchanged").GetInt32());
        Assert.Equal(1, Section(asNew).GetProperty("totals").GetProperty("copiesToCreate").GetInt32());
        Assert.Equal(0, Section(asNew).GetProperty("totals").GetProperty("copiesUnchanged").GetInt32());
        Assert.Equal("none", Section(asNew).GetProperty("document").GetProperty("account").GetString());
        Assert.NotEqual(use.GetProperty("previewFingerprint").GetString(), asNew.GetProperty("previewFingerprint").GetString());

        using var applyNew = await browser.SendAsync(
            CollectionImportRequests.TokenInForm(
                CollectionBackupImportRequests.ApplyRequest(browser, file, asNew.GetProperty("previewFingerprint").GetString()!, noAccountIds: "new"),
                browser),
            Cancellation);

        Assert.Equal(1, (await CollectionBackupImportRequests.OkAsync(applyNew, Cancellation)).GetProperty("grimoireBackup").GetProperty("copiesCreated").GetInt32());
        Assert.Equal(2, await world.CopyCountAsync(world.SessionOwner, Cancellation));
    }

    /// <summary>
    /// Through the body the route reads itself: a file that names no account, applied with
    /// <c>noAccountIds</c> <c>use</c>, keeps its ids; applied again with <c>new</c>, every copy is
    /// written under a fresh id, beside the copies already held under the file's ids.
    /// </summary>
    [Fact]
    public async Task AnApplyWithUseKeepsTheFilesIdsAndOneWithNewWritesFreshIds()
    {
        using var world = await PostgreSqlCollectionTransportWorld.CreateAsync(fixture, Cancellation);
        await using (var catalog = await CatalogImportDatabase.ConnectAsync(fixture, Cancellation))
        {
            catalog.WriteSeedBundle(JsonArray(CollectionBackupDatabase.CatalogCards()), CollectionBackupDatabase.CatalogSets());
            await catalog.SeedAsync(Cancellation);
        }

        var browser = await world.CreateBrowserAsync(Cancellation);
        var file = File(BoltCopy(1), BoltCopy(2));
        Guid[] fileIds = [Guid.Parse(Id(1)), Guid.Parse(Id(2))];

        var use = await CompletePreviewAsync(browser, file, "use");
        using (var applied = await browser.SendAsync(
            CollectionBackupImportRequests.ApplyRequest(browser, file, use.GetProperty("previewFingerprint").GetString()!, noAccountIds: "use"),
            Cancellation))
        {
            var counts = (await CollectionBackupImportRequests.OkAsync(applied, Cancellation)).GetProperty("grimoireBackup");
            Assert.Equal(2, counts.GetProperty("copiesCreated").GetInt32());
        }

        Assert.Equal(fileIds, await CopyIdsAsync(world.SessionOwner));

        var asNew = await CompletePreviewAsync(browser, file, "new");
        Assert.Equal(2, Section(asNew).GetProperty("totals").GetProperty("copiesToCreate").GetInt32());
        using (var applied = await browser.SendAsync(
            CollectionBackupImportRequests.ApplyRequest(browser, file, asNew.GetProperty("previewFingerprint").GetString()!, noAccountIds: "new"),
            Cancellation))
        {
            var counts = (await CollectionBackupImportRequests.OkAsync(applied, Cancellation)).GetProperty("grimoireBackup");
            Assert.Equal(2, counts.GetProperty("copiesCreated").GetInt32());
        }

        var after = await CopyIdsAsync(world.SessionOwner);
        Assert.Equal(4, after.Length);
        Assert.All(fileIds, id => Assert.Contains(id, after));
        var fresh = after.Except(fileIds).ToArray();
        Assert.Equal(2, fresh.Length);
        Assert.All(fresh, static id => Assert.Equal(4, id.Version));
    }

    /// <summary>Before any catalog import the preview is incomplete (<c>catalog_not_synced</c>), so its apply is too.</summary>
    [Fact]
    public async Task AnIncompleteApplyAnswersItsRebuiltPreviewAndWritesNothing()
    {
        using var world = await PostgreSqlCollectionTransportWorld.CreateAsync(fixture, Cancellation);
        var browser = await world.CreateBrowserAsync(Cancellation);
        var file = File(BoltCopy(1));
        using var previewResponse = await browser.SendAsync(CollectionBackupImportRequests.PreviewRequest(browser, file, CollectionBackupFormat.ReplaceMode), Cancellation);
        var preview = await CollectionBackupImportRequests.OkAsync(previewResponse, Cancellation);
        Assert.Equal(["catalog_not_synced"], Codes(preview));

        using var response = await browser.SendAsync(
            CollectionBackupImportRequests.ApplyRequest(browser, file, preview.GetProperty("previewFingerprint").GetString()!, CollectionBackupFormat.ReplaceMode),
            Cancellation);

        var problem = await CollectionBackupImportRequests.ProblemAsync(
            response,
            HttpStatusCode.UnprocessableEntity,
            "urn:grimoire:problem:collection-import-incomplete",
            Cancellation);
        Assert.Equal("The collection import is incomplete.", problem.GetProperty("title").GetString());
        Assert.Equal(preview.GetRawText(), problem.GetProperty("preview").GetRawText());
        Assert.Equal(0, await world.CopyCountAsync(world.SessionOwner, Cancellation));
    }

    [Fact]
    public async Task AStaleAndIncompleteApplyIsStale()
    {
        using var world = await PostgreSqlCollectionTransportWorld.CreateAsync(fixture, Cancellation);
        var browser = await world.CreateBrowserAsync(Cancellation);

        using var response = await browser.SendAsync(
            CollectionBackupImportRequests.ApplyRequest(browser, File(BoltCopy(1)), new string('0', 64)),
            Cancellation);

        var problem = await CollectionBackupImportRequests.ProblemAsync(response, HttpStatusCode.Conflict, "urn:grimoire:problem:collection-import-stale", Cancellation);
        Assert.False(problem.TryGetProperty("preview", out _));
        Assert.Equal(0, await world.CopyCountAsync(world.SessionOwner, Cancellation));
    }

    /// <summary>
    /// 100,000 copies of 2,500 prints: the preview resolves them in at most
    /// <c>ceil(2,500 / 1,000)</c> catalog commands plus a constant, and the apply does the same
    /// again for the hold, however many copies the file holds.
    /// </summary>
    [Fact]
    public async Task OneHundredThousandCopiesIssueABoundedNumberOfCatalogCommands()
    {
        const int prints = 2_500;
        const int copies = 100_000;
        const int constant = 2;
        var bound = (prints + 999) / 1_000 + constant;
        await using var database = await CollectionBackupDatabase.CreateAsync(fixture, Cancellation, seedCatalog: false);
        var printIds = Enumerable.Range(0, prints).Select(static n => $"0c0c0003-0000-4000-8000-{n:D12}").ToArray();
        database.Catalog.WriteSeedBundle(
            JsonArray(printIds.Select((id, n) => Card(
                id,
                $"0c0c0004-0000-4000-8000-{n:D12}",
                $"Card {n}",
                "tst",
                $"{n + 1}",
                new Dictionary<string, JsonNode?> { ["finishes"] = new JsonArray("nonfoil") }))),
            Encoding.UTF8.GetBytes(new JsonObject { ["object"] = "list", ["data"] = new JsonArray(Set("tst")) }.ToJsonString()));
        await database.Catalog.SeedAsync(Cancellation);
        var file = File(
        [
            .. Enumerable.Range(0, copies).Select(n => Copy(
                ("id", Quoted($"0c0c0002-0000-4000-8000-{n:D12}")),
                ("game", "\"mtg\""),
                ("name", Quoted($"Card {n % prints}")),
                ("set_code", "\"TST\""),
                ("collector_number", Quoted($"{n % prints + 1}")),
                ("catalog_print_id", Quoted(printIds[n % prints]))))
        ]);
        var (pipeline, provider) = database.Imports();

        GrimoireBackupImportPlan preview;
        using (var log = new NpgsqlCommandLog())
        {
            preview = Assert.IsType<GrimoireBackupImportPlan>(
                await pipeline.PreviewAsync(provider, file, CollectionBackupFormat.MergeMode, CollectionImportPlanInput.UseIds, CollectionBackupDatabase.Owner, Cancellation));
            Assert.True(log.CatalogCommands.Count <= bound, string.Join("\n", log.CatalogCommands));
            Assert.NotEmpty(log.CatalogCommands);
        }

        Assert.True(preview.Complete);
        Assert.Equal(copies, preview.Backup.Totals.CopiesToCreate);
        using (var log = new NpgsqlCommandLog())
        {
            var outcome = await pipeline.ApplyAsync(
                provider,
                file,
                CollectionBackupFormat.MergeMode,
                CollectionImportPlanInput.UseIds,
                preview.PreviewFingerprint,
                CollectionBackupDatabase.Owner,
                DiagnosticEvents.CollectionBrowserTransport,
                Cancellation);
            var applied = Assert.IsType<GrimoireBackupImportApplied>(Assert.IsType<CollectionImportApplyOutcome.Applied>(outcome).Result);
            Assert.Equal(copies, applied.CopiesCreated);
            Assert.True(log.CatalogCommands.Count <= 2 * bound, string.Join("\n", log.CatalogCommands));
            Assert.NotEmpty(log.CatalogCommands);
        }

        Assert.Equal(copies, (await database.CopiesAsync(CollectionBackupDatabase.Owner, Cancellation)).Count);
    }

    private static JsonElement Section(JsonElement preview) => preview.GetProperty("grimoireBackup");

    /// <summary>The ids of <paramref name="owner"/>'s copies, in ascending order.</summary>
    private async Task<Guid[]> CopyIdsAsync(Guid owner)
    {
        var text = await fixture.ScalarAdminAsync<string>(
            $"SELECT coalesce(string_agg(id::text, ',' ORDER BY id::text), '') FROM public.cards WHERE user_id = '{owner}'",
            Cancellation);
        return text.Length == 0 ? [] : [.. text.Split(',').Select(Guid.Parse)];
    }

    private static async Task<JsonElement> PreviewAsync(AccountBrowser browser, HttpRequestMessage request)
    {
        using (request)
        {
            using var response = await browser.SendAsync(request, Cancellation);
            return await CollectionBackupImportRequests.OkAsync(response, Cancellation);
        }
    }

    private static string[] Codes(JsonElement preview) =>
        [.. Section(preview).GetProperty("issues").EnumerateArray().Select(static issue => issue.GetProperty("code").GetString()!)];

    /// <summary>Previews <paramref name="file"/> until the host has observed the seeded catalog; 30 seconds covers a slow runner.</summary>
    private static async Task<JsonElement> CompletePreviewAsync(AccountBrowser browser, byte[] file, string? noAccountIds = null)
    {
        JsonElement preview = default;
        for (var attempt = 0; attempt < 300; attempt++)
        {
            using var response = await browser.SendAsync(
                CollectionBackupImportRequests.PreviewRequest(browser, file, noAccountIds: noAccountIds),
                Cancellation);
            preview = await CollectionBackupImportRequests.OkAsync(response, Cancellation);
            if (!Codes(preview).Contains("catalog_not_synced"))
            {
                break;
            }

            await Task.Delay(100, Cancellation);
        }

        Assert.True(preview.GetProperty("complete").GetBoolean(), preview.ToString());
        return preview;
    }
}
