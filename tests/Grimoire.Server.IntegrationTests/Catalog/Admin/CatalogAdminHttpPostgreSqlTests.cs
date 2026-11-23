using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Features.Catalog.Internal.Admin;
using Grimoire.Server.Features.Catalog.Internal.Jobs;
using Grimoire.Server.Features.Operations.Internal.Retention;
using Grimoire.Server.IntegrationTests.Accounts;
using Grimoire.Server.IntegrationTests.Accounts.Provider;
using Grimoire.Server.IntegrationTests.Catalog.Operations;
using Grimoire.Server.IntegrationTests.Catalog.Summaries;
using Grimoire.Server.IntegrationTests.OpenApi;
using Grimoire.Server.IntegrationTests.Persistence;

namespace Grimoire.Server.IntegrationTests.Catalog.Admin;

/// <summary>
/// Task 5.1's transport contract against the real web host on PostgreSQL 16: the public
/// <c>POST /api/v1/admin/catalog/mtg/import</c> (public-api "Target Administrator Catalog
/// Import" and the baseline "Administrator Catalog Import Contract"), its scope-then-role order
/// ("Reject a non-administrator catalog importer", "Demote an administrator after token
/// issuance", identity-and-access "Use an administrator scope without the role"), the browser
/// <c>/app-api/admin/**</c> routes and their denial of a non-administrator (identity-and-access
/// "Open an administrator feature as a non-administrator"), the session's
/// <c>isAdministrator</c>, and the administrator-action events, which never carry a body or a
/// server-local path.
/// </summary>
[Collection(CatalogOperationsPostgreSqlTestGroup.Name)]
public sealed class CatalogAdminHttpPostgreSqlTests(PostgreSqlFixture fixture)
{
    private const string PublicPath = CatalogAdminEndpoints.PublicImportPath;
    private const string BrowserImportPath = "/app-api/admin/catalog/mtg/import";
    private const string PricingPath = "/app-api/admin/catalog/mtg/pricing-refresh";
    private const string ConsolePath = "/app-api/admin/operations/console";
    private const string JobPath = "/app-api/admin/operations/jobs/{id}";
    private const string Json = "application/json";
    private const string Problem = "application/problem+json";
    private const string AdminScope = "openid " + ApiScopes.CatalogAdmin;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    /// <summary>
    /// "Return the target job identity" and baseline "Return an accepted import summary" and
    /// "Default an omitted force flag at the transport boundary": a <c>202</c> with the whole
    /// snake_case summary under <c>data</c>, the new job row's id, and <c>force</c> false.
    /// </summary>
    [Fact]
    public async Task AnAcceptedImportReturnsTheTargetJobSummary()
    {
        await using var admin = await AdminHost.StartAsync(fixture);
        var token = await admin.AdministratorTokenAsync("importer@example.test");

        using var response = await admin.ImportAsync(token, """{"source": "snapshot"}""");
        using var body = await ReadJsonAsync(response, HttpStatusCode.Accepted, Json);

        Assert.Equal(["data"], body.RootElement.EnumerateObject().Select(static member => member.Name));
        PublicOpenApiDocument.AssertConformsDeeply(PublicPath, 202, Json, body.RootElement, "post");
        var data = body.RootElement.GetProperty("data");
        var id = await admin.ScalarAsync<long>($"SELECT max(id) FROM grimoire_operations.jobs WHERE kind = '{CatalogJobKinds.RefreshKind}'");
        Assert.Equal(id, data.GetProperty("id").GetInt64());
        Assert.Equal(41, data.EnumerateObject().Count());
        Assert.Equal(CatalogJobKinds.RefreshKind, data.GetProperty("worker").GetString());
        Assert.Equal(CatalogJobKinds.RefreshQueue, data.GetProperty("queue").GetString());
        Assert.Equal(("card_data", "Card Data"), (data.GetProperty("domain").GetString(), data.GetProperty("domain_label").GetString()));
        Assert.Equal(("catalog_refresh", "Snapshot refresh"), (data.GetProperty("operation").GetString(), data.GetProperty("operation_label").GetString()));
        Assert.Equal(("available", "Queued"), (data.GetProperty("state").GetString(), data.GetProperty("state_label").GetString()));
        Assert.Equal("snapshot", data.GetProperty("source_kind").GetString());
        Assert.False(data.GetProperty("conflict").GetBoolean());
        Assert.Equal(JsonValueKind.Null, data.GetProperty("import_id").ValueKind);
        Assert.Equal(JsonValueKind.Null, data.GetProperty("pricing_refresh_id").ValueKind);
        foreach (var computed in new[] { "activity_at", "is_open_failure", "error_summary" })
        {
            Assert.False(data.TryGetProperty(computed, out _), computed);
        }

        Assert.Equal("""{"force": false, "source_kind": "snapshot"}""", await admin.ArgsAsync(id));

        var enqueued = Assert.Single(admin.Host.Logs.Entries, static entry => entry.EventId.Id == 1520);
        Assert.Contains("transport=api_v1", enqueued.Message, StringComparison.Ordinal);
        Assert.Contains("outcome=enqueued", enqueued.Message, StringComparison.Ordinal);
        Assert.Contains($"jobId={id}", enqueued.Message, StringComparison.Ordinal);

        // A seed import is the other source; its label is pinned too.
        await admin.ClearRefreshQueueAsync();
        using var seed = await admin.ImportAsync(token, """{"source": "seed"}""");
        using var seedBody = await ReadJsonAsync(seed, HttpStatusCode.Accepted, Json);
        Assert.Equal("Seed refresh", seedBody.RootElement.GetProperty("data").GetProperty("operation_label").GetString());
    }

    /// <summary>
    /// "Reuse incomplete import work on the target": a forced snapshot while an unforced one
    /// is incomplete answers <c>202</c> with the existing job, <c>conflict</c> true, and that
    /// job's <c>force</c> still false.
    /// </summary>
    [Fact]
    public async Task IncompleteImportWorkIsReused()
    {
        await using var admin = await AdminHost.StartAsync(fixture);
        var token = await admin.AdministratorTokenAsync("reuser@example.test");

        using var first = await admin.ImportAsync(token, """{"source": "snapshot"}""");
        using var firstBody = await ReadJsonAsync(first, HttpStatusCode.Accepted, Json);
        using var second = await admin.ImportAsync(token, """{"source": "snapshot", "force": true}""");
        using var secondBody = await ReadJsonAsync(second, HttpStatusCode.Accepted, Json);

        var id = firstBody.RootElement.GetProperty("data").GetProperty("id").GetInt64();
        var reused = secondBody.RootElement.GetProperty("data");
        Assert.Equal(id, reused.GetProperty("id").GetInt64());
        Assert.True(reused.GetProperty("conflict").GetBoolean());
        PublicOpenApiDocument.AssertConformsDeeply(PublicPath, 202, Json, secondBody.RootElement, "post");
        Assert.Equal(1L, await admin.RefreshJobCountAsync());
        Assert.Equal("""{"force": false, "source_kind": "snapshot"}""", await admin.ArgsAsync(id));
        Assert.Contains(admin.Host.Logs.Entries, static entry => entry.EventId.Id == 1520 && entry.Message.Contains("outcome=conflict", StringComparison.Ordinal));
    }

