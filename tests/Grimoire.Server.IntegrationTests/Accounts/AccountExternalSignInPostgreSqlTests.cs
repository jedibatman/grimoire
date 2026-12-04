using System.Net;
using System.Text.Json;
using Grimoire.Server.Features.Accounts.Internal.External;
using Grimoire.Server.Features.Accounts.Internal.Mail;
using Grimoire.Server.IntegrationTests.Diagnostics;
using Grimoire.Server.IntegrationTests.OpenApi;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Grimoire.Server.IntegrationTests.Accounts;

/// <summary>
/// Upstream OpenID Connect sign-in, linking, approval, and unlinking through the real
/// composition root against PostgreSQL 16 and an in-process provider: the Upstream OIDC
/// row of the security table.
/// </summary>
[Collection(AccountsExternalPostgreSqlTestGroup.Name)]
public sealed class AccountExternalSignInPostgreSqlTests(PostgreSqlFixture fixture) : IDisposable
{
    private const string Slug = "test";
    private const string Label = "Test Provider";
    private const string IssuerOrigin = "http://localhost:4100";
    private const string SettingsPath = "/app-api/account/settings";
    private const string PreviewPath = "/app-api/account/external-approvals/preview";
    private const string ApprovalConsumePath = "/app-api/account/external-approvals/consume";
    private const string UnlinkPath = "/app-api/account/external-identities/{id}";
    private const string ApprovalMarker = "/users/external-identities/confirm/";
    private const string ProblemJson = "application/problem+json";

    private readonly CapturingAccountMailer _mailer = new();
    private readonly TestLogCollectorProvider _logs = new();
    private readonly ShiftedTimeProvider _time = new();

    public void Dispose()
    {
        _logs.Dispose();
    }

    [Fact]
    public async Task VerifiedEmailProvisionsAConfirmedUserAndTheSameIssuerAndSubjectSignsItInAgain()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var issuer = await TestOidcIssuer.StartAsync(cancellationToken);
        issuer.Email = "New.Upstream@Example.TEST";
        await using var host = await StartAsync([(Slug, issuer, null)], cancellationToken);
        var browser = host.Browser();
        browser.AcceptLanguage = "en-GB";
        await browser.FetchAntiforgeryAsync(cancellationToken);

        // The start: a form post that answers 302 to the provider with PKCE, state, nonce,
        // response_mode=query, and the callback built from Identity:Issuer.
        using (var start = await PostStartAsync(browser, Slug, link: false, "/cards?page=2", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Found, start.StatusCode);
            AssertAuthHeaders(start);
            var correlation = Assert.Single(CookiesNamed(start, ExternalAuthentication.CorrelationCookiePrefix));
            var nonce = Assert.Single(CookiesNamed(start, ExternalAuthentication.NonceCookiePrefix));
            foreach (var cookie in new[] { correlation, nonce })
            {
                Assert.True(cookie.HttpOnly);
                Assert.Equal(Microsoft.Net.Http.Headers.SameSiteMode.Lax, cookie.SameSite);
                Assert.False(cookie.Secure);
            }

            Assert.StartsWith(issuer.Authority + "/authorize?", start.Headers.Location!.ToString(), StringComparison.Ordinal);
            var callback = await ProviderAsync(host, start.Headers.Location!, cancellationToken);
            var completePath = await LocationAsync(browser, callback, cancellationToken, AssertAuthHeaders);
            Assert.Equal($"/auth/{Slug}/complete", completePath);
            Assert.Equal($"/cards?page=2", await LocationAsync(browser, completePath, cancellationToken, AssertAuthHeaders));
        }

        var query = Assert.Single(issuer.AuthorizationRequests);
        Assert.Equal("code", query["response_type"]);
        // Query is the code flow's default response mode, so the handler may omit it; never form_post.
        Assert.Equal("query", query.GetValueOrDefault("response_mode", "query"));
        Assert.Equal("S256", query["code_challenge_method"]);
        Assert.Equal("openid profile email", query["scope"]);
        Assert.Equal($"{IssuerOrigin}/auth/{Slug}/callback", query["redirect_uri"]);
        Assert.False(string.IsNullOrEmpty(query["state"]));
        Assert.False(string.IsNullOrEmpty(query["nonce"]));
        Assert.False(query.ContainsKey("request_uri"));
        Assert.Equal(["client_secret_basic"], issuer.TokenClientAuthentications);

        var userId = Assert.NotNull(await browser.SessionUserAsync(cancellationToken));
        Assert.Null(browser.Cookies.GetValueOrDefault(ExternalTicketCookie.CookieName));
        Assert.Equal(1L, await ScalarAsync<long>(
            $"SELECT count(*) FROM public.users WHERE id = '{userId}' AND email = 'new.upstream@example.test' AND confirmed_at IS NOT NULL AND hashed_password IS NULL AND preferred_locale = 'en-GB' AND is_admin = false AND product_tier = 'free'",
            cancellationToken));
        Assert.Equal(1L, await ScalarAsync<long>(
            $"SELECT count(*) FROM public.external_identities WHERE user_id = '{userId}' AND provider = '{Slug}' AND issuer = '{issuer.Authority}' AND subject = '{issuer.Subject}' AND email = 'new.upstream@example.test' AND email_verified AND last_used_at IS NOT NULL AND claims ->> 'name' = 'Upstream User'",
            cancellationToken));
        Assert.Equal(1L, await ScalarAsync<long>(
            $"SELECT count(*) FROM grimoire_identity.browser_sessions WHERE user_id = '{userId}' AND authentication_method = 'external:{Slug}' AND NOT remember",
            cancellationToken));

        // The same issuer and subject sign the same user in, whatever email it now reports.
        issuer.Email = "changed.upstream@example.test";
        var again = host.Browser();
        Assert.Equal("/", await RunAsync(host, again, Slug, cancellationToken));
        Assert.Equal(userId, await again.SessionUserAsync(cancellationToken));
        Assert.Equal(1L, await ScalarAsync<long>("SELECT count(*) FROM public.users", cancellationToken));
        Assert.Equal(1L, await ScalarAsync<long>(
            $"SELECT count(*) FROM public.external_identities WHERE email = 'changed.upstream@example.test'",
            cancellationToken));

        var identity = _logs.Entries.Where(static entry => entry.Category == "Grimoire.Server.Identity").ToArray();
        Assert.Contains(identity, static entry => entry.EventId.Id == 1414 && Equals(entry.Properties["outcome"], "redirected") && Equals(entry.Properties["provider"], Slug));
        Assert.Contains(identity, entry => entry.EventId.Id == 1416 && Equals(entry.Properties["outcome"], "provisioned") && Equals(entry.Properties["userId"], userId));
        Assert.Contains(identity, entry => entry.EventId.Id == 1416 && Equals(entry.Properties["outcome"], "signed_in") && Equals(entry.Properties["userId"], userId));
        Assert.Contains(identity, static entry => entry.EventId.Id == 1402 && Equals(entry.Properties["method"], $"external:{Slug}"));

        // Nothing from the upstream exchange reaches a log: no code, token, state, nonce,
        // subject, email, or client secret, and the handler's own category is silent.
        Assert.DoesNotContain(_logs.Entries, static entry => entry.Category.StartsWith(ExternalAuthentication.HandlerLogCategory, StringComparison.Ordinal));
        var emitted = string.Join('\n', _logs.Entries.Select(static entry => entry.SearchableText));
        string[] secrets =
        [
            .. issuer.IssuedValues,
            issuer.ClientSecret,
            issuer.Subject,
            "upstream@example.test",
            query["state"],
            query["nonce"],
            query["code_challenge"]
        ];
        foreach (var secret in secrets)
        {
            Assert.DoesNotContain(secret, emitted, StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>The truthy <c>email_verified</c> values provision; anything else is unverified.</summary>
    [Theory]
    [InlineData("bool:true", true)]
    [InlineData("string:true", true)]
    [InlineData("string:TRUE", true)]
    [InlineData("int:1", true)]
    [InlineData("string:1", true)]
    [InlineData("bool:false", false)]
    [InlineData("string:false", false)]
    [InlineData("string:yes", false)]
    [InlineData("int:0", false)]
    [InlineData("omitted", false)]
    public async Task OnlyAVerifiedEmailProvisionsAnAccount(string emailVerified, bool provisions)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var issuer = await TestOidcIssuer.StartAsync(cancellationToken);
        issuer.Email = "verified.check@example.test";
        issuer.EmailVerified = emailVerified switch
        {
            "omitted" => null,
            _ when emailVerified.StartsWith("bool:", StringComparison.Ordinal) => bool.Parse(emailVerified[5..]),
            _ when emailVerified.StartsWith("int:", StringComparison.Ordinal) => int.Parse(emailVerified[4..], System.Globalization.CultureInfo.InvariantCulture),
            _ => emailVerified["string:".Length..]
        };
        await using var host = await StartAsync([(Slug, issuer, null)], cancellationToken);
        var browser = host.Browser();

        var location = await RunAsync(host, browser, Slug, cancellationToken);

        Assert.Equal(provisions ? "/" : "/users/log-in?reason=external-email-unverified", location);
        Assert.Equal(provisions ? 1L : 0L, await ScalarAsync<long>("SELECT count(*) FROM public.users", cancellationToken));
        Assert.Equal(provisions ? 1L : 0L, await ScalarAsync<long>("SELECT count(*) FROM public.external_identities", cancellationToken));
        Assert.Equal(provisions, await browser.SessionUserAsync(cancellationToken) is not null);
    }

    [Fact]
    public async Task MissingEmailCreatesNothing()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var issuer = await TestOidcIssuer.StartAsync(cancellationToken);
        issuer.Email = null;
        await using var host = await StartAsync([(Slug, issuer, null)], cancellationToken);
        var browser = host.Browser();

        Assert.Equal("/users/log-in?reason=external-email-missing", await RunAsync(host, browser, Slug, cancellationToken));
        Assert.Equal(0L, await ScalarAsync<long>("SELECT count(*) FROM public.users", cancellationToken));
        Assert.Null(await browser.SessionUserAsync(cancellationToken));
    }

    /// <summary>
    /// A verified email that an existing user owns never merges: it mails that user a
    /// 15-minute approval link and creates nothing. The preview consumes nothing; the
    /// consumption links the identity once and signs the browser in.
    /// </summary>
    [Fact]
    public async Task ExistingEmailTakesTheApprovalPathWithNoLink()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var issuer = await TestOidcIssuer.StartAsync(cancellationToken);
        await using var host = await StartAsync([(Slug, issuer, null)], cancellationToken);
        var ownerId = await SeedUserAsync("owner@example.test", cancellationToken);
        issuer.Email = "OWNER@example.test";
        var browser = host.Browser();

        Assert.Equal(
            "/users/log-in?reason=external-approval-sent",
            await RunAsync(host, browser, Slug, cancellationToken, returnUrl: "/collection"));
        Assert.Null(browser.SessionCookie);
        Assert.Equal(0L, await ScalarAsync<long>("SELECT count(*) FROM public.external_identities", cancellationToken));
        Assert.Equal(1L, await ScalarAsync<long>("SELECT count(*) FROM public.users", cancellationToken));
        Assert.Equal(1L, await ScalarAsync<long>(
            $"SELECT count(*) FROM grimoire_identity.one_time_tokens WHERE user_id = '{ownerId}' AND purpose = 'external_approval' AND expires_at - created_at = interval '15 minutes' AND consumed_at IS NULL",
            cancellationToken));
        var message = Assert.Single(_mailer.To("owner@example.test"));
        Assert.Equal("Confirm external sign-in", message.Subject);
        Assert.Contains(Label, message.Text, StringComparison.Ordinal);
        Assert.Contains($"{IssuerOrigin}{ApprovalMarker}", message.Text, StringComparison.Ordinal);
        var token = ApprovalTokenOf(message);

        // The stored approval keeps the email and its verification status and drops the
        // upstream claims map (the provider reported a name, among others).
        using (var payload = JsonDocument.Parse(await ScalarAsync<string>(
                   $"SELECT payload::text FROM grimoire_identity.one_time_tokens WHERE user_id = '{ownerId}' AND purpose = 'external_approval'",
                   cancellationToken)))
        {
            Assert.Equal(
                ["email", "emailVerified", "issuer", "provider", "returnUrl", "subject"],
                payload.RootElement.EnumerateObject().Select(static property => property.Name).Order(StringComparer.Ordinal));
            Assert.Equal("owner@example.test", payload.RootElement.GetProperty("email").GetString());
            Assert.True(payload.RootElement.GetProperty("emailVerified").GetBoolean());
            Assert.Equal(Slug, payload.RootElement.GetProperty("provider").GetString());
            Assert.Equal(issuer.Authority, payload.RootElement.GetProperty("issuer").GetString());
            Assert.Equal(issuer.Subject, payload.RootElement.GetProperty("subject").GetString());
            Assert.DoesNotContain("Upstream User", payload.RootElement.GetRawText(), StringComparison.Ordinal);
        }