    /// <summary>
    /// "Normalize loosely typed request values": <c>" Snapshot "</c>, <c>force</c> as
    /// <c>"yes"</c>, and a blank <c>from_file</c> enqueue a plain snapshot refresh; <c>"1"</c>
    /// is truthy.
    /// </summary>
    [Fact]
    public async Task LooselyTypedValuesAreNormalized()
    {
        await using var admin = await AdminHost.StartAsync(fixture);
        var token = await admin.AdministratorTokenAsync("loose@example.test");

        using var loose = await admin.ImportAsync(token, """{"source": " Snapshot ", "force": "yes", "from_file": "   "}""");
        using var looseBody = await ReadJsonAsync(loose, HttpStatusCode.Accepted, Json);
        var id = looseBody.RootElement.GetProperty("data").GetProperty("id").GetInt64();
        Assert.Equal("snapshot", looseBody.RootElement.GetProperty("data").GetProperty("source_kind").GetString());
        Assert.Equal("""{"force": false, "source_kind": "snapshot"}""", await admin.ArgsAsync(id));

        await admin.ClearRefreshQueueAsync();
        using var truthy = await admin.ImportAsync(token, """{"source": "SEED", "force": "1", "sets_from_file": 7}""");
        using var truthyBody = await ReadJsonAsync(truthy, HttpStatusCode.Accepted, Json);
        Assert.Equal(
            """{"force": true, "source_kind": "seed"}""",
            await admin.ArgsAsync(truthyBody.RootElement.GetProperty("data").GetProperty("id").GetInt64()));
    }

    /// <summary>
    /// Baseline "Reject an unsupported import source" and "Submit an import body that is not
    /// an object": each answers <c>422</c> with a message array under
    /// <c>errors.source_kind</c>, and nothing is enqueued.
    /// </summary>
    [Fact]
    public async Task AMissingUnsupportedOrNonObjectBodyFailsUnderSourceKind()
    {
        await using var admin = await AdminHost.StartAsync(fixture);
        var token = await admin.AdministratorTokenAsync("sources@example.test");

        var cases = new (string? Body, string? ContentType, string Message)[]
        {
            ("""{"source": "bogus"}""", Json, CatalogImportRequestNormalizer.InvalidMessage),
            ("""{"source": 3}""", Json, CatalogImportRequestNormalizer.InvalidMessage),
            ("""{"force": true}""", Json, CatalogImportRequestNormalizer.BlankMessage),
            ("""{"source": "  "}""", Json, CatalogImportRequestNormalizer.BlankMessage),
            (string.Empty, Json, CatalogImportRequestNormalizer.BlankMessage),
            (string.Empty, null, CatalogImportRequestNormalizer.BlankMessage),
            (null, null, CatalogImportRequestNormalizer.BlankMessage),
            ("null", Json, CatalogImportRequestNormalizer.BlankMessage),
            ("""["snapshot"]""", Json, CatalogImportRequestNormalizer.BlankMessage),
            ("\"snapshot\"", Json, CatalogImportRequestNormalizer.BlankMessage)
        };
        foreach (var (body, contentType, message) in cases)
        {
            using var response = await admin.ImportAsync(token, body, contentType);
            using var document = await ReadJsonAsync(response, HttpStatusCode.UnprocessableEntity, Json);
            Assert.Equal(["errors"], document.RootElement.EnumerateObject().Select(static member => member.Name));
            var errors = document.RootElement.GetProperty("errors");
            Assert.Equal(["source_kind"], errors.EnumerateObject().Select(static member => member.Name));
            Assert.Equal([message], errors.GetProperty("source_kind").EnumerateArray().Select(static entry => entry.GetString()));
            PublicOpenApiDocument.AssertConformsDeeply(PublicPath, 422, Json, document.RootElement, "post");
        }

        Assert.Equal(0L, await admin.RefreshJobCountAsync());
        var rejected = admin.Host.Logs.Entries.Where(static entry => entry.EventId.Id == 1521).ToList();
        Assert.Equal(cases.Length, rejected.Count);
        Assert.All(rejected, static entry => Assert.Contains("fields=source_kind", entry.Message, StringComparison.Ordinal));
        Assert.DoesNotContain(admin.Host.Logs.Entries, static entry => entry.Message.Contains("bogus", StringComparison.Ordinal));
    }

    /// <summary>
    /// "Submit malformed JSON or another media type", and an oversized body: <c>400</c>,
    /// <c>415</c>, and <c>413</c>, each with string <c>errors.detail</c>, enqueueing nothing.
    /// </summary>
    [Fact]
    public async Task MalformedForeignAndOversizedBodiesAreRefused()
    {
        await using var admin = await AdminHost.StartAsync(fixture);
        var token = await admin.AdministratorTokenAsync("bodies@example.test");
        var oversized = "{\"source\": \"snapshot\", \"pad\": \"" + new string('x', CatalogAdminEndpoints.MaxBodyBytes) + "\"}";

        var cases = new (string Body, string ContentType, HttpStatusCode Status, string Detail)[]
        {
            ("{\"source\": ", Json, HttpStatusCode.BadRequest, CatalogAdminEndpoints.MalformedBodyDetail),
            ("source=snapshot", "application/x-www-form-urlencoded", HttpStatusCode.UnsupportedMediaType, CatalogAdminEndpoints.UnsupportedMediaTypeDetail),
            ("""{"source": "snapshot"}""", "text/plain", HttpStatusCode.UnsupportedMediaType, CatalogAdminEndpoints.UnsupportedMediaTypeDetail),
            (oversized, Json, HttpStatusCode.RequestEntityTooLarge, CatalogAdminEndpoints.BodyTooLargeDetail),

            // An invalid source too: the size refusal comes before validation, so no 422 and no 1521.
            (oversized.Replace("snapshot", "bogus", StringComparison.Ordinal), Json, HttpStatusCode.RequestEntityTooLarge, CatalogAdminEndpoints.BodyTooLargeDetail)
        };
        foreach (var (body, contentType, status, detail) in cases)
        {
            using var response = await admin.ImportAsync(token, body, contentType);
            using var document = await ReadJsonAsync(response, status, Json);
            Assert.Equal(["errors"], document.RootElement.EnumerateObject().Select(static member => member.Name));
            Assert.Equal(["detail"], document.RootElement.GetProperty("errors").EnumerateObject().Select(static member => member.Name));
            Assert.Equal(detail, document.RootElement.GetProperty("errors").GetProperty("detail").GetString());
            Assert.True(response.Headers.Contains(TargetProblemResultsTraceHeader));
            PublicOpenApiDocument.AssertConformsDeeply(PublicPath, (int)status, Json, document.RootElement, "post");
        }

        Assert.Equal(0L, await admin.RefreshJobCountAsync());
        Assert.Equal(
            ["reason=malformed", "reason=unsupported_media_type", "reason=unsupported_media_type", "reason=too_large", "reason=too_large"],
            admin.Host.Logs.Entries.Where(static entry => entry.EventId.Id == 1522)
                .Select(static entry => entry.Message[entry.Message.IndexOf("reason=", StringComparison.Ordinal)..]));
        Assert.DoesNotContain(admin.Host.Logs.Entries, static entry => entry.Message.Contains("xxxxxxxx", StringComparison.Ordinal));
        Assert.DoesNotContain(admin.Host.Logs.Entries, static entry => entry.EventId.Id == 1521);
    }

    /// <summary>
    /// "Refuse a path outside the import directory" and "Refuse a file on a seed request": a
    /// relative path, a directory, and a link out of <c>Catalog:ImportDirectory</c> fail under
    /// the field's own name; a confined file is stored canonical; a seed with a file fails
    /// under <c>from_file</c>. No log carries a directory path.
    /// </summary>
    [Fact]
    public async Task ServerLocalPathsAreConfinedToTheImportDirectory()
    {
        await using var admin = await AdminHost.StartAsync(fixture);
        var token = await admin.AdministratorTokenAsync("paths@example.test");
        var cards = admin.WriteFile("cards.json");
        var sets = admin.WriteFile("sets.json");
        var subdirectory = Directory.CreateDirectory(Path.Combine(admin.Directory, "nested")).FullName;
        var outside = Directory.CreateTempSubdirectory("grimoire-outside-").FullName;
        try
        {
            var outsideFile = Path.Combine(outside, "secret-sets.json");
            await File.WriteAllTextAsync(outsideFile, "[]", Cancellation);
            var link = Path.Combine(admin.Directory, "linked-sets.json");
            File.CreateSymbolicLink(link, outsideFile);

            foreach (var refused in new[] { "sets.json", subdirectory, link })
            {
                using var response = await admin.ImportAsync(
                    token,
                    JsonSerializer.Serialize(new Dictionary<string, object> { ["source"] = "snapshot", ["sets_from_file"] = refused }));
                using var document = await ReadJsonAsync(response, HttpStatusCode.UnprocessableEntity, Json);
                var errors = document.RootElement.GetProperty("errors");
                Assert.Equal(["sets_from_file"], errors.EnumerateObject().Select(static member => member.Name));
                Assert.Single(errors.GetProperty("sets_from_file").EnumerateArray());
                PublicOpenApiDocument.AssertConformsDeeply(PublicPath, 422, Json, document.RootElement, "post");
            }

            using (var seed = await admin.ImportAsync(
                       token,
                       JsonSerializer.Serialize(new Dictionary<string, object> { ["source"] = "seed", ["from_file"] = cards })))
            using (var document = await ReadJsonAsync(seed, HttpStatusCode.UnprocessableEntity, Json))
            {
                var errors = document.RootElement.GetProperty("errors");
                Assert.Equal(["from_file"], errors.EnumerateObject().Select(static member => member.Name));
                Assert.Equal(
                    [CatalogImportRequestNormalizer.SnapshotOnlyMessage],
                    errors.GetProperty("from_file").EnumerateArray().Select(static entry => entry.GetString()));
            }

            Assert.Equal(0L, await admin.RefreshJobCountAsync());

            using var accepted = await admin.ImportAsync(
                token,
                JsonSerializer.Serialize(new Dictionary<string, object> { ["source"] = "snapshot", ["from_file"] = cards, ["sets_from_file"] = " " + sets + " " }));
            using var acceptedBody = await ReadJsonAsync(accepted, HttpStatusCode.Accepted, Json);
            var id = acceptedBody.RootElement.GetProperty("data").GetProperty("id").GetInt64();
            using var args = JsonDocument.Parse(await admin.ArgsAsync(id));
            foreach (var (member, name) in new[] { ("from_file", "/cards.json"), ("sets_from_file", "/sets.json") })
            {
                var stored = args.RootElement.GetProperty(member).GetString()!;
                Assert.True(Path.IsPathRooted(stored), member);
                Assert.EndsWith(name, stored, StringComparison.Ordinal);
                Assert.Equal(stored.Trim(), stored);
            }

            var enqueued = Assert.Single(admin.Host.Logs.Entries, static entry => entry.EventId.Id == 1520);
            Assert.Contains("fromFile=True", enqueued.Message, StringComparison.Ordinal);
            Assert.Contains("setsFromFile=True", enqueued.Message, StringComparison.Ordinal);
            foreach (var entry in admin.Host.Logs.Entries)
            {
                Assert.DoesNotContain(admin.Directory, entry.Message, StringComparison.Ordinal);
                Assert.DoesNotContain(outside, entry.Message, StringComparison.Ordinal);
            }
        }
        finally
        {
            Directory.Delete(outside, recursive: true);
        }
    }