        // Preview: the label only, any number of times, nothing consumed.
        var approver = host.Browser();
        await approver.FetchAntiforgeryAsync(cancellationToken);
        for (var attempt = 0; attempt < 2; attempt++)
        {
            using var preview = await approver.PostJsonAsync(PreviewPath, new { token }, cancellationToken);
            var body = await preview.Content.ReadAsStringAsync(cancellationToken);
            Assert.True(preview.StatusCode == HttpStatusCode.OK, body);
            using var json = JsonDocument.Parse(body);
            AppOpenApiDocument.AssertConformsToResponse(PreviewPath, 200, "application/json", json.RootElement, "post");
            Assert.Equal(Label, json.RootElement.GetProperty("label").GetString());
            Assert.Single(json.RootElement.EnumerateObject());
        }

        using (var bad = await approver.PostJsonAsync(PreviewPath, new { token = token[..^2] + "AA" }, cancellationToken))
        {
            await AssertProblemAsync(bad, HttpStatusCode.BadRequest, "urn:grimoire:problem:invalid-link", PreviewPath, "post");
        }

        using (var consumed = await approver.PostJsonAsync(ApprovalConsumePath, new { token }, cancellationToken))
        {
            var body = await consumed.Content.ReadAsStringAsync(cancellationToken);
            Assert.True(consumed.StatusCode == HttpStatusCode.OK, body);
            using var json = JsonDocument.Parse(body);
            AppOpenApiDocument.AssertConformsToResponse(ApprovalConsumePath, 200, "application/json", json.RootElement, "post");
            Assert.Equal(ownerId, json.RootElement.GetProperty("userId").GetGuid());
            Assert.Equal("/collection", json.RootElement.GetProperty("next").GetString());
        }

        Assert.Equal(ownerId, await approver.SessionUserAsync(cancellationToken));
        Assert.Equal(1L, await ScalarAsync<long>(
            $"SELECT count(*) FROM public.external_identities WHERE user_id = '{ownerId}' AND issuer = '{issuer.Authority}' AND subject = '{issuer.Subject}' AND email = 'owner@example.test' AND email_verified AND claims = '{{}}'::jsonb",
            cancellationToken));

        // Single use, and the preview applies the same checks.
        await approver.FetchAntiforgeryAsync(cancellationToken);
        using (var replay = await approver.PostJsonAsync(ApprovalConsumePath, new { token }, cancellationToken))
        {
            await AssertProblemAsync(replay, HttpStatusCode.BadRequest, "urn:grimoire:problem:invalid-link", ApprovalConsumePath, "post");
        }

        using (var after = await approver.PostJsonAsync(PreviewPath, new { token }, cancellationToken))
        {
            await AssertProblemAsync(after, HttpStatusCode.BadRequest, "urn:grimoire:problem:invalid-link", PreviewPath, "post");
        }