    /// <summary>
    /// "Check the scope before administrator status": a caller with neither the scope nor the
    /// role gets the <c>insufficient_scope</c> envelope naming <c>catalog:admin</c>; no token
    /// is the <c>401</c> envelope.
    /// </summary>
    [Fact]
    public async Task TheScopeIsCheckedBeforeAdministratorStatus()
    {
        await using var admin = await AdminHost.StartAsync(fixture);
        var reader = await ProviderFlowTestSupport.CreateUserAsync(fixture, "reader@example.test", Cancellation);
        var tokens = await admin.Host.SignInAsync(reader, Cancellation, "openid " + ApiScopes.CatalogRead);

        using (var response = await admin.ImportAsync(tokens.AccessToken, """{"source": "snapshot"}"""))
        using (var document = await ReadJsonAsync(response, HttpStatusCode.Forbidden, Json))
        {
            var errors = document.RootElement.GetProperty("errors");
            Assert.Equal(PublicApiFailures.InsufficientScopeDetail, errors.GetProperty("detail").GetString());
            Assert.Equal([ApiScopes.CatalogAdmin], errors.GetProperty("required_scopes").EnumerateArray().Select(static scope => scope.GetString()));
            Assert.Equal(PublicApiFailures.InsufficientScopeChallenge, Assert.Single(response.Headers.GetValues("WWW-Authenticate")));
            PublicOpenApiDocument.AssertConformsDeeply(PublicPath, 403, Json, document.RootElement, "post");
        }

        using (var response = await admin.ImportAsync(null, """{"source": "snapshot"}"""))
        using (var document = await ReadJsonAsync(response, HttpStatusCode.Unauthorized, Json))
        {
            Assert.Equal(PublicApiFailures.InvalidTokenDetail, document.RootElement.GetProperty("errors").GetProperty("detail").GetString());
            PublicOpenApiDocument.AssertConformsDeeply(PublicPath, 401, Json, document.RootElement, "post");
        }

        Assert.Equal(0L, await admin.RefreshJobCountAsync());
    }

    /// <summary>
    /// "Reject a non-administrator catalog importer", "Demote an administrator after token
    /// issuance", and identity-and-access "Use an administrator scope without the role": a
    /// token issued with <c>catalog:admin</c> keeps the scope after its user is demoted, and the
    /// import answers the administrator <c>403</c> with <c>errors.detail</c> and enqueues
    /// nothing. The provider never issues the scope to a non-administrator, so demotion is how
    /// a non-administrator holds it.
    /// </summary>
    [Fact]
    public async Task AScopeWithoutTheRoleIsRefused()
    {
        await using var admin = await AdminHost.StartAsync(fixture);
        await ProviderFlowTestSupport.CreateUserAsync(fixture, "remaining.admin@example.test", Cancellation, administrator: true);
        var demoted = await ProviderFlowTestSupport.CreateUserAsync(fixture, "demoted.importer@example.test", Cancellation, administrator: true);
        var tokens = await admin.Host.SignInAsync(demoted, Cancellation, AdminScope);
        Assert.Contains(ApiScopes.CatalogAdmin, tokens.Scope!.Split(' '));

        await admin.ExecuteAsync($"UPDATE public.users SET is_admin = false WHERE id = '{demoted}'");

        using var response = await admin.ImportAsync(tokens.AccessToken, """{"source": "snapshot"}""");
        using var document = await ReadJsonAsync(response, HttpStatusCode.Forbidden, Json);
        Assert.Equal(["detail"], document.RootElement.GetProperty("errors").EnumerateObject().Select(static member => member.Name));
        Assert.Equal(PublicApiFailures.AdministratorRequiredDetail, document.RootElement.GetProperty("errors").GetProperty("detail").GetString());
        Assert.Empty(response.Headers.WwwAuthenticate);
        PublicOpenApiDocument.AssertConformsDeeply(PublicPath, 403, Json, document.RootElement, "post");
        Assert.Equal(0L, await admin.RefreshJobCountAsync());
        Assert.DoesNotContain(admin.Host.Logs.Entries, static entry => entry.EventId.Id is 1520 or 1521);
    }

    /// <summary>
    /// The session reports <c>isAdministrator</c> on every answer, read from the user row:
    /// false when anonymous or not an administrator, true once promoted.
    /// </summary>
    [Fact]
    public async Task SessionStatusCarriesIsAdministrator()
    {
        await using var admin = await AdminHost.StartAsync(fixture);
        var browser = new AccountBrowser(admin.Host.Client);

        using (var anonymous = await browser.SessionAsync(Cancellation))
        {
            Assert.False(anonymous.RootElement.GetProperty("isAdministrator").GetBoolean());
        }

        var user = await browser.SignInAsync(admin.Host.Mailer, "session.flag@example.test", Cancellation);
        using (var member = await browser.SessionAsync(Cancellation))
        {
            Assert.True(member.RootElement.GetProperty("authenticated").GetBoolean());
            Assert.False(member.RootElement.GetProperty("isAdministrator").GetBoolean());
            TargetOpenApiDocument.AssertConformsDeeply("/app-api/account/session", 200, Json, member.RootElement);
        }

        await admin.ExecuteAsync($"UPDATE public.users SET is_admin = true WHERE id = '{user}'");
        using var promoted = await browser.SessionAsync(Cancellation);
        Assert.True(promoted.RootElement.GetProperty("isAdministrator").GetBoolean());
        TargetOpenApiDocument.AssertConformsDeeply("/app-api/account/session", 200, Json, promoted.RootElement);
    }

    /// <summary>
    /// identity-and-access "Open an administrator feature as a non-administrator": a signed-in
    /// non-administrator gets the <c>forbidden</c> Problem on every browser administrator route
    /// (the SPA's denial redirect keys on it), an anonymous caller the <c>unauthenticated</c>
    /// one, and an administrator's bearer token never authorizes <c>/app-api</c>.
    /// </summary>
    [Fact]
    public async Task BrowserAdministratorRoutesDenyEveryoneElse()
    {
        await using var admin = await AdminHost.StartAsync(fixture);
        var administrator = await ProviderFlowTestSupport.CreateUserAsync(fixture, "bearer.admin@example.test", Cancellation, administrator: true);
        var tokens = await admin.Host.SignInAsync(administrator, Cancellation, AdminScope);
        var member = new AccountBrowser(admin.Host.Client);
        await member.SignInAsync(admin.Host.Mailer, "member@example.test", Cancellation);
        var anonymous = new AccountBrowser(admin.Host.Client);
        await anonymous.FetchAntiforgeryAsync(Cancellation);

        var routes = new (HttpMethod Method, string Path)[]
        {
            (HttpMethod.Post, ConsolePath),
            (HttpMethod.Get, "/app-api/admin/operations/jobs/1"),
            (HttpMethod.Post, BrowserImportPath),
            (HttpMethod.Post, PricingPath),
            (HttpMethod.Post, "/app-api/admin/operations/jobs/1/retry"),
            (HttpMethod.Post, "/app-api/admin/operations/jobs/1/cancel")
        };
        foreach (var (method, path) in routes)
        {
            using (var forbidden = await SendBrowserAsync(member, method, path, """{"source": "snapshot"}"""))
            {
                await AssertProblemAsync(forbidden, HttpStatusCode.Forbidden, "urn:grimoire:problem:forbidden");
            }

            using (var unauthenticated = await SendBrowserAsync(anonymous, method, path, """{"source": "snapshot"}"""))
            {
                await AssertProblemAsync(unauthenticated, HttpStatusCode.Unauthorized, "urn:grimoire:problem:unauthenticated");
            }

            using var request = new HttpRequestMessage(method, path);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokens.AccessToken);
            if (method == HttpMethod.Post)
            {
                request.Content = new StringContent("""{"source": "snapshot"}""", Encoding.UTF8, Json);
            }

            using var bearer = await admin.Host.Client.SendAsync(request, Cancellation);
            await AssertProblemAsync(bearer, HttpStatusCode.Unauthorized, "urn:grimoire:problem:unauthenticated");
        }