        // Now linked: the next upstream sign-in goes straight in.
        var next = host.Browser();
        Assert.Equal("/", await RunAsync(host, next, Slug, cancellationToken));
        Assert.Equal(ownerId, await next.SessionUserAsync(cancellationToken));
    }

    [Fact]
    public async Task TheSameEmailAtADifferentIssuerNeverMergesAnonymously()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var alpha = await TestOidcIssuer.StartAsync(cancellationToken);
        await using var beta = await TestOidcIssuer.StartAsync(cancellationToken);
        alpha.Email = beta.Email = "shared@example.test";
        beta.Subject = alpha.Subject;
        await using var host = await StartAsync([("alpha", alpha, null), ("beta", beta, null)], cancellationToken);

        var first = host.Browser();
        Assert.Equal("/", await RunAsync(host, first, "alpha", cancellationToken));
        var userId = Assert.NotNull(await first.SessionUserAsync(cancellationToken));

        var second = host.Browser();
        Assert.Equal("/users/log-in?reason=external-approval-sent", await RunAsync(host, second, "beta", cancellationToken));
        Assert.Null(await second.SessionUserAsync(cancellationToken));
        Assert.Equal(1L, await ScalarAsync<long>("SELECT count(*) FROM public.external_identities", cancellationToken));
        Assert.Equal(1L, await ScalarAsync<long>(
            $"SELECT count(*) FROM public.external_identities WHERE user_id = '{userId}' AND issuer = '{alpha.Authority}'",
            cancellationToken));
    }

    /// <summary>
    /// Link intent binds to the user who started it: an identity whose verified email
    /// belongs to another user still links to the starter, and the settings read shows it.
    /// </summary>
    [Fact]
    public async Task LinkIntentLinksToTheStarterEvenWhenTheEmailBelongsToAnotherUser()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var issuer = await TestOidcIssuer.StartAsync(cancellationToken);
        await using var other = await TestOidcIssuer.StartAsync(cancellationToken);
        await using var host = await StartAsync([(Slug, issuer, null), ("other", other, null)], cancellationToken);
        var bystander = await SeedUserAsync("bystander@example.test", cancellationToken);
        issuer.Email = "bystander@example.test";
        var browser = host.Browser();
        var starter = await browser.SignInAsync(_mailer, "starter@example.test", cancellationToken);

        Assert.Equal("/users/settings?reason=external-linked", await RunAsync(host, browser, Slug, cancellationToken, link: true, returnUrl: "/elsewhere"));
        Assert.Equal(starter, await browser.SessionUserAsync(cancellationToken));
        Assert.Equal(1L, await ScalarAsync<long>(
            $"SELECT count(*) FROM public.external_identities WHERE user_id = '{starter}' AND email = 'bystander@example.test'",
            cancellationToken));
        Assert.Equal(0L, await ScalarAsync<long>(
            $"SELECT count(*) FROM public.external_identities WHERE user_id = '{bystander}'",
            cancellationToken));
        Assert.Empty(_mailer.To("bystander@example.test"));

        // Linking the same identity again is already-linked, not a second row.
        await browser.FetchAntiforgeryAsync(cancellationToken);
        Assert.Equal("/users/settings?reason=external-already-linked", await RunAsync(host, browser, Slug, cancellationToken, link: true));
        Assert.Equal(1L, await ScalarAsync<long>("SELECT count(*) FROM public.external_identities", cancellationToken));

        // A second identity at the same provider is refused: one per provider per user.
        issuer.Subject = "another-subject";
        await browser.FetchAntiforgeryAsync(cancellationToken);
        Assert.Equal("/users/settings?reason=external-link-failed", await RunAsync(host, browser, Slug, cancellationToken, link: true));
        Assert.Equal(1L, await ScalarAsync<long>("SELECT count(*) FROM public.external_identities", cancellationToken));

        using var settings = await SendAsync(browser, HttpMethod.Get, SettingsPath, cancellationToken);
        var body = await settings.Content.ReadAsStringAsync(cancellationToken);
        Assert.True(settings.StatusCode == HttpStatusCode.OK, body);
        using var json = JsonDocument.Parse(body);
        AppOpenApiDocument.AssertConformsToResponse(SettingsPath, 200, "application/json", json.RootElement, "get");
        var linked = Assert.Single(json.RootElement.GetProperty("identities").EnumerateArray());
        Assert.Equal(Slug, linked.GetProperty("provider").GetString());
        Assert.Equal(Label, linked.GetProperty("label").GetString());
        Assert.Equal(
            ["other"],
            json.RootElement.GetProperty("linkableProviders").EnumerateArray().Select(static provider => provider.GetProperty("slug").GetString()));
    }

    /// <summary>
    /// An authenticated link binds to the starter whatever the upstream email says: a
    /// missing or unverified email still links, stores the email as reported, and creates
    /// no user.
    /// </summary>
    [Theory]
    [InlineData("missing")]
    [InlineData("unverified")]
    public async Task LinkIntentLinksRegardlessOfTheUpstreamEmail(string email)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var issuer = await TestOidcIssuer.StartAsync(cancellationToken);
        if (email == "missing")
        {
            issuer.Email = null;
        }
        else
        {
            issuer.Email = "Unverified.Upstream@example.test";
            issuer.EmailVerified = false;
        }

        await using var host = await StartAsync([(Slug, issuer, null)], cancellationToken);
        var browser = host.Browser();
        var starter = await browser.SignInAsync(_mailer, "email-agnostic@example.test", cancellationToken);

        Assert.Equal("/users/settings?reason=external-linked", await RunAsync(host, browser, Slug, cancellationToken, link: true));
        Assert.Equal(starter, await browser.SessionUserAsync(cancellationToken));
        Assert.Equal(1L, await ScalarAsync<long>("SELECT count(*) FROM public.users", cancellationToken));
        var stored = email == "missing"
            ? "email IS NULL"
            : "email = 'unverified.upstream@example.test' AND NOT email_verified";
        Assert.Equal(1L, await ScalarAsync<long>(
            $"SELECT count(*) FROM public.external_identities WHERE user_id = '{starter}' AND provider = '{Slug}' AND issuer = '{issuer.Authority}' AND subject = '{issuer.Subject}' AND {stored}",
            cancellationToken));
        Assert.Contains(_logs.Entries, entry =>
            entry.EventId.Id == 1416 && Equals(entry.Properties["outcome"], "linked") && Equals(entry.Properties["userId"], starter));
    }

    /// <summary>
    /// A repeat sign-in of a linked identity records its use at the app clock's instant.
    /// </summary>
    [Fact]
    public async Task ARepeatSignInAdvancesLastUsedAt()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var issuer = await TestOidcIssuer.StartAsync(cancellationToken);
        issuer.Email = "repeat@example.test";
        await using var host = await StartAsync([(Slug, issuer, null)], cancellationToken);
        var first = host.Browser();
        Assert.Equal("/", await RunAsync(host, first, Slug, cancellationToken));
        var userId = Assert.NotNull(await first.SessionUserAsync(cancellationToken));
        var lastUsedSql = $"SELECT floor(extract(epoch FROM last_used_at))::bigint FROM public.external_identities WHERE user_id = '{userId}'";
        var before = await ScalarAsync<long>(lastUsedSql, cancellationToken);

        // Two minutes on, within any token clock skew, and on a whole second.
        var instant = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 120);
        _time.Frozen = instant;
        var again = host.Browser();
        Assert.Equal("/", await RunAsync(host, again, Slug, cancellationToken));
        Assert.Equal(userId, await again.SessionUserAsync(cancellationToken));

        var after = await ScalarAsync<long>(lastUsedSql, cancellationToken);
        Assert.Equal(instant.ToUnixTimeSeconds(), after);
        Assert.True(after > before, $"last_used_at did not advance: {before} then {after}.");
        Assert.Equal(1L, await ScalarAsync<long>("SELECT count(*) FROM public.external_identities", cancellationToken));
    }

    /// <summary>
    /// Log redaction for the linking flows, with every log category at its shipped
    /// level: link start and completion, approval mail, preview, and consumption, and
    /// unlinking. No email, upstream subject, code, token, state, nonce, PKCE value, client
    /// secret, approval or magic-link token, cookie, or antiforgery token reaches any log.
    /// </summary>
    [Fact]
    public async Task LinkingApprovalAndUnlinkLogNoProhibitedValues()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var issuer = await TestOidcIssuer.StartAsync(cancellationToken);
        await using var host = await StartAsync([(Slug, issuer, null)], cancellationToken);
        var observed = new List<string>();
        void Observe(AccountBrowser browser) =>
            observed.AddRange(browser.Cookies.Values.Where(static value => value.Length > 0).Append(browser.AntiforgeryToken ?? string.Empty));

        // Link start and completion, step by step so every ceremony cookie is seen.
        issuer.Email = "Link.Redaction@Example.test";
        var starterSubject = issuer.Subject;
        var browser = host.Browser();
        var starter = await browser.SignInAsync(_mailer, "Starter.Redaction@Example.test", cancellationToken);
        var magicLink = CapturingAccountMailer.TokenOf(_mailer.Messages[^1]);
        Observe(browser);
        var authorize = await StartLocationAsync(browser, Slug, link: true, "/settings-return", cancellationToken);
        Observe(browser);
        var callback = await ProviderAsync(host, authorize, cancellationToken);
        var complete = await LocationAsync(browser, callback, cancellationToken);
        Observe(browser);
        Assert.Equal("/users/settings?reason=external-linked", await LocationAsync(browser, complete, cancellationToken));
        Observe(browser);

        // Approval: a verified email that another user owns, previewed and consumed.
        var ownerId = await SeedUserAsync("approval.owner@example.test", cancellationToken);
        issuer.Subject = "approval-subject-" + Guid.NewGuid().ToString("N");
        var approvalSubject = issuer.Subject;
        issuer.Email = "Approval.Owner@Example.test";
        var anonymous = host.Browser();
        Assert.Equal("/users/log-in?reason=external-approval-sent", await RunAsync(host, anonymous, Slug, cancellationToken));
        Observe(anonymous);
        var approval = ApprovalTokenOf(Assert.Single(_mailer.To("approval.owner@example.test")));
        var approver = host.Browser();
        await approver.FetchAntiforgeryAsync(cancellationToken);
        using (var preview = await approver.PostJsonAsync(PreviewPath, new { token = approval }, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
        }

        using (var consumed = await approver.PostJsonAsync(ApprovalConsumePath, new { token = approval }, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, consumed.StatusCode);
        }

        Assert.Equal(ownerId, await approver.SessionUserAsync(cancellationToken));
        Observe(approver);

        // Unlink the starter's identity: the confirmed email remains a sign-in method.
        var linked = await ScalarAsync<Guid>($"SELECT id FROM public.external_identities WHERE user_id = '{starter}'", cancellationToken);
        using (var unlinked = await SendAsync(browser, HttpMethod.Delete, $"/app-api/account/external-identities/{linked}", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.NoContent, unlinked.StatusCode);
        }

        Observe(browser);

        var identity = _logs.Entries.Where(static entry => entry.Category == "Grimoire.Server.Identity").ToArray();
        Assert.Contains(identity, static entry => entry.EventId.Id == 1414 && Equals(entry.Properties["outcome"], "redirected"));
        Assert.Contains(identity, entry => entry.EventId.Id == 1416 && Equals(entry.Properties["outcome"], "linked") && Equals(entry.Properties["userId"], starter));
        Assert.Contains(identity, entry => entry.EventId.Id == 1416 && Equals(entry.Properties["outcome"], "approval_sent") && Equals(entry.Properties["userId"], ownerId));
        Assert.Contains(identity, entry => entry.EventId.Id == 1417 && Equals(entry.Properties["outcome"], "previewed") && Equals(entry.Properties["userId"], ownerId));
        Assert.Contains(identity, static entry => entry.EventId.Id == 1418);
        Assert.DoesNotContain(_logs.Entries, static entry => entry.Category.StartsWith(ExternalAuthentication.HandlerLogCategory, StringComparison.Ordinal));

        var queries = issuer.AuthorizationRequests.ToArray();
        Assert.Equal(2, queries.Length);
        List<string> prohibited =
        [
            "Link.Redaction@Example.test",
            "Starter.Redaction@Example.test",
            "Approval.Owner@Example.test",
            "link.redaction",
            "starter.redaction",
            "approval.owner",
            starterSubject,
            approvalSubject,
            issuer.ClientSecret,
            magicLink,
            approval,
            .. issuer.IssuedValues,
            .. observed.Where(static value => value.Length >= 8).Distinct(StringComparer.Ordinal)
        ];
        foreach (var query in queries)
        {
            prohibited.Add(query["state"]);
            prohibited.Add(query["nonce"]);
            prohibited.Add(query["code_challenge"]);
        }

        var emitted = string.Join('\n', _logs.Entries.Select(static entry => entry.SearchableText));
        foreach (var value in prohibited)
        {
            Assert.DoesNotContain(value, emitted, StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>
    /// Approval previews have their own per-client limit: past it, the preview answers the
    /// rate-limited problem with <c>Retry-After</c> before any token lookup, and another
    /// connection address keeps its own budget.
    /// </summary>
    [Fact]
    public async Task ApprovalPreviewsHaveTheirOwnPerClientRateLimit()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var issuer = await TestOidcIssuer.StartAsync(cancellationToken);
        await using var host = await StartAsync(
            [(Slug, issuer, null)],
            new Dictionary<string, string?> { ["Identity:RateLimits:ExternalApprovalPreviewsPerMinute"] = "2" },
            cancellationToken);
        await SeedUserAsync("preview.limited@example.test", cancellationToken);
        issuer.Email = "preview.limited@example.test";
        Assert.Equal("/users/log-in?reason=external-approval-sent", await RunAsync(host, host.Browser(), Slug, cancellationToken));
        var token = ApprovalTokenOf(Assert.Single(_mailer.To("preview.limited@example.test")));

        var browser = host.Browser();
        browser.RemoteAddress = "203.0.113.90";
        await browser.FetchAntiforgeryAsync(cancellationToken);
        for (var attempt = 0; attempt < 2; attempt++)
        {
            using var allowed = await browser.PostJsonAsync(PreviewPath, new { token }, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        }

        var previewedBefore = _logs.Entries.Count(static entry => entry.EventId.Id == 1417 && Equals(entry.Properties["outcome"], "previewed"));
        using (var limited = await browser.PostJsonAsync(PreviewPath, new { token }, cancellationToken))
        {
            await AssertProblemAsync(limited, HttpStatusCode.TooManyRequests, "urn:grimoire:problem:rate-limited", PreviewPath, "post");
            Assert.True(limited.Headers.RetryAfter?.Delta > TimeSpan.Zero, "Retry-After is missing.");
        }

        // The refusal came before the endpoint: no preview was recorded for it.
        Assert.Equal(previewedBefore, _logs.Entries.Count(static entry => entry.EventId.Id == 1417 && Equals(entry.Properties["outcome"], "previewed")));
        Assert.Contains(_logs.Entries, static entry =>
            entry.EventId.Id == 1405 &&
            Equals(entry.Properties.GetValueOrDefault("route"), "identity_external_approval_previews") &&
            Equals(entry.Properties.GetValueOrDefault("outcome"), "rate_limited"));

        var neighbour = host.Browser();
        neighbour.RemoteAddress = "203.0.113.91";
        await neighbour.FetchAntiforgeryAsync(cancellationToken);
        using (var other = await neighbour.PostJsonAsync(PreviewPath, new { token }, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, other.StatusCode);
        }

        // Previews consume nothing, limited or not.
        Assert.Equal(1L, await ScalarAsync<long>(
            "SELECT count(*) FROM grimoire_identity.one_time_tokens WHERE purpose = 'external_approval' AND consumed_at IS NULL",
            cancellationToken));
    }

    /// <summary>A link completes only for the browser session that started it.</summary>
    [Theory]
    [InlineData("switched")]
    [InlineData("signed-out")]
    public async Task LinkCompletionWithAChangedSessionFails(string change)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var issuer = await TestOidcIssuer.StartAsync(cancellationToken);
        issuer.Email = "upstream@example.test";
        await using var host = await StartAsync([(Slug, issuer, null)], cancellationToken);
        var browser = host.Browser();
        var starter = await browser.SignInAsync(_mailer, "starter@example.test", cancellationToken);

        var authorize = await StartLocationAsync(browser, Slug, link: true, null, cancellationToken);
        if (change == "switched")
        {
            var switched = await browser.SignInAsync(_mailer, "switched@example.test", cancellationToken);
            Assert.NotEqual(starter, switched);
        }
        else
        {
            using var signedOut = await browser.DeleteSessionAsync(cancellationToken);
            Assert.Equal(HttpStatusCode.NoContent, signedOut.StatusCode);
        }

        var callback = await ProviderAsync(host, authorize, cancellationToken);
        var complete = await LocationAsync(browser, callback, cancellationToken);
        Assert.Equal("/users/settings?reason=external-link-failed", await LocationAsync(browser, complete, cancellationToken));
        Assert.Equal(0L, await ScalarAsync<long>("SELECT count(*) FROM public.external_identities", cancellationToken));
        Assert.Contains(_logs.Entries, static entry => entry.EventId.Id == 1416 && Equals(entry.Properties["outcome"], "session_changed"));
    }

    [Fact]
    public async Task AnIdentityOwnedElsewhereIsNeverMovedOrDuplicated()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var issuer = await TestOidcIssuer.StartAsync(cancellationToken);
        await using var host = await StartAsync([(Slug, issuer, null)], cancellationToken);

        issuer.Email = "owner@example.test";
        var owner = host.Browser();
        Assert.Equal("/", await RunAsync(host, owner, Slug, cancellationToken));
        var ownerId = Assert.NotNull(await owner.SessionUserAsync(cancellationToken));

        var taker = host.Browser();
        var takerId = await taker.SignInAsync(_mailer, "taker@example.test", cancellationToken);
        Assert.Equal("/users/settings?reason=external-identity-taken", await RunAsync(host, taker, Slug, cancellationToken, link: true));
        Assert.Equal(1L, await ScalarAsync<long>(
            $"SELECT count(*) FROM public.external_identities WHERE user_id = '{ownerId}'",
            cancellationToken));
        Assert.Equal(0L, await ScalarAsync<long>(
            $"SELECT count(*) FROM public.external_identities WHERE user_id = '{takerId}'",
            cancellationToken));

        // An approval whose identity another user linked meanwhile changes nothing and stays unconsumed.
        var approverId = await SeedUserAsync("approver@example.test", cancellationToken);
        issuer.Subject = "contested-subject";
        issuer.Email = "approver@example.test";
        Assert.Equal("/users/log-in?reason=external-approval-sent", await RunAsync(host, host.Browser(), Slug, cancellationToken));
        var token = ApprovalTokenOf(Assert.Single(_mailer.To("approver@example.test")));
        await taker.FetchAntiforgeryAsync(cancellationToken);
        Assert.Equal("/users/settings?reason=external-linked", await RunAsync(host, taker, Slug, cancellationToken, link: true));

        var approver = host.Browser();
        await approver.FetchAntiforgeryAsync(cancellationToken);
        using (var conflict = await approver.PostJsonAsync(ApprovalConsumePath, new { token }, cancellationToken))
        {
            await AssertProblemAsync(conflict, HttpStatusCode.Conflict, "urn:grimoire:problem:external-identity-unavailable", ApprovalConsumePath, "post");
        }

        Assert.Null(await approver.SessionUserAsync(cancellationToken));
        Assert.Equal(0L, await ScalarAsync<long>(
            $"SELECT count(*) FROM public.external_identities WHERE user_id = '{approverId}'",
            cancellationToken));
        Assert.Equal(1L, await ScalarAsync<long>(
            $"SELECT count(*) FROM grimoire_identity.one_time_tokens WHERE user_id = '{approverId}' AND consumed_at IS NULL",
            cancellationToken));
    }

    /// <summary>
    /// Every refused start is a <c>303</c> to a fixed page with no body, before any
    /// ceremony state exists and before the provider is contacted: no start without
    /// antiforgery, no unknown provider, no oversized form, and no link without a recent
    /// session. A GET start is the redacted <c>404</c>.
    /// </summary>
    [Fact]
    public async Task StartsAreRefusedBeforeTheProviderIsContacted()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var issuer = await TestOidcIssuer.StartAsync(cancellationToken);
        await using var host = await StartAsync([(Slug, issuer, null)], cancellationToken);
        var browser = host.Browser();

        using (var get = await SendAsync(browser, HttpMethod.Get, $"/auth/{Slug}", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.NotFound, get.StatusCode);
            Assert.Equal(ProblemJson, get.Content.Headers.ContentType?.MediaType);
            AssertAuthHeaders(get);
        }

        // Sign-in starts.
        using (var missing = await PostStartAsync(browser, Slug, link: false, null, cancellationToken))
        {
            await AssertRefusedAsync(missing, "/users/log-in?reason=external-failed");
        }

        await browser.FetchAntiforgeryAsync(cancellationToken);
        using (var unknown = await PostStartAsync(browser, "unknown", link: false, null, cancellationToken))
        {
            await AssertRefusedAsync(unknown, "/users/log-in?reason=external-failed");
        }

        using (var oversized = await PostStartAsync(browser, Slug, link: false, "/" + new string('a', 17 * 1024), cancellationToken))
        {
            await AssertRefusedAsync(oversized, "/users/log-in?reason=external-failed");
        }

        // Link starts.
        using (var anonymousLink = await PostStartAsync(browser, Slug, link: true, null, cancellationToken))
        {
            await AssertRefusedAsync(anonymousLink, "/users/log-in?reason=sign-in-required&returnUrl=/users/settings");
        }

        var userId = await browser.SignInAsync(_mailer, "stale@example.test", cancellationToken);
        var signedInToken = browser.AntiforgeryToken;
        browser.AntiforgeryToken = "not-a-valid-token";
        using (var wrongToken = await PostStartAsync(browser, Slug, link: true, null, cancellationToken))
        {
            await AssertRefusedAsync(wrongToken, "/users/settings?reason=external-link-failed");
        }

        browser.AntiforgeryToken = signedInToken;
        using (var unknownLink = await PostStartAsync(browser, "unknown", link: true, null, cancellationToken))
        {
            await AssertRefusedAsync(unknownLink, "/users/settings?reason=external-link-failed");
        }

        using (var oversizedLink = await PostStartAsync(browser, Slug, link: true, new string('a', 17 * 1024), cancellationToken))
        {
            await AssertRefusedAsync(oversizedLink, "/users/settings?reason=external-link-failed");
        }

        await ExecuteAsync(
            $"UPDATE grimoire_identity.browser_sessions SET authenticated_at = now() - interval '11 minutes' WHERE user_id = '{userId}'",
            cancellationToken);
        using (var stale = await PostStartAsync(browser, Slug, link: true, null, cancellationToken))
        {
            await AssertRefusedAsync(stale, "/users/log-in?reason=reauthentication-required&returnUrl=/users/settings");
        }

        Assert.Empty(issuer.AuthorizationRequests);
        foreach (var outcome in new[] { "antiforgery", "unknown_provider", "payload_too_large", "unauthenticated", "reauthentication_required" })
        {
            Assert.Contains(_logs.Entries, entry => entry.EventId.Id == 1414 && Equals(entry.Properties["outcome"], outcome));
        }
    }

    /// <summary>
    /// The limit refuses before the endpoint runs. A sign-in start posted from Continue
    /// Authorization (<c>?continue=authorize</c>) keeps that mode on the refusal page; a link
    /// start with the same query, or any other value, does not.
    /// </summary>
    [Theory]
    [InlineData(false, "", "/users/log-in?reason=external-rate-limited")]
    [InlineData(true, "", "/users/settings?reason=external-rate-limited")]
    [InlineData(false, "?continue=authorize", "/users/log-in?reason=external-rate-limited&continue=authorize")]
    [InlineData(false, "?continue=Authorize", "/users/log-in?reason=external-rate-limited")]
    [InlineData(false, "?continue=authorize&continue=authorize", "/users/log-in?reason=external-rate-limited")]
    [InlineData(true, "?continue=authorize", "/users/settings?reason=external-rate-limited")]
    public async Task ExternalStartsHaveTheirOwnPerClientRateLimit(bool link, string query, string refusal)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var issuer = await TestOidcIssuer.StartAsync(cancellationToken);
        await using var host = await StartAsync(
            [(Slug, issuer, null)],
            new Dictionary<string, string?> { ["Identity:RateLimits:ExternalStartsPerMinute"] = "2" },
            cancellationToken);
        var browser = host.Browser();
        browser.RemoteAddress = "203.0.113.77";
        if (link)
        {
            await browser.SignInAsync(_mailer, "limited@example.test", cancellationToken);
        }
        else
        {
            await browser.FetchAntiforgeryAsync(cancellationToken);
        }

        for (var attempt = 0; attempt < 2; attempt++)
        {
            using var allowed = await PostStartAsync(browser, Slug, link, null, cancellationToken);
            Assert.Equal(HttpStatusCode.Found, allowed.StatusCode);
        }

        var before = issuer.AuthorizationRequests.Count;
        using (var refused = await PostStartAsync(browser, Slug, link, null, cancellationToken, query))
        {
            await AssertRefusedAsync(refused, refusal);
            Assert.True(refused.Headers.Contains("Retry-After"));
        }

        Assert.Contains(_logs.Entries, static entry =>
            Equals(entry.Properties.GetValueOrDefault("route"), "identity_external_starts") &&
            Equals(entry.Properties.GetValueOrDefault("outcome"), "rate_limited"));
        browser.RemoteAddress = "203.0.113.78";
        using var otherClient = await PostStartAsync(browser, Slug, link, null, cancellationToken);
        Assert.Equal(HttpStatusCode.Found, otherClient.StatusCode);
        Assert.Equal(before, issuer.AuthorizationRequests.Count);
    }

    /// <summary>
    /// Each upstream protocol failure ends on a fixed local page and records a fixed
    /// event; nothing is created and no session is issued.
    /// </summary>
    [Theory]
    [InlineData("wrong-nonce", false)]
    [InlineData("wrong-iss", false)]
    [InlineData("wrong-aud", false)]
    [InlineData("missing-sub", false)]
    [InlineData("missing-state", false)]
    [InlineData("tampered-state", false)]
    [InlineData("missing-correlation-cookie", false)]
    [InlineData("denied", false)]
    [InlineData("wrong-client-authentication", false)]
    [InlineData("wrong-nonce", true)]
    [InlineData("wrong-aud", true)]
    [InlineData("missing-sub", true)]
    [InlineData("tampered-state", true)]
    [InlineData("wrong-client-authentication", true)]
    [InlineData("denied", true)]
    public async Task UpstreamProtocolFailuresEndOnAFixedPage(string failure, bool link)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var issuer = await TestOidcIssuer.StartAsync(cancellationToken);
        issuer.Email = "failure@example.test";
        await using var host = await StartAsync([(Slug, issuer, null)], cancellationToken);
        var browser = host.Browser();
        if (link)
        {
            await browser.SignInAsync(_mailer, "linker@example.test", cancellationToken);
        }
        else
        {
            await browser.FetchAntiforgeryAsync(cancellationToken);
        }

        switch (failure)
        {
            case "wrong-nonce":
                issuer.NonceOverride = "not-the-nonce";
                break;
            case "wrong-iss":
                issuer.IdTokenIssuerOverride = "http://127.0.0.1:9/elsewhere";
                break;
            case "wrong-aud":
                issuer.AudienceOverride = "another-client";
                break;
            case "missing-sub":
                issuer.OmitSubject = true;
                break;
            case "denied":
                issuer.DenyAuthorization = true;
                break;
            case "wrong-client-authentication":
                issuer.ExpectedClientAuthentication = "client_secret_post";
                break;
        }

        var authorize = await StartLocationAsync(browser, Slug, link, null, cancellationToken);
        var callback = await ProviderAsync(host, authorize, cancellationToken);
        if (failure == "missing-state")
        {
            callback = WithQuery(callback, "state", null);
        }
        else if (failure == "tampered-state")
        {
            var state = QueryHelpers.ParseQuery(new Uri("http://localhost" + callback).Query)["state"].ToString();
            callback = WithQuery(callback, "state", state[..^4] + (state.EndsWith("AAAA", StringComparison.Ordinal) ? "BBBB" : "AAAA"));
        }
        else if (failure == "missing-correlation-cookie")
        {
            foreach (var name in browser.Cookies.Keys.Where(static name => name.StartsWith(ExternalAuthentication.CorrelationCookiePrefix, StringComparison.Ordinal)).ToArray())
            {
                browser.Cookies.Remove(name);
            }
        }

        // Without readable state the intent is unknown, so even a link ends on the sign-in page.
        var expected = link && failure is not ("tampered-state" or "missing-state")
            ? "/users/settings?reason=external-link-failed"
            : "/users/log-in?reason=external-failed";
        Assert.Equal(expected, await LocationAsync(browser, callback, cancellationToken, AssertAuthHeaders));
        Assert.Null(browser.Cookies.GetValueOrDefault(ExternalTicketCookie.CookieName));
        Assert.Equal(0L, await ScalarAsync<long>("SELECT count(*) FROM public.external_identities", cancellationToken));
        Assert.Equal(0L, await ScalarAsync<long>("SELECT count(*) FROM public.users WHERE email = 'failure@example.test'", cancellationToken));
        Assert.Contains(_logs.Entries, static entry => entry.EventId.Id == 1415 && Equals(entry.Properties["provider"], Slug));
        Assert.DoesNotContain(_logs.Entries, static entry => entry.Category.StartsWith(ExternalAuthentication.HandlerLogCategory, StringComparison.Ordinal));
        Assert.DoesNotContain(_logs.Entries, static entry => entry.Exception is not null && entry.Category.StartsWith("Grimoire", StringComparison.Ordinal));
        if (!link)
        {
            Assert.Null(await browser.SessionUserAsync(cancellationToken));
        }
    }

    /// <summary>
    /// A replayed callback fails at Grimoire, not at the provider: the old state comes
    /// back with a fresh, valid code for the same authorization request, and Grimoire
    /// refuses it before redeeming that code.
    /// </summary>
    [Fact]
    public async Task AReplayedCallbackOrCompletionFails()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var issuer = await TestOidcIssuer.StartAsync(cancellationToken);
        issuer.Email = "replay@example.test";
        await using var host = await StartAsync([(Slug, issuer, null)], cancellationToken);
        var browser = host.Browser();
        await browser.FetchAntiforgeryAsync(cancellationToken);

        var authorize = await StartLocationAsync(browser, Slug, link: false, null, cancellationToken);
        var callback = await ProviderAsync(host, authorize, cancellationToken);

        // A second code for the same request: same state, nonce, and PKCE challenge, never redeemed.
        var fresh = await ProviderAsync(host, authorize, cancellationToken);
        Assert.NotEqual(callback, fresh);
        Assert.Equal(StateOf(callback), StateOf(fresh));
        var ceremony = browser.Cookies
            .Where(static cookie =>
                cookie.Key.StartsWith(ExternalAuthentication.CorrelationCookiePrefix, StringComparison.Ordinal) ||
                cookie.Key.StartsWith(ExternalAuthentication.NonceCookiePrefix, StringComparison.Ordinal))
            .ToArray();
        Assert.Equal(2, ceremony.Length);

        var complete = await LocationAsync(browser, callback, cancellationToken);
        var ticket = browser.Cookies[ExternalTicketCookie.CookieName];
        Assert.Equal("/", await LocationAsync(browser, complete, cancellationToken));
        var userId = Assert.NotNull(await browser.SessionUserAsync(cancellationToken));
        Assert.Single(issuer.TokenClientAuthentications);

        // The same browser replays the old state with the fresh code: its correlation
        // cookie was consumed by the first callback.
        Assert.DoesNotContain(browser.Cookies.Keys, static name => name.StartsWith(ExternalAuthentication.CorrelationCookiePrefix, StringComparison.Ordinal));
        Assert.Equal("/users/log-in?reason=external-failed", await LocationAsync(browser, fresh, cancellationToken));

        // Another browser presenting the old state, the copied ceremony cookies, and the fresh code.
        var replay = host.Browser();
        foreach (var (name, value) in ceremony)
        {
            replay.Cookies[name] = value;
        }

        Assert.Equal("/users/log-in?reason=external-failed", await LocationAsync(replay, fresh, cancellationToken));
        Assert.Null(replay.Cookies.GetValueOrDefault(ExternalTicketCookie.CookieName));
        Assert.Contains(_logs.Entries, static entry => entry.EventId.Id == 1415 && Equals(entry.Properties["outcome"], "state_replayed"));

        // Grimoire refused both before redeeming the fresh code.
        Assert.Single(issuer.TokenClientAuthentications);

        // The completion again with the old external cookie: the ticket was taken once.
        replay.Cookies.Clear();
        replay.Cookies[ExternalTicketCookie.CookieName] = ticket;
        Assert.Equal("/users/log-in?reason=external-failed", await LocationAsync(replay, complete, cancellationToken));
        Assert.Null(await replay.SessionUserAsync(cancellationToken));
        Assert.Equal(1L, await ScalarAsync<long>(
            $"SELECT count(*) FROM grimoire_identity.browser_sessions WHERE user_id = '{userId}'",
            cancellationToken));
    }

    /// <summary>
    /// The handler never expires state itself: Grimoire refuses a state older than the
    /// remote-authentication timeout, even with its own cookies and a valid code.
    /// </summary>
    [Fact]
    public async Task AStaleStateFailsEvenWithItsCookies()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var issuer = await TestOidcIssuer.StartAsync(cancellationToken);
        issuer.Email = "stale@example.test";
        await using var host = await StartAsync([(Slug, issuer, null)], cancellationToken);
        var browser = host.Browser();
        await browser.FetchAntiforgeryAsync(cancellationToken);

        var callback = await ProviderAsync(host, await StartLocationAsync(browser, Slug, link: false, null, cancellationToken), cancellationToken);
        _time.Offset = ExternalStateLedger.Lifetime + TimeSpan.FromSeconds(1);
        Assert.Equal("/users/log-in?reason=external-failed", await LocationAsync(browser, callback, cancellationToken));
        _time.Offset = TimeSpan.Zero;

        Assert.Empty(issuer.TokenClientAuthentications);
        Assert.Null(await browser.SessionUserAsync(cancellationToken));
        Assert.Contains(_logs.Entries, static entry => entry.EventId.Id == 1415 && Equals(entry.Properties["outcome"], "state_expired"));
    }

    [Fact]
    public async Task AnExpiredExternalCookieFails()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var issuer = await TestOidcIssuer.StartAsync(cancellationToken);
        issuer.Email = "slow@example.test";
        await using var host = await StartAsync([(Slug, issuer, null)], cancellationToken);
        var browser = host.Browser();
        await browser.FetchAntiforgeryAsync(cancellationToken);

        var authorize = await StartLocationAsync(browser, Slug, link: false, null, cancellationToken);
        var callback = await ProviderAsync(host, authorize, cancellationToken);
        using (var response = await SendAsync(browser, HttpMethod.Get, callback, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Found, response.StatusCode);
            var cookie = Assert.IsType<Microsoft.Net.Http.Headers.SetCookieHeaderValue>(
                SetCookies.Find(response, ExternalTicketCookie.CookieName),
                exactMatch: false);
            Assert.True(cookie.HttpOnly);
            Assert.Equal(Microsoft.Net.Http.Headers.SameSiteMode.Lax, cookie.SameSite);
            Assert.Equal("/auth", cookie.Path.ToString());
            Assert.InRange(cookie.Expires!.Value - DateTimeOffset.UtcNow, TimeSpan.FromMinutes(4), TimeSpan.FromMinutes(5));
        }

        // The browser still holds the cookie, but the server-side ticket has expired.
        _time.Offset = ExternalTicketStore.Lifetime + TimeSpan.FromSeconds(1);
        Assert.Equal("/users/log-in?reason=external-failed", await LocationAsync(browser, $"/auth/{Slug}/complete", cancellationToken));
        _time.Offset = TimeSpan.Zero;
        Assert.Null(await browser.SessionUserAsync(cancellationToken));
        Assert.Equal(0L, await ScalarAsync<long>("SELECT count(*) FROM public.users", cancellationToken));

        // A ticket for one provider is not accepted at another provider's completion.
        var other = host.Browser();
        await other.FetchAntiforgeryAsync(cancellationToken);
        var otherCallback = await ProviderAsync(host, await StartLocationAsync(other, Slug, link: false, null, cancellationToken), cancellationToken);
        Assert.Equal($"/auth/{Slug}/complete", await LocationAsync(other, otherCallback, cancellationToken));
        Assert.Equal("/users/log-in?reason=external-failed", await LocationAsync(other, "/auth/elsewhere/complete", cancellationToken));

        // The unconfigured route slug is never recorded.
        var missing = _logs.Entries.Where(static entry => entry.EventId.Id == 1416 && Equals(entry.Properties["outcome"], "ticket_missing")).ToArray();
        Assert.Equal(2, missing.Length);
        Assert.Equal(Slug, missing[0].Properties["provider"]);
        Assert.Equal("unknown", missing[1].Properties["provider"]);
        Assert.DoesNotContain(_logs.Entries, static entry =>
            entry.Category == "Grimoire.Server.Identity" && entry.SearchableText.Contains("elsewhere", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("client_secret_basic")]
    [InlineData("client_secret_post")]
    [InlineData("none")]
    public async Task EachClientAuthenticationMethodRedeemsTheCode(string method)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var issuer = await TestOidcIssuer.StartAsync(cancellationToken);
        issuer.Email = "method@example.test";
        issuer.ExpectedClientAuthentication = method;
        await using var host = await StartAsync([(Slug, issuer, method)], cancellationToken);
        var browser = host.Browser();

        Assert.Equal("/", await RunAsync(host, browser, Slug, cancellationToken));
        Assert.Equal([method], issuer.TokenClientAuthentications);
        Assert.NotNull(await browser.SessionUserAsync(cancellationToken));
    }

    [Fact]
    public async Task AnUnreachableProviderEndsOnTheUnavailablePage()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var issuer = await TestOidcIssuer.StartAsync(cancellationToken);
        await using var host = await StartAsync([(Slug, issuer, null)], cancellationToken);
        await issuer.DisposeAsync();
        var browser = host.Browser();
        await browser.FetchAntiforgeryAsync(cancellationToken);

        using (var start = await PostStartAsync(browser, Slug, link: false, null, cancellationToken))
        {
            await AssertRefusedAsync(start, "/users/log-in?reason=external-unavailable");
        }

        await browser.SignInAsync(_mailer, "unreachable@example.test", cancellationToken);
        using (var link = await PostStartAsync(browser, Slug, link: true, null, cancellationToken))
        {
            await AssertRefusedAsync(link, "/users/settings?reason=external-link-failed");
        }

        Assert.Contains(_logs.Entries, static entry => entry.EventId.Id == 1414 && Equals(entry.Properties["outcome"], "provider_unreachable"));
    }

    /// <summary>
    /// Unlinking needs the settings recency window and follows the last-method
    /// definition: allowed with a confirmed email or another external identity; a stored
    /// password does not count.
    /// </summary>
    [Fact]
    public async Task UnlinkFollowsTheBaselineLastMethodGuard()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var issuer = await TestOidcIssuer.StartAsync(cancellationToken);
        await using var other = await TestOidcIssuer.StartAsync(cancellationToken);
        issuer.Email = "unlink@example.test";
        other.Email = "unlink-other@example.test";
        await using var host = await StartAsync([(Slug, issuer, null), ("other", other, null)], cancellationToken);
        var browser = host.Browser();
        Assert.Equal("/", await RunAsync(host, browser, Slug, cancellationToken));
        var userId = Assert.NotNull(await browser.SessionUserAsync(cancellationToken));
        browser.ExpectedUser = userId;
        await browser.FetchAntiforgeryAsync(cancellationToken);
        Assert.Equal("/users/settings?reason=external-linked", await RunAsync(host, browser, "other", cancellationToken, link: true));
        var first = await ScalarAsync<Guid>($"SELECT id FROM public.external_identities WHERE provider = '{Slug}'", cancellationToken);
        var second = await ScalarAsync<Guid>("SELECT id FROM public.external_identities WHERE provider = 'other'", cancellationToken);

        // No confirmed email, but a stored password: it does not count.
        await ExecuteAsync(
            $"UPDATE public.users SET confirmed_at = NULL, hashed_password = 'not-a-sign-in-method' WHERE id = '{userId}'",
            cancellationToken);

        using (var missing = await SendAsync(browser, HttpMethod.Delete, $"/app-api/account/external-identities/{Guid.NewGuid()}", cancellationToken))
        {
            await AssertProblemAsync(missing, HttpStatusCode.NotFound, "urn:grimoire:problem:external-identity-not-found", UnlinkPath, "delete");
        }

        using (var withoutHeader = await SendAsync(browser, HttpMethod.Delete, $"/app-api/account/external-identities/{first}", cancellationToken, expectedUser: false))
        {
            await AssertProblemAsync(withoutHeader, HttpStatusCode.Conflict, "urn:grimoire:problem:principal-changed", UnlinkPath, "delete");
        }

        // Another identity remains, so the first may go.
        using (var unlinked = await SendAsync(browser, HttpMethod.Delete, $"/app-api/account/external-identities/{first}", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.NoContent, unlinked.StatusCode);
            AssertAccountHeaders(unlinked);
        }

        using (var last = await SendAsync(browser, HttpMethod.Delete, $"/app-api/account/external-identities/{second}", cancellationToken))
        {
            await AssertProblemAsync(last, HttpStatusCode.Conflict, "urn:grimoire:problem:last-sign-in-method", UnlinkPath, "delete");
        }

        Assert.Equal(1L, await ScalarAsync<long>($"SELECT count(*) FROM public.external_identities WHERE id = '{second}'", cancellationToken));

        await ExecuteAsync(
            $"UPDATE grimoire_identity.browser_sessions SET authenticated_at = now() - interval '11 minutes' WHERE user_id = '{userId}'",
            cancellationToken);
        await ExecuteAsync($"UPDATE public.users SET confirmed_at = now() WHERE id = '{userId}'", cancellationToken);
        using (var stale = await SendAsync(browser, HttpMethod.Delete, $"/app-api/account/external-identities/{second}", cancellationToken))
        {
            await AssertProblemAsync(stale, HttpStatusCode.Forbidden, "urn:grimoire:problem:reauthentication-required", UnlinkPath, "delete");
        }

        await ExecuteAsync(
            $"UPDATE grimoire_identity.browser_sessions SET authenticated_at = now() WHERE user_id = '{userId}'",
            cancellationToken);
        using (var confirmed = await SendAsync(browser, HttpMethod.Delete, $"/app-api/account/external-identities/{second}", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.NoContent, confirmed.StatusCode);
        }

        Assert.Equal(0L, await ScalarAsync<long>("SELECT count(*) FROM public.external_identities", cancellationToken));
        using var settings = await SendAsync(browser, HttpMethod.Get, SettingsPath, cancellationToken);
        using var json = JsonDocument.Parse(await settings.Content.ReadAsStringAsync(cancellationToken));
        Assert.Empty(json.RootElement.GetProperty("identities").EnumerateArray());
        Assert.Equal(
            ["other", Slug],
            json.RootElement.GetProperty("linkableProviders").EnumerateArray().Select(static provider => provider.GetProperty("slug").GetString()));
        Assert.Contains(_logs.Entries, static entry => entry.EventId.Id == 1418 && Equals(entry.Properties["outcome"], "last_sign_in_method"));
    }

    [Fact]
    public async Task SessionStatusListsConfiguredProvidersBySlugAndLabelOnly()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var issuer = await TestOidcIssuer.StartAsync(cancellationToken);
        await using var host = await StartAsync([(Slug, issuer, null), ("alpha", issuer, null)], cancellationToken);

        using var session = await host.Browser().SessionAsync(cancellationToken);

        var providers = session.RootElement.GetProperty("providers").EnumerateArray().ToArray();
        Assert.Equal(["alpha", Slug], providers.Select(static provider => provider.GetProperty("slug").GetString()));
        Assert.All(providers, static provider =>
            Assert.Equal(["slug", "label"], provider.EnumerateObject().Select(static property => property.Name)));
        Assert.DoesNotContain(issuer.Authority, session.RootElement.GetRawText(), StringComparison.Ordinal);
        Assert.DoesNotContain(TestOidcIssuer.ClientId, session.RootElement.GetRawText(), StringComparison.Ordinal);
    }

    /// <summary>
    /// A provider whose discovery document names another provider's issuer, or
    /// Grimoire's, is refused before any token is accepted, so it cannot sign in as that
    /// issuer's users. Only a trailing slash may differ from the configured authority.
    /// </summary>
    [Theory]
    [InlineData("other-provider")]
    [InlineData("grimoire")]
    [InlineData("trailing-slash")]
    public async Task TheDiscoveryIssuerMustBeTheConfiguredAuthority(string advertised)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var alpha = await TestOidcIssuer.StartAsync(cancellationToken);
        await using var beta = await TestOidcIssuer.StartAsync(cancellationToken);
        alpha.Email = "victim@example.test";
        await using var host = await StartAsync([("alpha", alpha, null), ("beta", beta, null)], cancellationToken);
        var victim = host.Browser();
        Assert.Equal("/", await RunAsync(host, victim, "alpha", cancellationToken));
        var victimId = Assert.NotNull(await victim.SessionUserAsync(cancellationToken));

        var claimed = advertised switch
        {
            "other-provider" => alpha.Authority,
            "grimoire" => IssuerOrigin,
            _ => beta.Authority + "/"
        };
        beta.DiscoveryIssuerOverride = claimed;
        beta.IdTokenIssuerOverride = claimed;
        beta.Subject = alpha.Subject;
        beta.Email = "attacker@example.test";
        var attacker = host.Browser();
        await attacker.FetchAntiforgeryAsync(cancellationToken);

        if (advertised == "trailing-slash")
        {
            Assert.Equal("/", await RunAsync(host, attacker, "beta", cancellationToken));
            Assert.NotEqual(victimId, await attacker.SessionUserAsync(cancellationToken));
            Assert.Equal(1L, await ScalarAsync<long>(
                $"SELECT count(*) FROM public.external_identities WHERE provider = 'beta' AND issuer = '{beta.Authority}/'",
                cancellationToken));
            return;
        }

        using (var start = await PostStartAsync(attacker, "beta", link: false, null, cancellationToken))
        {
            await AssertRefusedAsync(start, "/users/log-in?reason=external-unavailable");
        }

        Assert.Empty(beta.AuthorizationRequests);
        Assert.Empty(beta.TokenClientAuthentications);
        Assert.Null(await attacker.SessionUserAsync(cancellationToken));
        Assert.Equal(1L, await ScalarAsync<long>("SELECT count(*) FROM public.external_identities", cancellationToken));
        Assert.Equal(1L, await ScalarAsync<long>("SELECT count(*) FROM public.users", cancellationToken));
        Assert.Contains(_logs.Entries, static entry =>
            entry.EventId.Id == 1415 && Equals(entry.Properties["outcome"], "issuer_mismatch") && Equals(entry.Properties["provider"], "beta"));
        Assert.DoesNotContain(_logs.Entries, static entry => entry.Exception is not null && entry.Category.StartsWith("Grimoire", StringComparison.Ordinal));
    }

    /// <summary>
    /// An issuer and subject stored under one provider never sign in, link, or approve
    /// through another, even when both providers share an authority.
    /// </summary>
    [Fact]
    public async Task AnIdentityStoredUnderAnotherProviderIsNeverUsedThroughThisOne()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var issuer = await TestOidcIssuer.StartAsync(cancellationToken);
        issuer.Email = "alpha-owner@example.test";
        await using var host = await StartAsync([("alpha", issuer, null), ("beta", issuer, null)], cancellationToken);
        var owner = host.Browser();
        Assert.Equal("/", await RunAsync(host, owner, "alpha", cancellationToken));
        var ownerId = Assert.NotNull(await owner.SessionUserAsync(cancellationToken));

        // Sign-in through beta with alpha's issuer and subject.
        var other = host.Browser();
        Assert.Equal("/users/log-in?reason=external-failed", await RunAsync(host, other, "beta", cancellationToken));
        Assert.Null(await other.SessionUserAsync(cancellationToken));

        // Link through beta, by the owner and by someone else.
        await owner.FetchAntiforgeryAsync(cancellationToken);
        Assert.Equal("/users/settings?reason=external-link-failed", await RunAsync(host, owner, "beta", cancellationToken, link: true));
        var linker = host.Browser();
        await linker.SignInAsync(_mailer, "linker@example.test", cancellationToken);
        Assert.Equal("/users/settings?reason=external-link-failed", await RunAsync(host, linker, "beta", cancellationToken, link: true));

        Assert.Equal(1L, await ScalarAsync<long>("SELECT count(*) FROM public.external_identities", cancellationToken));
        Assert.Equal(1L, await ScalarAsync<long>(
            $"SELECT count(*) FROM public.external_identities WHERE user_id = '{ownerId}' AND provider = 'alpha'",
            cancellationToken));
        Assert.Equal(3, _logs.Entries.Count(static entry => entry.EventId.Id == 1416 && Equals(entry.Properties["outcome"], "provider_mismatch")));

        // An approval mailed for beta, whose issuer and subject alpha links meanwhile.
        var approverId = await SeedUserAsync("approver@example.test", cancellationToken);
        issuer.Subject = "contested-subject";
        issuer.Email = "approver@example.test";
        Assert.Equal("/users/log-in?reason=external-approval-sent", await RunAsync(host, host.Browser(), "beta", cancellationToken));
        var token = ApprovalTokenOf(Assert.Single(_mailer.To("approver@example.test")));
        issuer.Email = "alpha-second@example.test";
        Assert.Equal("/", await RunAsync(host, host.Browser(), "alpha", cancellationToken));

        var approver = host.Browser();
        await approver.FetchAntiforgeryAsync(cancellationToken);
        using (var conflict = await approver.PostJsonAsync(ApprovalConsumePath, new { token }, cancellationToken))
        {
            await AssertProblemAsync(conflict, HttpStatusCode.Conflict, "urn:grimoire:problem:external-identity-unavailable", ApprovalConsumePath, "post");
        }

        Assert.Null(await approver.SessionUserAsync(cancellationToken));
        Assert.Equal(0L, await ScalarAsync<long>(
            $"SELECT count(*) FROM public.external_identities WHERE user_id = '{approverId}'",
            cancellationToken));
        Assert.Equal(1L, await ScalarAsync<long>(
            $"SELECT count(*) FROM grimoire_identity.one_time_tokens WHERE user_id = '{approverId}' AND consumed_at IS NULL",
            cancellationToken));
        Assert.Contains(_logs.Entries, static entry => entry.EventId.Id == 1417 && Equals(entry.Properties["outcome"], "provider_mismatch"));
    }

    /// <summary>
    /// Renaming a provider's slug while keeping its authority strands the identities stored
    /// under the old slug: they neither sign in nor link through the new slug, and the stored
    /// row is left alone. Settings list the identity under its old slug, and once its owner
    /// unlinks it, the same upstream account links through the new slug.
    /// </summary>
    [Fact]
    public async Task RenamingAProviderSlugStrandsItsLinksUntilUnlinked()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var issuer = await TestOidcIssuer.StartAsync(cancellationToken);
        const string ownerEmail = "renamed-owner@example.test";
        issuer.Email = ownerEmail;
        Guid ownerId;
        await using (var before = await StartAsync([("alpha", issuer, null)], cancellationToken))
        {
            var first = before.Browser();
            Assert.Equal("/", await RunAsync(before, first, "alpha", cancellationToken));
            ownerId = Assert.NotNull(await first.SessionUserAsync(cancellationToken));
        }

        var rowSql = "SELECT concat_ws('|', id, user_id, provider, floor(extract(epoch FROM last_used_at))::bigint) FROM public.external_identities";
        var stored = await ScalarAsync<string>(rowSql, cancellationToken);
        Assert.Contains($"|{ownerId}|alpha|", stored, StringComparison.Ordinal);

        // Two minutes on, so a refreshed row would show a later last_used_at.
        _time.Frozen = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 120);
        await using var host = await StartAsync([("beta", issuer, null)], settings: null, cancellationToken, reset: false);

        // Sign-in through the renamed slug is refused and creates nothing.
        var stranger = host.Browser();
        Assert.Equal("/users/log-in?reason=external-failed", await RunAsync(host, stranger, "beta", cancellationToken));
        Assert.Null(await stranger.SessionUserAsync(cancellationToken));
        Assert.Equal(1L, await ScalarAsync<long>("SELECT count(*) FROM public.users", cancellationToken));
        Assert.Equal(stored, await ScalarAsync<string>(rowSql, cancellationToken));

        // The owner signs in another way; settings list the identity under its old slug.
        var owner = host.Browser();
        Assert.Equal(ownerId, await owner.SignInAsync(_mailer, ownerEmail, cancellationToken));
        Guid identityId;
        using (var settings = await SendAsync(owner, HttpMethod.Get, SettingsPath, cancellationToken))
        {
            using var json = JsonDocument.Parse(await settings.Content.ReadAsStringAsync(cancellationToken));
            var identity = Assert.Single(json.RootElement.GetProperty("identities").EnumerateArray().ToArray());
            Assert.Equal("alpha", identity.GetProperty("provider").GetString());
            Assert.Equal("alpha", identity.GetProperty("label").GetString());
            identityId = identity.GetProperty("id").GetGuid();
            Assert.Equal(
                ["beta"],
                json.RootElement.GetProperty("linkableProviders").EnumerateArray().Select(static provider => provider.GetProperty("slug").GetString()));
        }

        // Linking the same upstream account through the renamed slug is refused.
        await owner.FetchAntiforgeryAsync(cancellationToken);
        Assert.Equal("/users/settings?reason=external-link-failed", await RunAsync(host, owner, "beta", cancellationToken, link: true));
        Assert.Equal(stored, await ScalarAsync<string>(rowSql, cancellationToken));
        Assert.Equal(2, _logs.Entries.Count(static entry => entry.EventId.Id == 1416 && Equals(entry.Properties["outcome"], "provider_mismatch")));

        // After the owner unlinks it, the same upstream account links through the new slug.
        using (var unlinked = await SendAsync(owner, HttpMethod.Delete, $"/app-api/account/external-identities/{identityId}", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.NoContent, unlinked.StatusCode);
        }

        await owner.FetchAntiforgeryAsync(cancellationToken);
        Assert.Equal("/users/settings?reason=external-linked", await RunAsync(host, owner, "beta", cancellationToken, link: true));
        Assert.Equal(1L, await ScalarAsync<long>(
            $"SELECT count(*) FROM public.external_identities WHERE user_id = '{ownerId}' AND provider = 'beta' AND issuer = '{issuer.Authority}'",
            cancellationToken));
        Assert.Equal(1L, await ScalarAsync<long>("SELECT count(*) FROM public.external_identities", cancellationToken));
    }

    /// <summary>
    /// The handler redeems the code and validates the token response for every client
    /// authentication method: a wrong nonce, a wrong <c>azp</c> on a multi-audience token,
    /// and a wrong <c>at_hash</c> all fail.
    /// </summary>
    [Theory]
    [InlineData("client_secret_basic", "wrong-nonce")]
    [InlineData("client_secret_post", "wrong-nonce")]
    [InlineData("none", "wrong-nonce")]
    [InlineData("client_secret_basic", "wrong-azp")]
    [InlineData("client_secret_post", "wrong-azp")]
    [InlineData("none", "wrong-azp")]
    [InlineData("client_secret_basic", "wrong-at-hash")]
    [InlineData("client_secret_post", "wrong-at-hash")]
    [InlineData("none", "wrong-at-hash")]
    public async Task TheTokenResponseIsValidatedForEveryClientAuthenticationMethod(string method, string failure)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var issuer = await TestOidcIssuer.StartAsync(cancellationToken);
        issuer.Email = "token-response@example.test";
        issuer.ExpectedClientAuthentication = method;
        await using var host = await StartAsync([(Slug, issuer, method)], cancellationToken);
        switch (failure)
        {
            case "wrong-nonce":
                issuer.NonceOverride = "not-the-nonce";
                break;
            case "wrong-azp":
                issuer.ExtraIdTokenClaims["aud"] = new[] { TestOidcIssuer.ClientId, "other-client" };
                issuer.ExtraIdTokenClaims["azp"] = "other-client";
                break;
            case "wrong-at-hash":
                issuer.ExtraIdTokenClaims["at_hash"] = "AAAAAAAAAAAAAAAAAAAAAA";
                break;
        }

        var browser = host.Browser();
        Assert.Equal("/users/log-in?reason=external-failed", await RunAsync(host, browser, Slug, cancellationToken));
        Assert.Equal([method], issuer.TokenClientAuthentications);
        Assert.Null(await browser.SessionUserAsync(cancellationToken));
        Assert.Equal(0L, await ScalarAsync<long>("SELECT count(*) FROM public.users", cancellationToken));
        Assert.Contains(_logs.Entries, static entry => entry.EventId.Id == 1415 && Equals(entry.Properties["outcome"], "failed"));

        // The same provider, with the token response fixed, signs in.
        issuer.NonceOverride = null;
        issuer.ExtraIdTokenClaims.Clear();
        if (failure == "wrong-azp")
        {
            issuer.ExtraIdTokenClaims["aud"] = new[] { TestOidcIssuer.ClientId, "other-client" };
            issuer.ExtraIdTokenClaims["azp"] = TestOidcIssuer.ClientId;
        }

        Assert.Equal("/", await RunAsync(host, host.Browser(), Slug, cancellationToken));
    }

    /// <summary>
    /// The approval link's own checks: expiry and the current-email binding refuse both
    /// the preview and consumption; consumption confirms an unconfirmed account and
    /// revokes every earlier session.
    /// </summary>
    [Fact]
    public async Task AnApprovalIsBoundToItsLifetimeAndEmailAndConfirmsTheAccount()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var issuer = await TestOidcIssuer.StartAsync(cancellationToken);
        await using var host = await StartAsync([(Slug, issuer, null)], cancellationToken);
        var earlier = host.Browser();
        var userId = await earlier.SignInAsync(_mailer, "edge@example.test", cancellationToken);
        await ExecuteAsync($"UPDATE public.users SET confirmed_at = NULL WHERE id = '{userId}'", cancellationToken);
        issuer.Email = "edge@example.test";
        Assert.Equal("/users/log-in?reason=external-approval-sent", await RunAsync(host, host.Browser(), Slug, cancellationToken));
        var token = ApprovalTokenOf(_mailer.To("edge@example.test")[^1]);
        var approver = host.Browser();
        await approver.FetchAntiforgeryAsync(cancellationToken);

        // Expired: one second past the 15 minutes.
        _time.Offset = TimeSpan.FromMinutes(15) + TimeSpan.FromSeconds(1);
        await AssertInvalidApprovalAsync(approver, token, cancellationToken);
        _time.Offset = TimeSpan.Zero;

        // The account's email changed after the link was mailed.
        await ExecuteAsync($"UPDATE public.users SET email = 'moved@example.test' WHERE id = '{userId}'", cancellationToken);
        await AssertInvalidApprovalAsync(approver, token, cancellationToken);
        await ExecuteAsync($"UPDATE public.users SET email = 'edge@example.test' WHERE id = '{userId}'", cancellationToken);

        Assert.Equal(1L, await ScalarAsync<long>(
            $"SELECT count(*) FROM grimoire_identity.one_time_tokens WHERE user_id = '{userId}' AND purpose = 'external_approval' AND consumed_at IS NULL",
            cancellationToken));
        Assert.Equal(userId, await earlier.SessionUserAsync(cancellationToken));

        using (var consumed = await approver.PostJsonAsync(ApprovalConsumePath, new { token }, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, consumed.StatusCode);
        }

        Assert.Equal(userId, await approver.SessionUserAsync(cancellationToken));
        Assert.Null(await earlier.SessionUserAsync(cancellationToken));
        Assert.Equal(1L, await ScalarAsync<long>(
            $"SELECT count(*) FROM public.users WHERE id = '{userId}' AND confirmed_at IS NOT NULL",
            cancellationToken));
        Assert.Equal(1L, await ScalarAsync<long>(
            $"SELECT count(*) FROM grimoire_identity.browser_sessions WHERE user_id = '{userId}'",
            cancellationToken));
        Assert.Equal(1L, await ScalarAsync<long>(
            $"SELECT count(*) FROM public.external_identities WHERE user_id = '{userId}' AND provider = '{Slug}'",
            cancellationToken));
    }

    /// <summary>An approval for a provider that is no longer configured is an invalid link, and stays unconsumed.</summary>
    [Fact]
    public async Task AnApprovalForARemovedProviderIsInvalid()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var issuer = await TestOidcIssuer.StartAsync(cancellationToken);
        await using var removed = await TestOidcIssuer.StartAsync(cancellationToken);
        removed.Email = "removed@example.test";
        string token;
        Guid ownerId;
        await using (var before = await StartAsync([(Slug, issuer, null), ("removed", removed, null)], cancellationToken))
        {
            ownerId = await SeedUserAsync("removed@example.test", cancellationToken);
            Assert.Equal("/users/log-in?reason=external-approval-sent", await RunAsync(before, before.Browser(), "removed", cancellationToken));
            token = ApprovalTokenOf(Assert.Single(_mailer.To("removed@example.test")));
        }

        await using var host = await StartAsync([(Slug, issuer, null)], settings: null, cancellationToken, reset: false);
        var approver = host.Browser();
        await approver.FetchAntiforgeryAsync(cancellationToken);
        await AssertInvalidApprovalAsync(approver, token, cancellationToken);
        Assert.Equal(0L, await ScalarAsync<long>("SELECT count(*) FROM public.external_identities", cancellationToken));
        Assert.Equal(1L, await ScalarAsync<long>(
            $"SELECT count(*) FROM grimoire_identity.one_time_tokens WHERE user_id = '{ownerId}' AND purpose = 'external_approval' AND consumed_at IS NULL",
            cancellationToken));
    }

    /// <summary>
    /// An approval for a second identity at a provider the account already links is a
    /// <c>409</c>: nothing is linked and the link stays unconsumed.
    /// </summary>
    [Fact]
    public async Task AnApprovalForASecondIdentityAtTheSameProviderIsAConflict()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var issuer = await TestOidcIssuer.StartAsync(cancellationToken);
        issuer.Email = "one-per-provider@example.test";
        await using var host = await StartAsync([(Slug, issuer, null)], cancellationToken);
        var first = host.Browser();
        Assert.Equal("/", await RunAsync(host, first, Slug, cancellationToken));
        var userId = Assert.NotNull(await first.SessionUserAsync(cancellationToken));

        // A second upstream account at the same provider reports the same verified email.
        issuer.Subject = "second-subject";
        Assert.Equal("/users/log-in?reason=external-approval-sent", await RunAsync(host, host.Browser(), Slug, cancellationToken));
        var token = ApprovalTokenOf(Assert.Single(_mailer.To("one-per-provider@example.test")));

        var approver = host.Browser();
        await approver.FetchAntiforgeryAsync(cancellationToken);
        using (var preview = await approver.PostJsonAsync(PreviewPath, new { token }, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
        }

        using (var conflict = await approver.PostJsonAsync(ApprovalConsumePath, new { token }, cancellationToken))
        {
            await AssertProblemAsync(conflict, HttpStatusCode.Conflict, "urn:grimoire:problem:external-identity-unavailable", ApprovalConsumePath, "post");
        }

        Assert.Null(await approver.SessionUserAsync(cancellationToken));
        Assert.Equal(1L, await ScalarAsync<long>(
            $"SELECT count(*) FROM public.external_identities WHERE user_id = '{userId}'",
            cancellationToken));
        Assert.Equal(0L, await ScalarAsync<long>(
            "SELECT count(*) FROM public.external_identities WHERE subject = 'second-subject'",
            cancellationToken));
        Assert.Equal(1L, await ScalarAsync<long>(
            $"SELECT count(*) FROM grimoire_identity.one_time_tokens WHERE user_id = '{userId}' AND purpose = 'external_approval' AND consumed_at IS NULL",
            cancellationToken));
        Assert.Contains(_logs.Entries, static entry => entry.EventId.Id == 1417 && Equals(entry.Properties["outcome"], "provider_already_linked"));
    }

    /// <summary>
    /// Approval mails follow the silent per-email cap: a suppressed send looks the same,
    /// creates nothing, and leaves earlier links valid; magic-link sends keep their own count.
    /// </summary>
    [Fact]
    public async Task ApprovalMailsFollowTheSilentPerEmailCap()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var issuer = await TestOidcIssuer.StartAsync(cancellationToken);
        await using var host = await StartAsync([(Slug, issuer, null)], cancellationToken);
        var ownerId = await SeedUserAsync("capped@example.test", cancellationToken);
        issuer.Email = "capped@example.test";

        for (var attempt = 0; attempt < 4; attempt++)
        {
            Assert.Equal("/users/log-in?reason=external-approval-sent", await RunAsync(host, host.Browser(), Slug, cancellationToken));
        }

        var mails = _mailer.To("capped@example.test");
        Assert.Equal(3, mails.Count);
        Assert.Equal(3L, await ScalarAsync<long>(
            $"SELECT count(*) FROM grimoire_identity.one_time_tokens WHERE user_id = '{ownerId}' AND purpose = 'external_approval'",
            cancellationToken));
        Assert.Contains(_logs.Entries, static entry => entry.EventId.Id == 1416 && Equals(entry.Properties["outcome"], "approval_suppressed"));

        // The earliest link still works, and a magic link still reaches the owner.
        var approver = host.Browser();
        await approver.FetchAntiforgeryAsync(cancellationToken);
        using (var consumed = await approver.PostJsonAsync(ApprovalConsumePath, new { token = ApprovalTokenOf(mails[0]) }, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, consumed.StatusCode);
        }

        Assert.Equal(ownerId, await host.Browser().SignInAsync(_mailer, "capped@example.test", cancellationToken));
    }

    /// <summary>
    /// A full completion store or state ledger fails closed: the callback ends on the
    /// unavailable page (or the link-failed page) with a fixed event, never a <c>500</c>.
    /// </summary>
    [Theory]
    [InlineData("ticket", false, "/users/log-in?reason=external-unavailable")]
    [InlineData("ticket", true, "/users/settings?reason=external-link-failed")]
    [InlineData("state", false, "/users/log-in?reason=external-unavailable")]
    [InlineData("state", true, "/users/settings?reason=external-link-failed")]
    public async Task AFullInMemoryStoreFailsClosed(string full, bool link, string location)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var issuer = await TestOidcIssuer.StartAsync(cancellationToken);
        issuer.Email = "full@example.test";
        await using var host = await StartAsync([(Slug, issuer, null)], cancellationToken);
        var browser = host.Browser();
        if (link)
        {
            await browser.SignInAsync(_mailer, "full-linker@example.test", cancellationToken);
        }
        else
        {
            await browser.FetchAntiforgeryAsync(cancellationToken);
        }

        if (full == "ticket")
        {
            var store = host.Services.GetRequiredService<ExternalTicketStore>();
            var filler = new ExternalCompletion(Slug, ExternalIntents.SignIn, null, "/", "issuer", "subject", "{}");
            while (store.Count < ExternalTicketStore.Capacity)
            {
                Assert.NotNull(store.Store(filler));
            }
        }
        else
        {
            var ledger = host.Services.GetRequiredService<ExternalStateLedger>();
            var stamp = ledger.Stamp();
            for (var index = 0; ledger.Count < ExternalStateLedger.Capacity; index++)
            {
                Assert.Equal(ExternalStateUse.First, ledger.Use($"filler-{index}", stamp));
            }
        }

        var authorize = await StartLocationAsync(browser, Slug, link, null, cancellationToken);
        var callback = await ProviderAsync(host, authorize, cancellationToken);
        Assert.Equal(location, await LocationAsync(browser, callback, cancellationToken, AssertAuthHeaders));
        Assert.Null(browser.Cookies.GetValueOrDefault(ExternalTicketCookie.CookieName));
        Assert.Equal(0L, await ScalarAsync<long>("SELECT count(*) FROM public.external_identities", cancellationToken));
        var outcome = full + "_store_full";
        Assert.Contains(_logs.Entries, entry =>
            entry.EventId.Id == 1415 && Equals(entry.Properties["outcome"], outcome) && Equals(entry.Properties["provider"], Slug));
        Assert.Equal(full == "ticket" ? 1 : 0, issuer.TokenClientAuthentications.Count);
        Assert.DoesNotContain(_logs.Entries, static entry => entry.Exception is not null);
    }

    /// <summary>
    /// UserInfo replaces the ID token's email only together with its own
    /// <c>email_verified</c>; an email alone keeps the ID token's pair.
    /// </summary>
    [Theory]
    [InlineData(null, "/", "idtoken@example.test")]
    [InlineData(false, "/users/log-in?reason=external-email-unverified", null)]
    [InlineData(true, "/", "userinfo@example.test")]
    public async Task UserInfoReplacesTheEmailOnlyWithItsVerificationFlag(bool? userInfoVerified, string location, string? provisioned)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var issuer = await TestOidcIssuer.StartAsync(cancellationToken);
        issuer.Email = "idtoken@example.test";
        issuer.EmailVerified = true;
        issuer.UserInfoEmailOverride = "userinfo@example.test";
        issuer.UserInfoEmailVerified = userInfoVerified;
        await using var host = await StartAsync([(Slug, issuer, null)], cancellationToken);

        Assert.Equal(location, await RunAsync(host, host.Browser(), Slug, cancellationToken));
        Assert.Equal(provisioned is null ? 0L : 1L, await ScalarAsync<long>("SELECT count(*) FROM public.users", cancellationToken));
        if (provisioned is not null)
        {
            Assert.Equal(1L, await ScalarAsync<long>(
                $"SELECT count(*) FROM public.users u JOIN public.external_identities i ON i.user_id = u.id WHERE u.email = '{provisioned}' AND i.email = '{provisioned}' AND i.email_verified",
                cancellationToken));
        }
    }

    /// <summary>
    /// A claims document over 16 KiB, from the ID token or from UserInfo, is refused before
    /// anything holds it: no account, link, approval token, mail, or completion.
    /// </summary>
    [Theory]
    [InlineData(false, "id-token")]
    [InlineData(false, "userinfo")]
    [InlineData(true, "id-token")]
    [InlineData(true, "userinfo")]
    public async Task OversizedClaimsAreRefused(bool link, string source)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var issuer = await TestOidcIssuer.StartAsync(cancellationToken);
        await using var host = await StartAsync([(Slug, issuer, null)], cancellationToken);

        // The email belongs to a user, so a sign-in that got through would mail an approval.
        var ownerId = await SeedUserAsync("oversized@example.test", cancellationToken);
        issuer.Email = "oversized@example.test";
        var padding = new string('x', ExternalOidcEvents.MaxClaimsBytes);
        if (source == "id-token")
        {
            issuer.ExtraIdTokenClaims["padding"] = padding;
        }
        else
        {
            issuer.ExtraUserInfoClaims["padding"] = padding;
        }

        var browser = host.Browser();
        if (link)
        {
            await browser.SignInAsync(_mailer, "oversized-linker@example.test", cancellationToken);
        }
        else
        {
            await browser.FetchAntiforgeryAsync(cancellationToken);
        }

        var mailsBefore = _mailer.To("oversized@example.test").Count;
        var authorize = await StartLocationAsync(browser, Slug, link, null, cancellationToken);
        var callback = await ProviderAsync(host, authorize, cancellationToken);
        Assert.Equal(
            link ? "/users/settings?reason=external-link-failed" : "/users/log-in?reason=external-failed",
            await LocationAsync(browser, callback, cancellationToken, AssertAuthHeaders));

        Assert.Null(browser.Cookies.GetValueOrDefault(ExternalTicketCookie.CookieName));
        Assert.Equal(0, host.Services.GetRequiredService<ExternalTicketStore>().Count);
        Assert.Equal(0L, await ScalarAsync<long>("SELECT count(*) FROM public.external_identities", cancellationToken));
        Assert.Equal(0L, await ScalarAsync<long>(
            $"SELECT count(*) FROM grimoire_identity.one_time_tokens WHERE user_id = '{ownerId}'",
            cancellationToken));
        Assert.Equal(mailsBefore, _mailer.To("oversized@example.test").Count);
        Assert.Contains(_logs.Entries, static entry =>
            entry.EventId.Id == 1415 && Equals(entry.Properties["outcome"], "claims_too_large") && Equals(entry.Properties["provider"], Slug));

        // Without the padding the same provider completes.
        issuer.ExtraIdTokenClaims.Clear();
        issuer.ExtraUserInfoClaims.Clear();
        await browser.FetchAntiforgeryAsync(cancellationToken);
        Assert.Equal(
            link ? "/users/settings?reason=external-linked" : "/users/log-in?reason=external-approval-sent",
            await RunAsync(host, browser, Slug, cancellationToken, link: link));
    }

    /// <summary>
    /// Only a query-mode authorization-code response reaches the ceremony: a form post, a
    /// response carrying an ID token (fresh state or already used), and a response with
    /// neither a code nor an error are refused before any token is read, with the token
    /// endpoint never called. A provider error still ends on the fixed failure page.
    /// </summary>
    [Theory]
    [InlineData("post-id-token-fresh", "response_invalid")]
    [InlineData("post-id-token-used", "response_invalid")]
    // The handler itself refuses a query response carrying a token, before MessageReceived.
    [InlineData("get-id-token", "failed")]
    [InlineData("get-code-and-id-token", "failed")]
    [InlineData("neither-code-nor-error", "response_invalid")]
    [InlineData("provider-error", "failed")]
    public async Task OnlyAQueryAuthorizationCodeResponseIsAccepted(string response, string outcome)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var issuer = await TestOidcIssuer.StartAsync(cancellationToken);
        issuer.Email = "implicit@example.test";
        await using var host = await StartAsync([(Slug, issuer, null)], cancellationToken);
        var browser = host.Browser();
        await browser.FetchAntiforgeryAsync(cancellationToken);

        var authorize = await StartLocationAsync(browser, Slug, link: false, null, cancellationToken);
        var query = QueryHelpers.ParseQuery(authorize.Query);
        var state = query["state"].ToString();
        var nonce = query["nonce"].ToString();
        var ceremony = browser.Cookies
            .Where(static cookie =>
                cookie.Key.StartsWith(ExternalAuthentication.CorrelationCookiePrefix, StringComparison.Ordinal) ||
                cookie.Key.StartsWith(ExternalAuthentication.NonceCookiePrefix, StringComparison.Ordinal))
            .ToArray();
        Assert.Equal(2, ceremony.Length);

        var sender = browser;
        if (response == "post-id-token-used")
        {
            // The state completes the code flow first; another browser then presents it
            // with the copied ceremony cookies and an ID token.
            var callback = await ProviderAsync(host, authorize, cancellationToken);
            var complete = await LocationAsync(browser, callback, cancellationToken);
            Assert.Equal("/", await LocationAsync(browser, complete, cancellationToken));
            sender = host.Browser();
            foreach (var (name, value) in ceremony)
            {
                sender.Cookies[name] = value;
            }
        }

        var users = await ScalarAsync<long>("SELECT count(*) FROM public.users", cancellationToken);
        var sessions = await ScalarAsync<long>("SELECT count(*) FROM grimoire_identity.browser_sessions", cancellationToken);
        var tokenRequests = issuer.TokenClientAuthentications.Count;
        var callbackPath = $"/auth/{Slug}/callback";
        using var request = response.StartsWith("post-", StringComparison.Ordinal)
            ? new HttpRequestMessage(HttpMethod.Post, callbackPath)
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["state"] = state,
                    ["id_token"] = issuer.IdToken(nonce)
                })
            }
            : new HttpRequestMessage(HttpMethod.Get, QueryHelpers.AddQueryString(callbackPath, response switch
            {
                "get-id-token" => new Dictionary<string, string?> { ["state"] = state, ["id_token"] = issuer.IdToken(nonce) },
                "get-code-and-id-token" => new Dictionary<string, string?> { ["state"] = state, ["code"] = "not-a-code", ["id_token"] = issuer.IdToken(nonce) },
                "provider-error" => new Dictionary<string, string?> { ["state"] = state, ["error"] = "access_denied" },
                _ => new Dictionary<string, string?> { ["state"] = state }
            }));
        using (var refused = await sender.SendAsync(request, cancellationToken))
        {
            var body = await refused.Content.ReadAsStringAsync(cancellationToken);
            Assert.True(refused.StatusCode == HttpStatusCode.Found, $"The callback returned {(int)refused.StatusCode}: {body}");
            Assert.Equal("/users/log-in?reason=external-failed", refused.Headers.Location!.OriginalString);
            AssertAuthHeaders(refused);
        }

        Assert.Null(sender.Cookies.GetValueOrDefault(ExternalTicketCookie.CookieName));
        Assert.Null(await sender.SessionUserAsync(cancellationToken));
        Assert.Equal(users, await ScalarAsync<long>("SELECT count(*) FROM public.users", cancellationToken));
        Assert.Equal(sessions, await ScalarAsync<long>("SELECT count(*) FROM grimoire_identity.browser_sessions", cancellationToken));
        Assert.Equal(response == "post-id-token-used" ? 1 : 0, await ScalarAsync<long>("SELECT count(*) FROM public.external_identities", cancellationToken));
        Assert.Equal(tokenRequests, issuer.TokenClientAuthentications.Count);
        Assert.Contains(_logs.Entries, entry =>
            entry.EventId.Id == 1415 && Equals(entry.Properties["outcome"], outcome) && Equals(entry.Properties["provider"], Slug));
    }

    private static async Task AssertInvalidApprovalAsync(AccountBrowser browser, string token, CancellationToken cancellationToken)
    {
        using (var preview = await browser.PostJsonAsync(PreviewPath, new { token }, cancellationToken))
        {
            await AssertProblemAsync(preview, HttpStatusCode.BadRequest, "urn:grimoire:problem:invalid-link", PreviewPath, "post");
        }

        using (var consume = await browser.PostJsonAsync(ApprovalConsumePath, new { token }, cancellationToken))
        {
            await AssertProblemAsync(consume, HttpStatusCode.BadRequest, "urn:grimoire:problem:invalid-link", ApprovalConsumePath, "post");
        }
    }

    private static string ApprovalTokenOf(AccountMessage message)
    {
        var start = message.Text.IndexOf(ApprovalMarker, StringComparison.Ordinal);
        Assert.True(start >= 0, "The message carries no approval link.");
        start += ApprovalMarker.Length;
        var end = start;
        while (end < message.Text.Length && (char.IsAsciiLetterOrDigit(message.Text[end]) || message.Text[end] is '-' or '_'))
        {
            end++;
        }

        return message.Text[start..end];
    }

    /// <summary>The whole ceremony: start, provider, callback, and completion. Returns the final location.</summary>
    private static async Task<string> RunAsync(
        ExternalHost host,
        AccountBrowser browser,
        string slug,
        CancellationToken cancellationToken,
        bool link = false,
        string? returnUrl = null)
    {
        if (browser.AntiforgeryToken is null)
        {
            await browser.FetchAntiforgeryAsync(cancellationToken);
        }

        var authorize = await StartLocationAsync(browser, slug, link, returnUrl, cancellationToken);
        var callback = await ProviderAsync(host, authorize, cancellationToken);
        var complete = await LocationAsync(browser, callback, cancellationToken);
        return complete == $"/auth/{slug}/complete"
            ? await LocationAsync(browser, complete, cancellationToken, AssertAuthHeaders)
            : complete;
    }

    private static async Task<Uri> StartLocationAsync(
        AccountBrowser browser,
        string slug,
        bool link,
        string? returnUrl,
        CancellationToken cancellationToken)
    {
        using var response = await PostStartAsync(browser, slug, link, returnUrl, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        Assert.True(response.StatusCode == HttpStatusCode.Found, $"The start returned {(int)response.StatusCode}: {body}");
        return response.Headers.Location!;
    }

    private static async Task<HttpResponseMessage> PostStartAsync(
        AccountBrowser browser,
        string slug,
        bool link,
        string? returnUrl,
        CancellationToken cancellationToken,
        string query = "")
    {
        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        if (browser.AntiforgeryToken is { } token)
        {
            fields["__RequestVerificationToken"] = token;
        }

        if (returnUrl is not null)
        {
            fields["returnUrl"] = returnUrl;
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, (link ? $"/auth/{slug}/link" : $"/auth/{slug}") + query)
        {
            Content = new FormUrlEncodedContent(fields)
        };
        return await browser.SendAsync(request, cancellationToken);
    }

    /// <summary>The user agent at the provider: follows the authorization request to the callback.</summary>
    private static async Task<string> ProviderAsync(ExternalHost host, Uri authorize, CancellationToken cancellationToken)
    {
        using var response = await host.Provider.GetAsync(authorize, cancellationToken);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var callback = response.Headers.Location!;
        Assert.Equal(IssuerOrigin, callback.GetLeftPart(UriPartial.Authority));
        return callback.PathAndQuery;
    }

    private static async Task<string> LocationAsync(
        AccountBrowser browser,
        string pathAndQuery,
        CancellationToken cancellationToken,
        Action<HttpResponseMessage>? assert = null)
    {
        using var response = await SendAsync(browser, HttpMethod.Get, pathAndQuery, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        Assert.True(response.StatusCode == HttpStatusCode.Found, $"{pathAndQuery} returned {(int)response.StatusCode}: {body}");
        assert?.Invoke(response);
        return response.Headers.Location!.OriginalString;
    }

    private static string StateOf(string pathAndQuery)
    {
        return QueryHelpers.ParseQuery(new Uri("http://localhost" + pathAndQuery).Query)["state"].ToString();
    }

    private static string WithQuery(string pathAndQuery, string name, string? value)
    {
        var uri = new Uri("http://localhost" + pathAndQuery);
        var query = QueryHelpers.ParseQuery(uri.Query)
            .Where(entry => entry.Key != name)
            .ToDictionary(static entry => entry.Key, static entry => (string?)entry.Value.ToString(), StringComparer.Ordinal);
        if (value is not null)
        {
            query[name] = value;
        }

        return QueryHelpers.AddQueryString(uri.AbsolutePath, query);
    }

    private static async Task<HttpResponseMessage> SendAsync(
        AccountBrowser browser,
        HttpMethod method,
        string path,
        CancellationToken cancellationToken,
        bool expectedUser = true)
    {
        using var request = new HttpRequestMessage(method, path);
        if (method != HttpMethod.Get)
        {
            if (browser.AntiforgeryToken is { } token)
            {
                request.Headers.Add("X-XSRF-TOKEN", token);
            }

            if (expectedUser && browser.ExpectedUser is { } expected)
            {
                request.Headers.Add("X-Grimoire-Expected-User", expected.ToString("D"));
            }
        }

        return await browser.SendAsync(request, cancellationToken);
    }

    private static IEnumerable<Microsoft.Net.Http.Headers.SetCookieHeaderValue> CookiesNamed(HttpResponseMessage response, string prefix)
    {
        return response.Headers.TryGetValues("Set-Cookie", out var values)
            ? values
                .Select(static value => Microsoft.Net.Http.Headers.SetCookieHeaderValue.TryParse(value, out var cookie) ? cookie : null)
                .OfType<Microsoft.Net.Http.Headers.SetCookieHeaderValue>()
                .Where(cookie => cookie.Name.ToString().StartsWith(prefix, StringComparison.Ordinal) && cookie.Value.Length > 0)
            : [];
    }

    /// <summary>A refused start: <c>303</c> to a fixed page, no body, and no ceremony cookie.</summary>
    private static async Task AssertRefusedAsync(HttpResponseMessage response, string location)
    {
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.True(response.StatusCode == HttpStatusCode.SeeOther, $"Expected 303, got {(int)response.StatusCode}: {body}");
        Assert.Equal(location, response.Headers.Location!.OriginalString);
        Assert.Empty(body);
        AssertAuthHeaders(response);
        Assert.Empty(CookiesNamed(response, ExternalAuthentication.CorrelationCookiePrefix));
        Assert.Empty(CookiesNamed(response, ExternalAuthentication.NonceCookiePrefix));
        Assert.Empty(CookiesNamed(response, ExternalTicketCookie.CookieName));
        Assert.Empty(CookiesNamed(response, AccountTestHosts.SessionCookie));
    }

    private static async Task AssertProblemAsync(
        HttpResponseMessage response,
        HttpStatusCode status,
        string type,
        string documentedPath,
        string method)
    {
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.True(response.StatusCode == status, $"Expected {(int)status}, got {(int)response.StatusCode}: {body}");
        Assert.Equal(ProblemJson, response.Content.Headers.ContentType?.MediaType);
        if (documentedPath.StartsWith("/auth", StringComparison.Ordinal))
        {
            AssertAuthHeaders(response);
        }
        else
        {
            AssertAccountHeaders(response);
        }

        using var problem = JsonDocument.Parse(body);
        Assert.Equal(type, problem.RootElement.GetProperty("type").GetString());
        AppOpenApiDocument.AssertConformsToResponse(documentedPath, (int)status, ProblemJson, problem.RootElement, method);
    }

    private static void AssertAccountHeaders(HttpResponseMessage response)
    {
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        Assert.Equal("frame-ancestors 'none'", Assert.Single(response.Headers.GetValues("Content-Security-Policy")));
        Assert.Equal("nosniff", Assert.Single(response.Headers.GetValues("X-Content-Type-Options")));
    }

    private static void AssertAuthHeaders(HttpResponseMessage response)
    {
        AssertAccountHeaders(response);
        Assert.Equal("no-referrer", Assert.Single(response.Headers.GetValues("Referrer-Policy")));
    }

    private async Task<Guid> SeedUserAsync(string email, CancellationToken cancellationToken)
    {
        var id = Guid.NewGuid();
        await ExecuteAsync(
            "INSERT INTO public.users (id, email, hashed_password, confirmed_at, is_admin, product_tier, preferred_locale, inserted_at, updated_at) " +
            $"VALUES ('{id}', '{email}', NULL, '2026-01-01 00:00:00', false, 'free', 'en-US', '2026-01-01 00:00:00', '2026-01-01 00:00:00')",
            cancellationToken);
        return id;
    }

    private Task ExecuteAsync(string sql, CancellationToken cancellationToken)
    {
        return fixture.ExecuteAdminAsync(sql, cancellationToken);
    }

    private Task<T> ScalarAsync<T>(string sql, CancellationToken cancellationToken)
    {
        return fixture.ScalarAdminAsync<T>(sql, cancellationToken);
    }

    private Task<ExternalHost> StartAsync(
        IReadOnlyList<(string Slug, TestOidcIssuer Issuer, string? Method)> providers,
        CancellationToken cancellationToken)
    {
        return StartAsync(providers, settings: null, cancellationToken);
    }

    private async Task<ExternalHost> StartAsync(
        IReadOnlyList<(string Slug, TestOidcIssuer Issuer, string? Method)> providers,
        IReadOnlyDictionary<string, string?>? settings,
        CancellationToken cancellationToken,
        bool reset = true)
    {
        if (reset)
        {
            await fixture.ResetAsync(cancellationToken);
            await fixture.MigrateAsync(cancellationToken);
        }

        var allSettings = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["Platform:ReadinessPollInterval"] = "00:00:00.100"
        };
        foreach (var (slug, issuer, method) in providers)
        {
            foreach (var (key, value) in issuer.Settings(slug, slug == Slug ? Label : $"{slug} label", method))
            {
                allSettings[key] = value;
            }
        }

        foreach (var (key, value) in settings ?? new Dictionary<string, string?>())
        {
            allSettings[key] = value;
        }

        var factory = new GrimoireWebApplicationFactory(
            fixture.WebConnectionString,
            allSettings,
            builder =>
            {
                builder.UseEnvironment(Environments.Development);
                builder.ConfigureLogging(logging => logging.AddProvider(_logs));
                builder.ConfigureTestServices(services =>
                {
                    services.AddSingleton<IAccountMailer>(_mailer);
                    services.AddSingleton<TimeProvider>(_time);
                    AccountTestHosts.UseTestRemoteAddress(services);
                });
            });
        var client = factory.CreateRawClient();
        await AccountTestHosts.WaitUntilReadyAsync(client, cancellationToken);
        var provider = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
        return new ExternalHost(factory, client, provider);
    }

    private sealed class ExternalHost(GrimoireWebApplicationFactory factory, HttpClient client, HttpClient provider) : IAsyncDisposable
    {
        public HttpClient Provider => provider;

        public IServiceProvider Services => factory.Services;

        public AccountBrowser Browser()
        {
            return new AccountBrowser(client);
        }

        public async ValueTask DisposeAsync()
        {
            provider.Dispose();
            client.Dispose();
            await factory.DisposeAsync();
        }
    }

    /// <summary>The system clock plus an offset a test can move forward, or a fixed instant.</summary>
    private sealed class ShiftedTimeProvider : TimeProvider
    {
        public TimeSpan Offset { get; set; }

        public DateTimeOffset? Frozen { get; set; }

        public override DateTimeOffset GetUtcNow()
        {
            return Frozen ?? base.GetUtcNow() + Offset;
        }
    }
}