        Assert.Equal(0L, await admin.RefreshJobCountAsync());
    }

    /// <summary>
    /// The browser import: the camelCase summary with <c>conflict</c> on reuse, validation
    /// <c>400</c>s keyed <c>sourceKind</c>, <c>fromFile</c>, and <c>setsFromFile</c>, a non-JSON
    /// body read as empty, and the antiforgery and expected-user protections.
    /// </summary>
    [Fact]
    public async Task TheBrowserImportFollowsTheAdministratorContract()
    {
        await using var admin = await AdminHost.StartAsync(fixture);
        var browser = await admin.AdministratorBrowserAsync("browser.importer@example.test");
        var cards = admin.WriteFile("cards.json");

        using (var accepted = await browser.PostJsonAsync(BrowserImportPath, new { source = "snapshot" }, Cancellation))
        using (var body = await ReadJsonAsync(accepted, HttpStatusCode.Accepted, Json))
        {
            TargetOpenApiDocument.AssertConformsDeeply(BrowserImportPath, 202, Json, body.RootElement, "post");
            Assert.Equal(41, body.RootElement.EnumerateObject().Count());
            Assert.Equal(
                await admin.ScalarAsync<long>("SELECT max(id) FROM grimoire_operations.jobs"),
                body.RootElement.GetProperty("id").GetInt64());
            Assert.Equal(("card_data", "Card Data"), (body.RootElement.GetProperty("domain").GetString(), body.RootElement.GetProperty("domainLabel").GetString()));
            Assert.Equal(("Snapshot refresh", "Queued"), (body.RootElement.GetProperty("operationLabel").GetString(), body.RootElement.GetProperty("stateLabel").GetString()));
            Assert.False(body.RootElement.GetProperty("conflict").GetBoolean());
            Assert.False(body.RootElement.TryGetProperty("activityAt", out _));
        }

        using (var reused = await browser.PostJsonAsync(BrowserImportPath, new { source = "snapshot", force = true }, Cancellation))
        using (var body = await ReadJsonAsync(reused, HttpStatusCode.Accepted, Json))
        {
            Assert.True(body.RootElement.GetProperty("conflict").GetBoolean());
        }

        Assert.Contains(admin.Host.Logs.Entries, static entry => entry.EventId.Id == 1520 && entry.Message.Contains("transport=app_api", StringComparison.Ordinal));

        var invalid = new (string Body, string ContentType, string Field, string Message)[]
        {
            ("{}", Json, "sourceKind", CatalogImportRequestNormalizer.BlankMessage),
            ("""{"source": "bogus"}""", Json, "sourceKind", CatalogImportRequestNormalizer.InvalidMessage),
            ("{\"source\": ", Json, "sourceKind", CatalogImportRequestNormalizer.BlankMessage),
            ("source=snapshot", "application/x-www-form-urlencoded", "sourceKind", CatalogImportRequestNormalizer.BlankMessage),
            (JsonSerializer.Serialize(new { source = "seed", fromFile = cards }), Json, "fromFile", CatalogImportRequestNormalizer.SnapshotOnlyMessage),
            (JsonSerializer.Serialize(new { source = "snapshot", setsFromFile = "relative.json" }), Json, "setsFromFile", "must be an absolute path")
        };
        foreach (var (body, contentType, field, message) in invalid)
        {
            using var response = await SendBrowserAsync(browser, HttpMethod.Post, BrowserImportPath, body, contentType);
            using var problem = await AssertProblemAsync(response, HttpStatusCode.BadRequest, "urn:grimoire:problem:validation");
            Assert.Equal("The import request is invalid.", problem.RootElement.GetProperty("title").GetString());
            var errors = problem.RootElement.GetProperty("errors");
            Assert.Equal([field], errors.EnumerateObject().Select(static member => member.Name));
            Assert.Equal([message], errors.GetProperty(field).EnumerateArray().Select(static entry => entry.GetString()));
            TargetOpenApiDocument.AssertConformsDeeply(BrowserImportPath, 400, Problem, problem.RootElement, "post");
        }

        using (var unprotected = await browser.PostJsonAsync(BrowserImportPath, new { source = "seed" }, Cancellation, antiforgery: false))
        {
            await AssertProblemAsync(unprotected, HttpStatusCode.BadRequest, "urn:grimoire:problem:antiforgery");
        }

        var expected = browser.ExpectedUser;
        browser.ExpectedUser = Guid.NewGuid();
        using (var changed = await browser.PostJsonAsync(BrowserImportPath, new { source = "seed" }, Cancellation))
        {
            await AssertProblemAsync(changed, HttpStatusCode.Conflict, "urn:grimoire:problem:principal-changed");
        }

        browser.ExpectedUser = expected;

        var oversized = "{\"source\": \"snapshot\", \"pad\": \"" + new string('x', CatalogAdminEndpoints.MaxBodyBytes) + "\"}";
        using (var tooLarge = await SendBrowserAsync(browser, HttpMethod.Post, BrowserImportPath, oversized, Json))
        using (var problem = await AssertProblemAsync(tooLarge, HttpStatusCode.RequestEntityTooLarge, "urn:grimoire:problem:payload-too-large"))
        {
            TargetOpenApiDocument.AssertConformsDeeply(BrowserImportPath, 413, Problem, problem.RootElement, "post");
        }

        // A demotion mid-session takes effect on the next request: the session reads is_admin each time.
        await admin.ExecuteAsync("UPDATE public.users SET is_admin = false WHERE email = 'browser.importer@example.test'");
        using (var demoted = await browser.PostJsonAsync(BrowserImportPath, new { source = "seed" }, Cancellation))
        {
            await AssertProblemAsync(demoted, HttpStatusCode.Forbidden, "urn:grimoire:problem:forbidden");
        }

        Assert.Equal(1L, await admin.RefreshJobCountAsync());
    }

    /// <summary>
    /// Pricing-only work waits for a ready catalog: <c>409</c> <c>catalog-not-ready</c> with no
    /// job, then a <c>202</c> pricing summary once a completed import exists.
    /// </summary>
    [Fact]
    public async Task PricingRefreshWaitsForAReadyCatalog()
    {
        await using var admin = await AdminHost.StartAsync(fixture);
        var browser = await admin.AdministratorBrowserAsync("pricing.admin@example.test");

        using (var refused = await browser.PostJsonAsync(PricingPath, new { }, Cancellation))
        {
            using var problem = await AssertProblemAsync(refused, HttpStatusCode.Conflict, CatalogAdminProblemTypes.CatalogNotReady);
            Assert.Equal("Complete a catalog refresh before queuing pricing-only work.", problem.RootElement.GetProperty("title").GetString());
            TargetOpenApiDocument.AssertConformsDeeply(PricingPath, 409, Problem, problem.RootElement, "post");
        }

        Assert.Equal(0L, await admin.ScalarAsync<long>($"SELECT count(*) FROM grimoire_operations.jobs WHERE kind = '{CatalogJobKinds.PricingRefreshKind}'"));
        Assert.Single(admin.Host.Logs.Entries, static entry => entry.EventId.Id == 1524);

        await admin.SeedAsync(RecurringWorkSeed.Import(Guid.NewGuid(), finishedAt: DateTimeOffset.UtcNow.AddDays(-1)));
        using var accepted = await browser.PostJsonAsync(PricingPath, new { }, Cancellation);
        using var body = await ReadJsonAsync(accepted, HttpStatusCode.Accepted, Json);
        TargetOpenApiDocument.AssertConformsDeeply(PricingPath, 202, Json, body.RootElement, "post");
        Assert.Equal(("pricing", "Pricing"), (body.RootElement.GetProperty("domain").GetString(), body.RootElement.GetProperty("domainLabel").GetString()));
        Assert.Equal(("pricing_refresh", "Pricing refresh"), (body.RootElement.GetProperty("operation").GetString(), body.RootElement.GetProperty("operationLabel").GetString()));
        Assert.Equal(CatalogJobKinds.PricingRefreshKind, body.RootElement.GetProperty("worker").GetString());
        Assert.Single(admin.Host.Logs.Entries, static entry => entry.EventId.Id == 1523);
    }

    /// <summary>
    /// Job reads and recovery: a known refresh job, <c>job-not-found</c> for a missing id, a
    /// malformed id, or another kind; cancel and retry by state, with <c>job-ineligible</c>
    /// carrying the current summary; and the administrator recorded as the 1610 actor.
    /// </summary>
    [Fact]
    public async Task JobsAreReadRetriedAndCancelledByState()
    {
        await using var admin = await AdminHost.StartAsync(fixture);
        var browser = await admin.AdministratorBrowserAsync("jobs.admin@example.test");
        var queued = await admin.InsertJobAsync(CatalogJobKinds.RefreshKind, "available");
        var discarded = await admin.InsertJobAsync(CatalogJobKinds.PricingRefreshKind, "discarded");
        var signal = await admin.InsertJobAsync(CatalogJobKinds.SignalKind, "discarded");

        // "An administrator requests the detail of a non-catalog job" and "retries or cancels a
        // non-catalog job": a retry-eligible and a cancel-eligible prune job, so only the kind refuses them.
        var discardedPrune = await admin.InsertJobAsync(JobPruneHandler.Kind, "discarded");
        var availablePrune = await admin.InsertJobAsync(JobPruneHandler.Kind, "available");
        var prunes = new Dictionary<long, string>
        {
            [discardedPrune] = await admin.RowAsync(discardedPrune),
            [availablePrune] = await admin.RowAsync(availablePrune)
        };
        foreach (var prune in prunes.Keys)
        {
            using (var detail = await SendBrowserAsync(browser, HttpMethod.Get, Job(prune)))
            using (var problem = await AssertProblemAsync(detail, HttpStatusCode.NotFound, CatalogAdminProblemTypes.JobNotFound))
            {
                TargetOpenApiDocument.AssertConformsDeeply(JobPath, 404, Problem, problem.RootElement);
            }

            foreach (var action in new[] { "retry", "cancel" })
            {
                using var response = await browser.PostJsonAsync($"{Job(prune)}/{action}", new { }, Cancellation);
                using var problem = await AssertProblemAsync(response, HttpStatusCode.NotFound, CatalogAdminProblemTypes.JobNotFound);
                TargetOpenApiDocument.AssertConformsDeeply($"{JobPath}/{action}", 404, Problem, problem.RootElement, "post");
            }

            Assert.Equal(prunes[prune], await admin.RowAsync(prune));
        }

        using (var read = await SendBrowserAsync(browser, HttpMethod.Get, Job(queued)))
        using (var body = await ReadJsonAsync(read, HttpStatusCode.OK, Json))
        {
            TargetOpenApiDocument.AssertConformsDeeply(JobPath, 200, Json, body.RootElement);
            Assert.Equal(queued, body.RootElement.GetProperty("id").GetInt64());
            Assert.Equal("Queued", body.RootElement.GetProperty("stateLabel").GetString());
        }

        foreach (var missing in new[] { "999999", "abc", "0", "-1", signal.ToString(CultureInfo.InvariantCulture) })
        {
            using var response = await SendBrowserAsync(browser, HttpMethod.Get, $"/app-api/admin/operations/jobs/{missing}");
            using var problem = await AssertProblemAsync(response, HttpStatusCode.NotFound, CatalogAdminProblemTypes.JobNotFound);
            Assert.Equal("The job was not found.", problem.RootElement.GetProperty("title").GetString());
            TargetOpenApiDocument.AssertConformsDeeply(JobPath, 404, Problem, problem.RootElement);
        }

        using (var cancelled = await browser.PostJsonAsync(Job(queued) + "/cancel", new { }, Cancellation))
        using (var body = await ReadJsonAsync(cancelled, HttpStatusCode.OK, Json))
        {
            TargetOpenApiDocument.AssertConformsDeeply(JobPath + "/cancel", 200, Json, body.RootElement, "post");
            Assert.Equal(("cancelled", "Cancelled"), (body.RootElement.GetProperty("state").GetString(), body.RootElement.GetProperty("stateLabel").GetString()));
        }

        foreach (var (action, title) in new[]
                 {
                     ("cancel", "The job cannot be cancelled in its current state."),
                     ("retry", "The job cannot be retried in its current state.")
                 })
        {
            using var response = await browser.PostJsonAsync($"{Job(queued)}/{action}", new { }, Cancellation);
            using var problem = await AssertProblemAsync(response, HttpStatusCode.Conflict, CatalogAdminProblemTypes.JobIneligible);
            Assert.Equal(title, problem.RootElement.GetProperty("title").GetString());
            var job = problem.RootElement.GetProperty("job");
            Assert.Equal(queued, job.GetProperty("id").GetInt64());
            Assert.Equal("cancelled", job.GetProperty("state").GetString());
            TargetOpenApiDocument.AssertConformsDeeply($"{JobPath}/{action}", 409, Problem, problem.RootElement, "post");
        }

        using (var retried = await browser.PostJsonAsync(Job(discarded) + "/retry", new { }, Cancellation))
        using (var body = await ReadJsonAsync(retried, HttpStatusCode.OK, Json))
        {
            TargetOpenApiDocument.AssertConformsDeeply(JobPath + "/retry", 200, Json, body.RootElement, "post");
            Assert.Equal(("available", "Queued"), (body.RootElement.GetProperty("state").GetString(), body.RootElement.GetProperty("stateLabel").GetString()));
            Assert.Equal("pricing", body.RootElement.GetProperty("domain").GetString());
        }

        foreach (var action in new[] { "retry", "cancel" })
        {
            using var response = await browser.PostJsonAsync($"{Job(signal)}/{action}", new { }, Cancellation);
            await AssertProblemAsync(response, HttpStatusCode.NotFound, CatalogAdminProblemTypes.JobNotFound);
        }

        Assert.Equal("discarded", await admin.ScalarAsync<string>($"SELECT state FROM grimoire_operations.jobs WHERE id = {signal}"));
        var actions = admin.Host.Logs.Entries.Where(static entry => entry.EventId.Id == 1610).ToList();
        Assert.NotEmpty(actions);
        Assert.All(actions, entry => Assert.Contains($"actor={browser.ExpectedUser!.Value:D}", entry.Message, StringComparison.Ordinal));
    }

    /// <summary>
    /// "An administrator is demoted while the console is open": after a console load, the
    /// administrator loses <c>is_admin</c>; a retry of an eligible discarded job and a cancel of an
    /// eligible available job from that session both answer <c>403</c> <c>forbidden</c>, and
    /// neither job row changes or logs a recovery action.
    /// </summary>
    [Fact]
    public async Task ADemotedAdministratorCannotRetryOrCancelFromAnOpenConsole()
    {
        await using var admin = await AdminHost.StartAsync(fixture);
        var browser = await admin.AdministratorBrowserAsync("demoted.operator@example.test");
        var discarded = await admin.InsertJobAsync(CatalogJobKinds.RefreshKind, "discarded");
        var available = await admin.InsertJobAsync(CatalogJobKinds.PricingRefreshKind, "available");

        using (var loaded = await browser.PostJsonAsync(ConsolePath, new { }, Cancellation))
        {
            Assert.Equal(HttpStatusCode.OK, loaded.StatusCode);
        }

        var before = (await admin.RowAsync(discarded), await admin.RowAsync(available));
        await admin.ExecuteAsync("UPDATE public.users SET is_admin = false WHERE email = 'demoted.operator@example.test'");

        using (var retry = await browser.PostJsonAsync(Job(discarded) + "/retry", new { }, Cancellation))
        {
            await AssertProblemAsync(retry, HttpStatusCode.Forbidden, "urn:grimoire:problem:forbidden");
        }

        using (var cancel = await browser.PostJsonAsync(Job(available) + "/cancel", new { }, Cancellation))
        {
            await AssertProblemAsync(cancel, HttpStatusCode.Forbidden, "urn:grimoire:problem:forbidden");
        }

        Assert.Equal(before, (await admin.RowAsync(discarded), await admin.RowAsync(available)));
        Assert.Equal(("discarded", "available"), (
            await admin.ScalarAsync<string>($"SELECT state FROM grimoire_operations.jobs WHERE id = {discarded}"),
            await admin.ScalarAsync<string>($"SELECT state FROM grimoire_operations.jobs WHERE id = {available}")));
        Assert.DoesNotContain(admin.Host.Logs.Entries, static entry => entry.EventId.Id == 1610);
    }

    /// <summary>
    /// analytics-and-operations "Pricing triggers are enumerated", for the REST import: with a
    /// ready catalog, snapshot, forced, reused, seed, and refused imports never create a
    /// <c>catalog.pricing_refresh</c> job.
    /// </summary>
    [Fact]
    public async Task TheRestImportNeverEnqueuesPricing()
    {
        await using var admin = await AdminHost.StartAsync(fixture);
        await admin.SeedAsync(RecurringWorkSeed.Import(Guid.NewGuid(), finishedAt: DateTimeOffset.UtcNow.AddDays(-1)));
        var token = await admin.AdministratorTokenAsync("no.pricing@example.test");
        var cards = admin.WriteFile("cards.json");

        foreach (var (body, status) in new[]
                 {
                     ("""{"source": "snapshot"}""", HttpStatusCode.Accepted),
                     ("""{"source": "snapshot", "force": true}""", HttpStatusCode.Accepted),
                     ("""{"source": "pricing"}""", HttpStatusCode.UnprocessableEntity)
                 })
        {
            using var response = await admin.ImportAsync(token, body);
            Assert.Equal(status, response.StatusCode);
        }

        await admin.ClearRefreshQueueAsync();
        using (var seed = await admin.ImportAsync(token, """{"source": "seed", "force": true}"""))
        {
            Assert.Equal(HttpStatusCode.Accepted, seed.StatusCode);
        }

        await admin.ClearRefreshQueueAsync();
        using (var local = await admin.ImportAsync(token, JsonSerializer.Serialize(new { source = "snapshot", from_file = cards })))
        {
            Assert.Equal(HttpStatusCode.Accepted, local.StatusCode);
        }

        Assert.Equal(3L, await admin.RefreshJobCountAsync());
        Assert.Equal(0L, await CatalogAdminTestSupport.PricingJobCountAsync(fixture, Cancellation));
        Assert.Equal(3L, await admin.ScalarAsync<long>("SELECT count(*) FROM grimoire_operations.jobs"));
    }

    /// <summary>The console load: the three sections, conforming to the document, and event 1525.</summary>
    [Fact]
    public async Task TheConsoleLoadsItsThreeSections()
    {
        await using var admin = await AdminHost.StartAsync(fixture);
        var browser = await admin.AdministratorBrowserAsync("console.admin@example.test");
        await admin.SeedAsync(RecurringWorkSeed.Import(Guid.NewGuid(), finishedAt: DateTimeOffset.UtcNow.AddDays(-1)));
        await admin.InsertJobAsync(CatalogJobKinds.RefreshKind, "available");

        using var response = await browser.PostJsonAsync(ConsolePath, new { }, Cancellation);
        using var body = await ReadJsonAsync(response, HttpStatusCode.OK, Json);

        TargetOpenApiDocument.AssertConformsDeeply(ConsolePath, 200, Json, body.RootElement, "post");
        Assert.Equal(["refreshHealth", "cardData", "pricing"], body.RootElement.EnumerateObject().Select(static member => member.Name));
        foreach (var section in body.RootElement.EnumerateObject())
        {
            Assert.False(section.Value.GetProperty("degraded").GetBoolean(), section.Name);
        }

        Assert.True(body.RootElement.GetProperty("pricing").GetProperty("value").GetProperty("catalogReady").GetBoolean());
        Assert.Single(body.RootElement.GetProperty("cardData").GetProperty("value").GetProperty("recentJobs").EnumerateArray());
        var loaded = Assert.Single(admin.Host.Logs.Entries, static entry => entry.EventId.Id == 1525);
        Assert.Contains("outcome=loaded", loaded.Message, StringComparison.Ordinal);
    }

    private const string TargetProblemResultsTraceHeader = "X-Trace-Id";

    private static string Job(long id) => "/app-api/admin/operations/jobs/" + id.ToString(CultureInfo.InvariantCulture);

    private static async Task<HttpResponseMessage> SendBrowserAsync(
        AccountBrowser browser,
        HttpMethod method,
        string path,
        string? body = null,
        string contentType = Json)
    {
        using var request = new HttpRequestMessage(method, path);
        if (method != HttpMethod.Get)
        {
            request.Content = new StringContent(body ?? "{}", Encoding.UTF8);
            request.Content.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
            if (browser.AntiforgeryToken is { } antiforgery)
            {
                request.Headers.Add("X-XSRF-TOKEN", antiforgery);
            }

            if (browser.ExpectedUser is { } expected)
            {
                request.Headers.Add("X-Grimoire-Expected-User", expected.ToString("D"));
            }
        }

        return await browser.SendAsync(request, Cancellation);
    }

    private static async Task<JsonDocument> ReadJsonAsync(HttpResponseMessage response, HttpStatusCode status, string mediaType)
    {
        var text = await response.Content.ReadAsStringAsync(Cancellation);
        Assert.True(response.StatusCode == status, $"Expected {(int)status}, got {(int)response.StatusCode}: {text}");
        Assert.Equal(mediaType, response.Content.Headers.ContentType?.MediaType);
        return JsonDocument.Parse(text);
    }

    private static async Task<JsonDocument> AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string type)
    {
        var document = await ReadJsonAsync(response, status, Problem);
        Assert.Equal(type, document.RootElement.GetProperty("type").GetString());
        Assert.Equal((int)status, document.RootElement.GetProperty("status").GetInt32());
        return document;
    }

    /// <summary>A web host whose <c>Catalog:ImportDirectory</c> is a fresh temporary directory.</summary>
    private sealed class AdminHost : IAsyncDisposable
    {
        private readonly PostgreSqlFixture _fixture;

        private AdminHost(PostgreSqlFixture fixture, ProviderTestHost host, string directory)
        {
            _fixture = fixture;
            Host = host;
            Directory = directory;
        }

        public ProviderTestHost Host { get; }

        public string Directory { get; }

        public static async Task<AdminHost> StartAsync(PostgreSqlFixture fixture)
        {
            var directory = System.IO.Directory.CreateTempSubdirectory("grimoire-admin-").FullName;
            var host = await ProviderTestHost.StartAsync(
                fixture,
                Cancellation,
                new Dictionary<string, string?> { ["Catalog:ImportDirectory"] = directory });
            return new AdminHost(fixture, host, directory);
        }

        public async Task<string> AdministratorTokenAsync(string email)
        {
            var administrator = await ProviderFlowTestSupport.CreateUserAsync(_fixture, email, Cancellation, administrator: true);
            return (await Host.SignInAsync(administrator, Cancellation, AdminScope)).AccessToken;
        }

        public async Task<AccountBrowser> AdministratorBrowserAsync(string email)
        {
            var browser = new AccountBrowser(Host.Client);
            var user = await browser.SignInAsync(Host.Mailer, email, Cancellation);
            await ExecuteAsync($"UPDATE public.users SET is_admin = true WHERE id = '{user}'");
            return browser;
        }

        public async Task<HttpResponseMessage> ImportAsync(string? token, string? body, string? contentType = Json)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, PublicPath);
            if (body is not null)
            {
                request.Content = new StringContent(body, Encoding.UTF8);
                request.Content.Headers.ContentType = contentType is null ? null : MediaTypeHeaderValue.Parse(contentType);
            }

            if (token is not null)
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            }

            return await Host.Client.SendAsync(request, Cancellation);
        }

        public string WriteFile(string name)
        {
            var path = Path.Combine(Directory, name);
            File.WriteAllText(path, "[]");
            return path;
        }

        public Task ExecuteAsync(string sql) => _fixture.ExecuteTargetAdminAsync(sql, Cancellation);

        public Task SeedAsync(string sql) => _fixture.ExecuteTargetMigratorAsync(sql, Cancellation);

        public Task<T> ScalarAsync<T>(string sql) => _fixture.ScalarTargetAdminAsync<T>(sql, Cancellation);

        public Task<long> RefreshJobCountAsync() => CatalogAdminTestSupport.RefreshJobCountAsync(_fixture, Cancellation);

        public Task<string> ArgsAsync(long id) => CatalogAdminTestSupport.ArgsAsync(_fixture, id, Cancellation);

        public Task<string> RowAsync(long id) => CatalogAdminTestSupport.RowAsync(_fixture, id, Cancellation);

        /// <summary>Cancels incomplete refresh work, so the next import starts its own job.</summary>
        public Task ClearRefreshQueueAsync() =>
            ExecuteAsync(
                $"UPDATE grimoire_operations.jobs SET state = 'cancelled', cancelled_at = now() " +
                $"WHERE kind = '{CatalogJobKinds.RefreshKind}' AND state IN ('available', 'scheduled', 'executing', 'retryable')");

        public Task<long> InsertJobAsync(string kind, string state) =>
            CatalogAdminTestSupport.InsertJobAsync(_fixture, kind, state, Cancellation);

        public async ValueTask DisposeAsync()
        {
            await Host.DisposeAsync();
            try
            {
                System.IO.Directory.Delete(Directory, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }
}
