using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Grimoire.Server.Features.Accounts.Internal.Mail;
using Grimoire.Server.Features.Accounts.Internal.Persistence;
using Grimoire.Server.IntegrationTests.Diagnostics;
using Grimoire.Server.IntegrationTests.OpenApi;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Grimoire.Server.IntegrationTests.Accounts;

/// <summary>
/// Password sign-in and replacement, the settings endpoints, and the password abuse
/// controls through the real composition root against PostgreSQL 16: the design's
/// Passwords row, the settings and recency rules, the stable-user adoption proof, and
/// the owner-lockout guarantee (design Decisions 7, 8, and 17; Task 4.6).
/// </summary>
[Collection(PersistencePostgreSqlTestGroup.Name)]
public sealed class AccountPasswordSettingsPostgreSqlTests(PostgreSqlFixture fixture) : IDisposable
{
    private const string Sessions = "grimoire_identity.browser_sessions";
    private const string Tokens = "grimoire_identity.one_time_tokens";
    private const string PasswordSessionPath = "/app-api/account/password-sessions";
    private const string PasswordPath = "/app-api/account/password";
    private const string SettingsPath = "/app-api/account/settings";
    private const string LocalePath = "/app-api/account/locale";
    private const string EmailChangesPath = "/app-api/account/email-changes";
    private const string EmailChangeConsumePath = "/app-api/account/email-changes/consume";
    private const string ConfirmEmailMarker = "/users/settings/confirm-email/";

    private readonly CapturingAccountMailer _mailer = new();
    private readonly CountingPasswordHasher _hasher = new();
    private readonly TestLogCollectorProvider _logs = new();

    [Fact]
    public async Task PhoenixBcryptPasswordSignsInRehashesToV3AndTheNextSignInUsesV3()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var userId = await SeedUserAsync("phoenix.user@example.test", PhoenixBcryptVectors.PhoenixCost12, cancellationToken, locale: null);
        var browser = host.Browser();
        browser.AcceptLanguage = "en-GB";

        using var response = await PasswordSignInAsync(
            browser,
            "  Phoenix.User@Example.TEST ",
            PhoenixBcryptVectors.Password,
            cancellationToken,
            returnUrl: "/cards?page=2");
        var body = await response.Content.ReadAsStringAsync(cancellationToken);

        Assert.True(response.StatusCode == HttpStatusCode.OK, body);
        AssertAccountHeaders(response);
        using var signIn = JsonDocument.Parse(body);
        TargetOpenApiDocument.AssertConformsToResponse(PasswordSessionPath, 200, "application/json", signIn.RootElement, "post");
        Assert.Equal(userId, signIn.RootElement.GetProperty("userId").GetGuid());
        Assert.Equal("/cards?page=2", signIn.RootElement.GetProperty("next").GetString());
        var cookie = SetCookies.Find(response, AccountTestHosts.SessionCookie);
        Assert.NotNull(cookie);
        SetCookies.AssertProtectedSessionCookie(cookie, remembered: false);

        // The bcrypt path never touched the V3 hasher; the stored value is now V3.
        Assert.Empty(_hasher.Verifications);
        var stored = await ScalarAsync<string>($"SELECT hashed_password FROM public.users WHERE id = '{userId}'", cancellationToken);
        Assert.Equal(0x01, Convert.FromBase64String(stored)[0]);
        Assert.Equal(
            PasswordVerificationResult.Success,
            new PasswordHasher<AccountUser>().VerifyHashedPassword(new AccountUser(), stored, PhoenixBcryptVectors.Password));
        Assert.Equal(1L, await ScalarAsync<long>(
            $"SELECT count(*) FROM {Sessions} WHERE user_id = '{userId}' AND authentication_method = 'password' AND NOT remember",
            cancellationToken));
        Assert.Equal(1L, await ScalarAsync<long>(
            $"SELECT count(*) FROM public.users WHERE id = '{userId}' AND last_login_at IS NOT NULL AND preferred_locale = 'en-GB'",
            cancellationToken));
        Assert.Equal(userId, await browser.SessionUserAsync(cancellationToken));

        // The next sign-in verifies the V3 value once and leaves it as it is.
        var second = host.Browser();
        using (var again = await PasswordSignInAsync(second, "phoenix.user@example.test", PhoenixBcryptVectors.Password, cancellationToken, remember: true))
        {
            Assert.Equal(HttpStatusCode.OK, again.StatusCode);
            SetCookies.AssertProtectedSessionCookie(SetCookies.Find(again, AccountTestHosts.SessionCookie)!, remembered: true);
        }

        Assert.Equal(1, _hasher.RealVerifications);
        Assert.Equal(0, _hasher.DummyVerifications);
        Assert.Equal(stored, await ScalarAsync<string>($"SELECT hashed_password FROM public.users WHERE id = '{userId}'", cancellationToken));

        var identity = _logs.Entries.Where(static entry => entry.Category == "Grimoire.Server.Identity").ToArray();
        Assert.Contains(identity, entry => entry.EventId.Id == 1408 && Equals(entry.Properties["outcome"], "signed_in_rehashed") && Equals(entry.Properties["userId"], userId));
        Assert.Contains(identity, entry => entry.EventId.Id == 1408 && Equals(entry.Properties["outcome"], "signed_in"));
        Assert.Contains(identity, static entry => entry.EventId.Id == 1402 && Equals(entry.Properties["method"], "password"));
        var emitted = string.Join('\n', _logs.Entries.Select(static entry => entry.SearchableText));
        foreach (var secret in new[] { "phoenix.user", PhoenixBcryptVectors.Password, PhoenixBcryptVectors.PhoenixCost12, stored, cookie.Value.ToString() })
        {
            Assert.DoesNotContain(secret, emitted, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Theory]
    [InlineData("unknown-email", 1, 0)]
    [InlineData("null-hash", 1, 0)]
    [InlineData("malformed-hash", 1, 0)]
    [InlineData("unknown-format-hash", 1, 0)]
    [InlineData("invalid-email", 1, 0)]
    [InlineData("missing-body", 1, 0)]
    [InlineData("wrong-bcrypt", 0, 0)]
    [InlineData("wrong-v3", 0, 1)]
    public async Task InvalidCredentialsAreOneGenericOutcome(string variant, int dummyVerifications, int realVerifications)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var v3 = new PasswordHasher<AccountUser>().HashPassword(new AccountUser(), PhoenixBcryptVectors.Password);
        var storedHash = variant switch
        {
            "null-hash" => null,
            "malformed-hash" => "$2b$12$RedactionSentinelTruncated",
            "unknown-format-hash" => "$pbkdf2-sha512$160000$RedactionSentinelSalt$RedactionSentinelHashE",
            "wrong-v3" => v3,
            _ => PhoenixBcryptVectors.PhoenixCost4
        };
        var userId = await SeedUserAsync("generic@example.test", storedHash, cancellationToken);
        var browser = host.Browser();
        await browser.FetchAntiforgeryAsync(cancellationToken);
        _hasher.Reset();

        HttpResponseMessage response;
        if (variant == "missing-body")
        {
            // A JSON request with an empty body: routing still needs the JSON content type.
            using var request = new HttpRequestMessage(HttpMethod.Post, PasswordSessionPath)
            {
                Content = new ByteArrayContent([])
            };
            request.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
            request.Headers.Add("X-XSRF-TOKEN", browser.AntiforgeryToken);
            response = await browser.SendAsync(request, cancellationToken);
        }
        else
        {
            var (email, password) = variant switch
            {
                "unknown-email" => ("nobody@example.test", PhoenixBcryptVectors.Password),
                "invalid-email" => ("not an email", PhoenixBcryptVectors.Password),
                "wrong-bcrypt" or "wrong-v3" => ("generic@example.test", "the wrong password"),
                _ => ("generic@example.test", PhoenixBcryptVectors.Password)
            };
            response = await PasswordSignInAsync(browser, email, password, cancellationToken);
        }

        using (response)
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            AssertAccountHeaders(response);
            using var problem = JsonDocument.Parse(body);
            Assert.Equal("urn:grimoire:problem:invalid-credentials", problem.RootElement.GetProperty("type").GetString());
            Assert.Equal("Invalid email or password.", problem.RootElement.GetProperty("title").GetString());
            Assert.Equal(
                ["instance", "status", "title", "traceId", "type"],
                problem.RootElement.EnumerateObject().Select(static property => property.Name).Order(StringComparer.Ordinal));
            TargetOpenApiDocument.AssertConformsToResponse(PasswordSessionPath, 401, "application/problem+json", problem.RootElement, "post");
            Assert.Null(SetCookies.Find(response, AccountTestHosts.SessionCookie));
        }

        Assert.Equal(dummyVerifications, _hasher.DummyVerifications);
        Assert.Equal(realVerifications, _hasher.RealVerifications);
        Assert.Equal(0L, await ScalarAsync<long>($"SELECT count(*) FROM {Sessions}", cancellationToken));
        Assert.Equal(
            storedHash ?? "<null>",
            await ScalarAsync<string>($"SELECT coalesce(hashed_password, '<null>') FROM public.users WHERE id = '{userId}'", cancellationToken));
    }

    /// <summary>
    /// A user in a database built from the adopted-shape manifest, with an existing
    /// identifier, administrator flag, premium tier, saved locale, Phoenix bcrypt hash,
    /// external identity, and a product row that references it, signs in by password
    /// and by magic link under the same identifier, and every reference stays intact.
    /// </summary>
    [Fact]
    public async Task ManifestFixtureUserKeepsItsIdentifierAndProductReferencesAcrossPasswordAndMagicLinkSignIn()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var userId = Guid.Parse("4f1c2b6e-8a7d-4e21-9c3b-5d6e7f8a9b0c");
        const string email = "adopted.owner@example.test";
        await ExecuteAsync(
            "INSERT INTO public.users (id, email, hashed_password, confirmed_at, last_login_at, is_admin, product_tier, preferred_locale, inserted_at, updated_at) " +
            $"VALUES ('{userId}', '{email}', '{PhoenixBcryptVectors.PhoenixCost4}', '2026-01-01 00:00:00', NULL, true, 'premium', 'en-GB', " +
            "'2026-01-01 00:00:00', '2026-01-01 00:00:00');" +
            "INSERT INTO public.external_identities (id, provider, issuer, subject, email, email_verified, claims, last_used_at, user_id, inserted_at, updated_at) " +
            "VALUES ('a0000000-0000-0000-0000-000000000001', 'fixture-provider', 'https://issuer.example.invalid', 'fixture-subject', " +
            $"'{email}', true, '{{}}', '2026-01-02 00:00:00', '{userId}', '2026-01-02 00:00:00', '2026-01-02 00:00:00');" +
            // A product table shaped like the Phoenix ones: it references users.id and cascades.
            "CREATE TABLE public.decks (id uuid PRIMARY KEY, name varchar(255) NOT NULL, " +
            "user_id uuid NOT NULL CONSTRAINT decks_user_id_fkey REFERENCES public.users(id) ON DELETE CASCADE);" +
            $"INSERT INTO public.decks (id, name, user_id) VALUES ('d0000000-0000-0000-0000-000000000001', 'Fixture deck', '{userId}');",
            cancellationToken);

        var byPassword = host.Browser();
        byPassword.AcceptLanguage = "en-US";
        using (var signIn = await PasswordSignInAsync(byPassword, email, PhoenixBcryptVectors.Password, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, signIn.StatusCode);
            using var body = JsonDocument.Parse(await signIn.Content.ReadAsStringAsync(cancellationToken));
            Assert.Equal(userId, body.RootElement.GetProperty("userId").GetGuid());
        }

        var byLink = host.Browser();
        byLink.AcceptLanguage = "en-US";
        Assert.Equal(userId, await byLink.SignInAsync(_mailer, email, cancellationToken));
        Assert.Equal(userId, await byPassword.SessionUserAsync(cancellationToken));
        Assert.Equal(userId, await byLink.SessionUserAsync(cancellationToken));

        Assert.Equal(1L, await ScalarAsync<long>(
            $"SELECT count(*) FROM public.users WHERE id = '{userId}' AND email = '{email}' AND is_admin AND product_tier = 'premium' " +
            "AND preferred_locale = 'en-GB' AND confirmed_at = '2026-01-01 00:00:00' AND last_login_at IS NOT NULL " +
            "AND hashed_password NOT LIKE '$%'",
            cancellationToken));
        Assert.Equal(1L, await ScalarAsync<long>("SELECT count(*) FROM public.users", cancellationToken));
        Assert.Equal(1L, await ScalarAsync<long>(
            $"SELECT count(*) FROM public.external_identities WHERE user_id = '{userId}' AND subject = 'fixture-subject'",
            cancellationToken));
        Assert.Equal(1L, await ScalarAsync<long>(
            "SELECT count(*) FROM public.decks d JOIN public.users u ON u.id = d.user_id WHERE d.id = 'd0000000-0000-0000-0000-000000000001'",
            cancellationToken));
        Assert.Equal(1L, await ScalarAsync<long>(
            "SELECT count(*) FROM pg_constraint WHERE conname = 'decks_user_id_fkey' AND convalidated AND confdeltype = 'c' " +
            "AND confrelid = 'public.users'::regclass",
            cancellationToken));
        Assert.Equal(2L, await ScalarAsync<long>($"SELECT count(*) FROM {Sessions} WHERE user_id = '{userId}'", cancellationToken));
    }

    [Fact]
    public async Task PasswordReplacementNeedsTwentyMinuteRecencyAndRevokesEveryCredential()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        const string email = "replace@example.test";
        var browser = host.Browser();
        var userId = await browser.SignInAsync(_mailer, email, cancellationToken);
        var other = host.Browser();
        await other.SignInAsync(_mailer, email, cancellationToken);
        using (var pending = await host.Browser().RequestAccessAsync(email, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Accepted, pending.StatusCode);
        }

        var pendingLink = _mailer.LatestToken(email);
        var presentedCookie = browser.SessionCookie!;
        const string replacement = "a brand new passphrase";

        // Anonymous, stale, and switched-principal requests change nothing.
        var anonymous = host.Browser();
        await anonymous.FetchAntiforgeryAsync(cancellationToken);
        using (var unauthenticated = await anonymous.PostJsonAsync(PasswordPath, new { password = replacement }, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, unauthenticated.StatusCode);
        }

        await AgeAuthenticationAsync(userId, TimeSpan.FromMinutes(21), cancellationToken);
        using (var stale = await browser.PostJsonAsync(PasswordPath, new { password = replacement }, cancellationToken))
        {
            await AssertProblemAsync(stale, HttpStatusCode.Forbidden, "urn:grimoire:problem:reauthentication-required", PasswordPath, "post");
        }

        await AgeAuthenticationAsync(userId, TimeSpan.FromMinutes(-2), cancellationToken);
        var expected = browser.ExpectedUser;
        browser.ExpectedUser = Guid.NewGuid();
        using (var switched = await browser.PostJsonAsync(PasswordPath, new { password = replacement }, cancellationToken))
        {
            await AssertProblemAsync(switched, HttpStatusCode.Conflict, "urn:grimoire:problem:principal-changed", PasswordPath, "post");
        }

        browser.ExpectedUser = expected;

        // The baseline rules: 12 to 72 characters, at most 72 bytes, a matching confirmation.
        foreach (var (body, field) in new (object Body, string Field)[]
                 {
                     (new { password = "elevenchars" }, "password"),
                     (new { password = new string('a', 73) }, "password"),
                     (new { password = new string('é', 37) }, "password"),
                     (new { password = replacement, passwordConfirmation = "something else" }, "passwordConfirmation")
                 })
        {
            using var invalid = await browser.PostJsonAsync(PasswordPath, body, cancellationToken);
            using var problem = await AssertProblemAsync(invalid, HttpStatusCode.BadRequest, "urn:grimoire:problem:validation", PasswordPath, "post");
            Assert.True(problem.RootElement.GetProperty("errors").TryGetProperty(field, out _), $"No {field} error.");
        }

        Assert.Equal(1L, await ScalarAsync<long>($"SELECT count(*) FROM public.users WHERE id = '{userId}' AND hashed_password IS NULL", cancellationToken));
        Assert.Equal(2L, await ScalarAsync<long>($"SELECT count(*) FROM {Sessions}", cancellationToken));

        // An authentication 19 minutes old is recent enough for a replacement.
        await AgeAuthenticationAsync(userId, TimeSpan.FromMinutes(19), cancellationToken);
        using (var replaced = await browser.PostJsonAsync(
                   PasswordPath,
                   new { password = replacement, passwordConfirmation = replacement },
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.NoContent, replaced.StatusCode);
            AssertAccountHeaders(replaced);
            var cookie = SetCookies.Find(replaced, AccountTestHosts.SessionCookie);
            Assert.NotNull(cookie);
            Assert.NotEqual(presentedCookie, cookie.Value.ToString());
        }

        // Only the new session survives; it has a fresh authentication time and the
        // password method. Every other session and every one-time token is gone.
        Assert.Equal(1L, await ScalarAsync<long>(
            $"SELECT count(*) FROM {Sessions} WHERE user_id = '{userId}' AND authentication_method = 'password' " +
            "AND authenticated_at > now() - interval '1 minute'",
            cancellationToken));
        Assert.Equal(1L, await ScalarAsync<long>($"SELECT count(*) FROM {Sessions}", cancellationToken));
        Assert.Equal(0L, await ScalarAsync<long>($"SELECT count(*) FROM {Tokens}", cancellationToken));
        Assert.Equal(userId, await browser.SessionUserAsync(cancellationToken));
        Assert.Null(await other.SessionUserAsync(cancellationToken));
        Assert.Null(await host.Browser(presentedCookie).SessionUserAsync(cancellationToken));
        using (var revokedLink = await host.Browser().ConsumeAsync(pendingLink, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.BadRequest, revokedLink.StatusCode);
        }

        var stored = await ScalarAsync<string>($"SELECT hashed_password FROM public.users WHERE id = '{userId}'", cancellationToken);
        Assert.Equal(0x01, Convert.FromBase64String(stored)[0]);
        using (var signIn = await PasswordSignInAsync(host.Browser(), email, replacement, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, signIn.StatusCode);
        }

        // The same browser's antiforgery token stays bound to the same user.
        using (var settings = await SendAsync(browser, HttpMethod.Get, SettingsPath, null, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, settings.StatusCode);
        }

        Assert.Contains(_logs.Entries, entry => entry.EventId.Id == 1409 && Equals(entry.Properties["userId"], userId));
        Assert.DoesNotContain(
            replacement,
            string.Join('\n', _logs.Entries.Select(static entry => entry.SearchableText)),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task SettingsReadAndEveryMutationNeedATenMinuteAuthentication()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var browser = host.Browser();
        browser.AcceptLanguage = "en-GB";
        var userId = await browser.SignInAsync(_mailer, "settings@example.test", cancellationToken);
        await ExecuteAsync(
            "INSERT INTO public.external_identities (id, provider, issuer, subject, email, email_verified, claims, last_used_at, user_id, inserted_at, updated_at) " +
            "VALUES ('b0000000-0000-0000-0000-000000000001', 'example-oidc', 'https://issuer.example.invalid', 'settings-subject', " +
            $"NULL, false, '{{}}', '2026-01-02 00:00:00', '{userId}', '2026-01-02 00:00:00', '2026-01-02 00:00:00')",
            cancellationToken);

        using (var read = await SendAsync(browser, HttpMethod.Get, SettingsPath, null, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, read.StatusCode);
            AssertAccountHeaders(read);
            using var body = JsonDocument.Parse(await read.Content.ReadAsStringAsync(cancellationToken));
            TargetOpenApiDocument.AssertConformsToResponse(SettingsPath, 200, "application/json", body.RootElement);
            Assert.Equal("settings@example.test", body.RootElement.GetProperty("email").GetString());
            Assert.Equal("en-GB", body.RootElement.GetProperty("locale").GetString());
            Assert.Empty(body.RootElement.GetProperty("linkableProviders").EnumerateArray());
            var identity = Assert.Single(body.RootElement.GetProperty("identities").EnumerateArray());
            Assert.Equal("b0000000-0000-0000-0000-000000000001", identity.GetProperty("id").GetString());
            Assert.Equal("example-oidc", identity.GetProperty("provider").GetString());
            Assert.Equal("example-oidc", identity.GetProperty("label").GetString());
            Assert.Equal(JsonValueKind.Null, identity.GetProperty("email").ValueKind);
            Assert.DoesNotContain("settings-subject", body.RootElement.GetRawText(), StringComparison.Ordinal);
        }

        using (var request = await browser.PostJsonAsync(EmailChangesPath, new { email = "settings.next@example.test" }, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Accepted, request.StatusCode);
        }

        var link = ConfirmEmailToken(_mailer.To("settings.next@example.test")[^1]);
        var mails = _mailer.Messages.Count;

        // Ten minutes and a second: every settings call is refused and nothing changes.
        await AgeAuthenticationAsync(userId, TimeSpan.FromMinutes(10) + TimeSpan.FromSeconds(1), cancellationToken);
        using (var read = await SendAsync(browser, HttpMethod.Get, SettingsPath, null, cancellationToken))
        {
            await AssertProblemAsync(read, HttpStatusCode.Forbidden, "urn:grimoire:problem:reauthentication-required", SettingsPath, "get");
        }

        using (var locale = await SendAsync(browser, HttpMethod.Put, LocalePath, new { locale = "en-US" }, cancellationToken))
        {
            await AssertProblemAsync(locale, HttpStatusCode.Forbidden, "urn:grimoire:problem:reauthentication-required", LocalePath, "put");
        }

        using (var change = await browser.PostJsonAsync(EmailChangesPath, new { email = "settings.other@example.test" }, cancellationToken))
        {
            await AssertProblemAsync(change, HttpStatusCode.Forbidden, "urn:grimoire:problem:reauthentication-required", EmailChangesPath, "post");
        }

        using (var consume = await browser.PostJsonAsync(EmailChangeConsumePath, new { token = link }, cancellationToken))
        {
            await AssertProblemAsync(consume, HttpStatusCode.Forbidden, "urn:grimoire:problem:reauthentication-required", EmailChangeConsumePath, "post");
        }

        Assert.Equal(mails, _mailer.Messages.Count);
        Assert.Equal(1L, await ScalarAsync<long>(
            $"SELECT count(*) FROM public.users WHERE id = '{userId}' AND email = 'settings@example.test' AND preferred_locale = 'en-GB'",
            cancellationToken));
        Assert.Equal(1L, await ScalarAsync<long>(
            $"SELECT count(*) FROM {Tokens} WHERE purpose = 'email_change' AND consumed_at IS NULL",
            cancellationToken));

        // Reauthenticating makes the unconsumed link usable again.
        await browser.SignInAsync(_mailer, "settings@example.test", cancellationToken);
        using (var consume = await browser.PostJsonAsync(EmailChangeConsumePath, new { token = link }, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.NoContent, consume.StatusCode);
        }

        // Anonymous callers get 401, not the reauthentication problem.
        var anonymous = host.Browser();
        using (var read = await SendAsync(anonymous, HttpMethod.Get, SettingsPath, null, cancellationToken))
        {
            await AssertProblemAsync(read, HttpStatusCode.Unauthorized, "urn:grimoire:problem:unauthenticated", SettingsPath, "get");
        }
    }

    [Fact]
    public async Task LocaleAcceptsOnlyTheTwoSupportedValues()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var browser = host.Browser();
        var userId = await browser.SignInAsync(_mailer, "locale@example.test", cancellationToken);
        Assert.Equal("en-US", await ScalarAsync<string>($"SELECT preferred_locale FROM public.users WHERE id = '{userId}'", cancellationToken));

        using (var saved = await SendAsync(browser, HttpMethod.Put, LocalePath, new { locale = "en-GB" }, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.NoContent, saved.StatusCode);
            AssertAccountHeaders(saved);
        }

        Assert.Equal("en-GB", await ScalarAsync<string>($"SELECT preferred_locale FROM public.users WHERE id = '{userId}'", cancellationToken));
        Assert.Contains(_logs.Entries, entry => entry.EventId.Id == 1411 && Equals(entry.Properties["userId"], userId));

        foreach (var body in new object?[] { new { locale = "fr-FR" }, new { locale = "en-gb" }, new { locale = "" }, new { }, JsonElement.Parse("null") })
        {
            using var refused = await SendAsync(browser, HttpMethod.Put, LocalePath, body, cancellationToken);
            using var problem = await AssertProblemAsync(refused, HttpStatusCode.BadRequest, "urn:grimoire:problem:validation", LocalePath, "put");
            Assert.Equal("is invalid", problem.RootElement.GetProperty("errors").GetProperty("locale")[0].GetString());
        }

        browser.ExpectedUser = Guid.NewGuid();
        using (var switched = await SendAsync(browser, HttpMethod.Put, LocalePath, new { locale = "en-US" }, cancellationToken))
        {
            await AssertProblemAsync(switched, HttpStatusCode.Conflict, "urn:grimoire:problem:principal-changed", LocalePath, "put");
        }

        Assert.Equal("en-GB", await ScalarAsync<string>($"SELECT preferred_locale FROM public.users WHERE id = '{userId}'", cancellationToken));
    }

    [Fact]
    public async Task EmailChangeConfirmsOnceKeepsSessionsAndInvalidatesOtherPendingLinks()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        // Six requests below; the per-user request limit has its own test.
        await using var host = await StartAsync(
            cancellationToken,
            new Dictionary<string, string?> { ["Identity:RateLimits:EmailChangeRequestsPerUser"] = "10" });
        var browser = host.Browser();
        var userId = await browser.SignInAsync(_mailer, "before@example.test", cancellationToken);
        var secondDevice = host.Browser();
        await secondDevice.SignInAsync(_mailer, "before@example.test", cancellationToken);
        var stranger = host.Browser();
        await stranger.SignInAsync(_mailer, "stranger@example.test", cancellationToken);
        using (var pending = await host.Browser().RequestAccessAsync("before@example.test", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Accepted, pending.StatusCode);
        }

        var priorEmailLink = _mailer.LatestToken("before@example.test");

        foreach (var (email, message) in new[]
                 {
                     (" Before@Example.test ", "did not change"),
                     ("stranger@example.test", "has already been taken"),
                     ("no-at-sign", "must have the @ sign and no spaces"),
                     ("", "can't be blank")
                 })
        {
            using var refused = await browser.PostJsonAsync(EmailChangesPath, new { email }, cancellationToken);
            using var problem = await AssertProblemAsync(refused, HttpStatusCode.BadRequest, "urn:grimoire:problem:validation", EmailChangesPath, "post");
            Assert.Equal(message, problem.RootElement.GetProperty("errors").GetProperty("email")[0].GetString());
        }

        Assert.Equal(0L, await ScalarAsync<long>($"SELECT count(*) FROM {Tokens} WHERE purpose = 'email_change'", cancellationToken));

        foreach (var proposed in new[] { "After.One@Example.test", "after.two@example.test" })
        {
            using var accepted = await browser.PostJsonAsync(EmailChangesPath, new { email = proposed }, cancellationToken);
            Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
            AssertAccountHeaders(accepted);
            Assert.Empty(await accepted.Content.ReadAsByteArrayAsync(cancellationToken));
        }

        var message1 = Assert.Single(_mailer.To("after.one@example.test"));
        Assert.Equal("Update email instructions", message1.Subject);
        Assert.Contains("Hi after.one@example.test,", message1.Text, StringComparison.Ordinal);
        Assert.Contains("You can change your email by visiting the URL below:", message1.Text, StringComparison.Ordinal);
        var first = ConfirmEmailToken(message1);
        Assert.Contains($"http://localhost:4100{ConfirmEmailMarker}{first}", message1.Text, StringComparison.Ordinal);
        var second = ConfirmEmailToken(Assert.Single(_mailer.To("after.two@example.test")));

        // Only digests, bound to the prior email, seven days, the proposed address in the payload.
        var digest = Convert.ToHexStringLower(SHA256.HashData(WebEncoders.Base64UrlDecode(first)));
        Assert.Equal(1L, await ScalarAsync<long>(
            $"SELECT count(*) FROM {Tokens} WHERE encode(token_digest, 'hex') = '{digest}' AND purpose = 'email_change' " +
            $"AND user_id = '{userId}' AND bound_email = 'before@example.test' AND payload->>'email' = 'after.one@example.test' " +
            "AND expires_at = created_at + interval '7 days'",
            cancellationToken));
        Assert.Equal(0L, await ScalarAsync<long>(
            $"SELECT count(*) FROM {Tokens} WHERE payload::text LIKE '%{first}%'",
            cancellationToken));
        Assert.Equal("before@example.test", await ScalarAsync<string>($"SELECT email::text FROM public.users WHERE id = '{userId}'", cancellationToken));

        // Another user's link, or a malformed one, is the generic invalid link and consumes nothing.
        foreach (var (submitter, token) in new[] { (stranger, first), (browser, first[..20]), (browser, "") })
        {
            using var invalid = await submitter.PostJsonAsync(EmailChangeConsumePath, new { token }, cancellationToken);
            await AssertProblemAsync(invalid, HttpStatusCode.BadRequest, "urn:grimoire:problem:invalid-link", EmailChangeConsumePath, "post");
        }

        Assert.Equal(2L, await ScalarAsync<long>($"SELECT count(*) FROM {Tokens} WHERE purpose = 'email_change'", cancellationToken));
        Assert.Equal("stranger@example.test", await ScalarAsync<string>(
            "SELECT email::text FROM public.users WHERE email LIKE 'stranger%'",
            cancellationToken));

        // The expected-user header is not required; antiforgery still is.
        var expected = browser.ExpectedUser;
        browser.ExpectedUser = null;
        using (var withoutAntiforgery = await browser.PostJsonAsync(EmailChangeConsumePath, new { token = first }, cancellationToken, antiforgery: false))
        {
            await AssertProblemAsync(withoutAntiforgery, HttpStatusCode.BadRequest, "urn:grimoire:problem:antiforgery", EmailChangeConsumePath, "post");
        }

        using (var confirmed = await browser.PostJsonAsync(EmailChangeConsumePath, new { token = first }, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.NoContent, confirmed.StatusCode);
            AssertAccountHeaders(confirmed);
            Assert.Null(SetCookies.Find(confirmed, AccountTestHosts.SessionCookie));
        }

        browser.ExpectedUser = expected;
        Assert.Equal("after.one@example.test", await ScalarAsync<string>($"SELECT email::text FROM public.users WHERE id = '{userId}'", cancellationToken));
        Assert.Equal(0L, await ScalarAsync<long>($"SELECT count(*) FROM {Tokens} WHERE purpose = 'email_change'", cancellationToken));
        Assert.Equal(userId, await browser.SessionUserAsync(cancellationToken));
        Assert.Equal(userId, await secondDevice.SessionUserAsync(cancellationToken));

        foreach (var token in new[] { first, second })
        {
            using var used = await browser.PostJsonAsync(EmailChangeConsumePath, new { token }, cancellationToken);
            await AssertProblemAsync(used, HttpStatusCode.BadRequest, "urn:grimoire:problem:invalid-link", EmailChangeConsumePath, "post");
        }

        // A magic link bound to the prior email no longer signs in.
        using (var stale = await host.Browser().ConsumeAsync(priorEmailLink, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.BadRequest, stale.StatusCode);
        }

        Assert.Contains(_logs.Entries, entry => entry.EventId.Id == 1410 && Equals(entry.Properties["outcome"], "confirmed"));
        var emitted = string.Join('\n', _logs.Entries.Select(static entry => entry.SearchableText));
        foreach (var secret in new[] { "after.one", "before@example", first, second })
        {
            Assert.DoesNotContain(secret, emitted, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Theory]
    [InlineData("expired")]
    [InlineData("prior-email-changed")]
    [InlineData("address-taken-since")]
    public async Task UnusableEmailChangeLinksChangeNothing(string variant)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var browser = host.Browser();
        var userId = await browser.SignInAsync(_mailer, "holder@example.test", cancellationToken);
        using (var accepted = await browser.PostJsonAsync(EmailChangesPath, new { email = "wanted@example.test" }, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
        }

        var token = ConfirmEmailToken(_mailer.To("wanted@example.test")[^1]);
        var expectedEmail = "holder@example.test";
        switch (variant)
        {
            case "expired":
                await ExecuteAsync($"UPDATE {Tokens} SET expires_at = now() - interval '1 second' WHERE purpose = 'email_change'", cancellationToken);
                break;
            case "prior-email-changed":
                expectedEmail = "elsewhere@example.test";
                await ExecuteAsync($"UPDATE public.users SET email = '{expectedEmail}' WHERE id = '{userId}'", cancellationToken);
                break;
            default:
                await SeedUserAsync("wanted@example.test", null, cancellationToken);
                break;
        }

        using var response = await browser.PostJsonAsync(EmailChangeConsumePath, new { token }, cancellationToken);

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "urn:grimoire:problem:invalid-link", EmailChangeConsumePath, "post");
        Assert.Equal(expectedEmail, await ScalarAsync<string>($"SELECT email::text FROM public.users WHERE id = '{userId}'", cancellationToken));
        Assert.Equal(1L, await ScalarAsync<long>(
            $"SELECT count(*) FROM {Tokens} WHERE purpose = 'email_change' AND consumed_at IS NULL",
            cancellationToken));
    }

    /// <summary>
    /// The per-client-IP limit runs in the middleware before any per-email work: a
    /// limited request verifies nothing, and forwarded headers do not move it.
    /// </summary>
    [Fact]
    public async Task PasswordSessionsAreLimitedPerConnectionAddressBeforeAnyVerification()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(
            cancellationToken,
            new Dictionary<string, string?> { ["Identity:RateLimits:PasswordSessionsPerMinute"] = "2" });
        await SeedUserAsync("limited@example.test", PhoenixBcryptVectors.PhoenixCost4, cancellationToken);
        var browser = host.Browser();
        browser.RemoteAddress = "203.0.113.20";

        for (var attempt = 0; attempt < 2; attempt++)
        {
            using var failed = await PasswordSignInAsync(browser, $"nobody{attempt}@example.test", "irrelevant password", cancellationToken);
            Assert.Equal(HttpStatusCode.Unauthorized, failed.StatusCode);
        }

        _hasher.Reset();
        using (var request = new HttpRequestMessage(HttpMethod.Post, PasswordSessionPath))
        {
            request.Content = JsonContent.Create(new { email = "limited@example.test", password = PhoenixBcryptVectors.Password });
            request.Headers.Add("X-XSRF-TOKEN", browser.AntiforgeryToken);
            request.Headers.Add("X-Forwarded-For", "198.51.100.20");
            request.Headers.Add("Forwarded", "for=198.51.100.21");
            using var limited = await browser.SendAsync(request, cancellationToken);
            using var problem = await AssertProblemAsync(limited, HttpStatusCode.TooManyRequests, "urn:grimoire:problem:rate-limited", PasswordSessionPath, "post");
            Assert.True(limited.Headers.RetryAfter?.Delta > TimeSpan.Zero, "Retry-After is missing.");
            Assert.Null(SetCookies.Find(limited, AccountTestHosts.SessionCookie));
        }

        Assert.Empty(_hasher.Verifications);
        Assert.Equal(0L, await ScalarAsync<long>($"SELECT count(*) FROM {Sessions}", cancellationToken));

        var neighbour = host.Browser();
        neighbour.RemoteAddress = "203.0.113.21";
        using (var allowed = await PasswordSignInAsync(neighbour, "limited@example.test", PhoenixBcryptVectors.Password, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        }

        Assert.Contains(_logs.Entries, static entry => entry.EventId.Id == 1405 && Equals(entry.Properties["route"], "identity_password_sessions"));
    }

    [Fact]
    public async Task RepeatedFailuresRefuseOnlyTheAddressAndEmailPairWithoutVerifying()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        await SeedUserAsync("pair@example.test", V3("the pair password"), cancellationToken);
        var attacker = host.Browser();
        attacker.RemoteAddress = "203.0.113.30";

        for (var attempt = 0; attempt < 5; attempt++)
        {
            using var failed = await PasswordSignInAsync(attacker, "pair@example.test", $"guess {attempt}", cancellationToken);
            Assert.Equal(HttpStatusCode.Unauthorized, failed.StatusCode);
        }

        _hasher.Reset();
        using (var refused = await PasswordSignInAsync(attacker, "Pair@Example.test", "the pair password", cancellationToken))
        {
            using var problem = await AssertProblemAsync(refused, HttpStatusCode.TooManyRequests, "urn:grimoire:problem:rate-limited", PasswordSessionPath, "post");
            var retryAfter = refused.Headers.RetryAfter?.Delta;
            Assert.NotNull(retryAfter);
            Assert.InRange(retryAfter.Value, TimeSpan.FromMinutes(14), TimeSpan.FromMinutes(15));
        }

        Assert.Empty(_hasher.Verifications);
        Assert.Equal(0L, await ScalarAsync<long>($"SELECT count(*) FROM {Sessions}", cancellationToken));

        // The same address may still try another email, and another address this email.
        using (var otherEmail = await PasswordSignInAsync(attacker, "someone.else@example.test", "guess", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, otherEmail.StatusCode);
        }

        var owner = host.Browser();
        owner.RemoteAddress = "203.0.113.31";
        using (var signedIn = await PasswordSignInAsync(owner, "pair@example.test", "the pair password", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, signedIn.StatusCode);
        }

        Assert.Contains(_logs.Entries, static entry => entry.EventId.Id == 1405 && Equals(entry.Properties["route"], "identity_password_failures"));
        Assert.DoesNotContain(
            "203.0.113.30",
            string.Join('\n', _logs.Entries.Select(static entry => entry.SearchableText)),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// An attacker who exhausts the owner's failed-password and access-request quotas
    /// from other addresses gets <c>429</c>, yet the owner still signs in with an
    /// already-sent link, and with the correct password from a distinct address after
    /// at most the bounded delay (design Decision 17, shipped default limits).
    /// </summary>
    [Fact]
    public async Task AttackerExhaustingTheOwnersQuotasCannotStopTheOwnerSigningIn()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        const string email = "owner@example.test";
        const string password = "the owner's own password";
        var userId = await SeedUserAsync(email, V3(password), cancellationToken);

        var owner = host.Browser();
        owner.RemoteAddress = "198.51.100.40";
        using (var requested = await owner.RequestAccessAsync(email, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Accepted, requested.StatusCode);
        }

        var ownersLink = _mailer.LatestToken(email);

        // Access requests: the mail cap silently suppresses, then the per-IP limit refuses.
        var attackerA = host.Browser();
        attackerA.RemoteAddress = "203.0.113.40";
        var statuses = new List<HttpStatusCode>();
        for (var attempt = 0; attempt < 12; attempt++)
        {
            using var response = await attackerA.RequestAccessAsync(email, cancellationToken);
            statuses.Add(response.StatusCode);
        }

        Assert.Equal([.. Enumerable.Repeat(HttpStatusCode.Accepted, 10), HttpStatusCode.TooManyRequests, HttpStatusCode.TooManyRequests], statuses);
        Assert.Equal(3, _mailer.To(email).Count);

        // Failed passwords from two addresses: each pair is refused after five, and the
        // email's ten failures start the progressive delay.
        var attackerB = host.Browser();
        attackerB.RemoteAddress = "203.0.113.41";
        foreach (var attacker in new[] { attackerA, attackerB })
        {
            for (var attempt = 0; attempt < 5; attempt++)
            {
                using var failed = await PasswordSignInAsync(attacker, email, $"attacker guess {attempt}", cancellationToken);
                Assert.Equal(HttpStatusCode.Unauthorized, failed.StatusCode);
            }

            using var refused = await PasswordSignInAsync(attacker, email, $"attacker guess", cancellationToken);
            Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
        }

        // The owner's already-sent link still signs in.
        using (var consumed = await owner.ConsumeAsync(ownersLink, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, consumed.StatusCode);
        }

        Assert.Equal(userId, await owner.SessionUserAsync(cancellationToken));

        // The owner's correct password from a distinct address signs in after the bounded delay.
        var ownerPassword = host.Browser();
        ownerPassword.RemoteAddress = "198.51.100.41";
        await ownerPassword.FetchAntiforgeryAsync(cancellationToken);
        var stopwatch = Stopwatch.StartNew();
        using (var signedIn = await PasswordSignInAsync(ownerPassword, email, password, cancellationToken))
        {
            stopwatch.Stop();
            Assert.Equal(HttpStatusCode.OK, signedIn.StatusCode);
        }

        Assert.InRange(stopwatch.Elapsed, TimeSpan.FromMilliseconds(250), TimeSpan.FromSeconds(4) + TimeSpan.FromSeconds(3));
        Assert.Equal(userId, await ownerPassword.SessionUserAsync(cancellationToken));
    }

    /// <summary>
    /// Every email-change request counts toward the per-user limit, accepted or
    /// refused, so the "has already been taken" answer cannot be probed past it; beyond
    /// it the answer is <c>429</c> with <c>Retry-After</c>, and nothing is minted or mailed.
    /// </summary>
    [Fact]
    public async Task EmailChangeRequestsAreLimitedPerUserCountingRefusedOnes()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var browser = host.Browser();
        var userId = await browser.SignInAsync(_mailer, "limited.change@example.test", cancellationToken);
        await SeedUserAsync("taken@example.test", null, cancellationToken);
        var neighbour = host.Browser();
        await neighbour.SignInAsync(_mailer, "neighbour@example.test", cancellationToken);
        var mails = _mailer.Messages.Count;

        foreach (var (email, status) in new[]
                 {
                     ("taken@example.test", HttpStatusCode.BadRequest),
                     ("no-at-sign", HttpStatusCode.BadRequest),
                     ("first.new@example.test", HttpStatusCode.Accepted)
                 })
        {
            using var response = await browser.PostJsonAsync(EmailChangesPath, new { email }, cancellationToken);
            Assert.Equal(status, response.StatusCode);
        }

        foreach (var email in new[] { "second.new@example.test", "taken@example.test" })
        {
            using var limited = await browser.PostJsonAsync(EmailChangesPath, new { email }, cancellationToken);
            using var problem = await AssertProblemAsync(limited, HttpStatusCode.TooManyRequests, "urn:grimoire:problem:rate-limited", EmailChangesPath, "post");
            var retryAfter = limited.Headers.RetryAfter?.Delta;
            Assert.NotNull(retryAfter);
            Assert.InRange(retryAfter.Value, TimeSpan.FromMinutes(14), TimeSpan.FromMinutes(15));
        }

        Assert.Equal(mails + 1, _mailer.Messages.Count);
        Assert.Empty(_mailer.To("second.new@example.test"));
        Assert.Equal(1L, await ScalarAsync<long>(
            $"SELECT count(*) FROM {Tokens} WHERE purpose = 'email_change' AND user_id = '{userId}'",
            cancellationToken));
        Assert.Contains(_logs.Entries, static entry => entry.EventId.Id == 1405 && Equals(entry.Properties["route"], "identity_email_change_requests"));

        // The limit is per user.
        using (var other = await neighbour.PostJsonAsync(EmailChangesPath, new { email = "neighbour.new@example.test" }, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Accepted, other.StatusCode);
        }
    }

    /// <summary>
    /// A password replacement and an aged session's reissue race without a deadlock.
    /// The reissue holds its lineage lock and inserts its replacement row, whose
    /// foreign-key check takes <c>FOR KEY SHARE</c> on the user; the replacement holds the
    /// user's <c>FOR NO KEY UPDATE</c> lock and waits for that lineage lock. The two locks
    /// do not conflict, so the reissue commits first and the replacement then revokes it.
    /// </summary>
    [Fact]
    public async Task PasswordReplacementAndAnAgedSessionReissueDoNotDeadlock()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        const string email = "race.reissue@example.test";
        var aged = host.Browser();
        var userId = await aged.SignInAsync(_mailer, email, cancellationToken);
        await ExecuteAsync(
            $"UPDATE {Sessions} SET created_at = created_at - interval '8 days', authenticated_at = authenticated_at - interval '8 days', " +
            "expires_at = expires_at + interval '1 day'",
            cancellationToken);
        var agedLineage = await ScalarAsync<string>($"SELECT lineage_id::text FROM {Sessions}", cancellationToken);
        var replacer = host.Browser();
        await replacer.SignInAsync(_mailer, email, cancellationToken);
        await replacer.FetchAntiforgeryAsync(cancellationToken);

        Task<Guid?> reissue;
        Task<HttpResponseMessage> replacement;
        await using (var holder = await LockHolder.OpenAsync(fixture.TargetAdminConnectionString, cancellationToken))
        {
            // Hold the aged lineage so the reissue waits holding nothing, then let the
            // replacement take the user lock and queue behind it on the same lineage.
            await holder.ExecuteAsync($"SELECT pg_advisory_xact_lock(hashtextextended('{agedLineage}', 0))", cancellationToken);
            reissue = aged.SessionUserAsync(cancellationToken);
            await WaitForLockWaitersAsync(1, cancellationToken);
            replacement = replacer.PostJsonAsync(PasswordPath, new { password = "a password after the race" }, cancellationToken);
            await WaitForLockWaitersAsync(2, cancellationToken);
            await holder.CommitAsync(cancellationToken);
        }

        Assert.Equal(userId, await reissue.WaitAsync(TimeSpan.FromSeconds(30), cancellationToken));
        using (var replaced = await replacement.WaitAsync(TimeSpan.FromSeconds(30), cancellationToken))
        {
            Assert.Equal(HttpStatusCode.NoContent, replaced.StatusCode);
        }

        // The reissue committed first, so its row existed for the revocation to delete.
        Assert.Contains(_logs.Entries, static entry => entry.EventId.Id == 1403);
        Assert.Equal(1L, await ScalarAsync<long>($"SELECT count(*) FROM {Sessions}", cancellationToken));
        Assert.Null(await aged.SessionUserAsync(cancellationToken));
        Assert.Equal(userId, await replacer.SessionUserAsync(cancellationToken));
    }

    /// <summary>
    /// An attacker's replacement that authenticated before the owner's replacement
    /// committed, and queued behind it on the user lock, finds its session revoked once
    /// it gets the lock: <c>401</c>, no session, and the owner's password stands.
    /// </summary>
    [Fact]
    public async Task ReplacementQueuedBehindAnotherReplacementFindsItsSessionRevoked()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        const string email = "race.replace@example.test";
        var attacker = host.Browser();
        var userId = await attacker.SignInAsync(_mailer, email, cancellationToken);
        var owner = host.Browser();
        await owner.SignInAsync(_mailer, email, cancellationToken);
        await attacker.FetchAntiforgeryAsync(cancellationToken);
        await owner.FetchAntiforgeryAsync(cancellationToken);

        Task<HttpResponseMessage> ownerReplacement;
        Task<HttpResponseMessage> attackerReplacement;
        await using (var holder = await LockHolder.OpenAsync(fixture.TargetAdminConnectionString, cancellationToken))
        {
            await holder.ExecuteAsync($"SELECT 1 FROM public.users WHERE id = '{userId}' FOR NO KEY UPDATE", cancellationToken);
            ownerReplacement = owner.PostJsonAsync(PasswordPath, new { password = "the owner's new password" }, cancellationToken);
            await WaitForLockWaitersAsync(1, cancellationToken);
            attackerReplacement = attacker.PostJsonAsync(PasswordPath, new { password = "the attacker's password" }, cancellationToken);
            await WaitForLockWaitersAsync(2, cancellationToken);
            await holder.CommitAsync(cancellationToken);
        }

        using (var replaced = await ownerReplacement.WaitAsync(TimeSpan.FromSeconds(30), cancellationToken))
        {
            Assert.Equal(HttpStatusCode.NoContent, replaced.StatusCode);
        }

        using (var refused = await attackerReplacement.WaitAsync(TimeSpan.FromSeconds(30), cancellationToken))
        {
            await AssertProblemAsync(refused, HttpStatusCode.Unauthorized, "urn:grimoire:problem:unauthenticated", PasswordPath, "post");
            Assert.Null(SetCookies.Find(refused, AccountTestHosts.SessionCookie));
        }

        Assert.Equal(1L, await ScalarAsync<long>($"SELECT count(*) FROM {Sessions}", cancellationToken));
        Assert.Equal(userId, await owner.SessionUserAsync(cancellationToken));
        using (var ownerSignIn = await PasswordSignInAsync(host.Browser(), email, "the owner's new password", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, ownerSignIn.StatusCode);
        }

        using (var attackerSignIn = await PasswordSignInAsync(host.Browser(), email, "the attacker's password", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, attackerSignIn.StatusCode);
        }
    }

    /// <summary>
    /// An email-change confirmation that waited on the user lock while its session was
    /// revoked answers <c>401</c> and changes nothing: the link stays unconsumed and the
    /// email unchanged.
    /// </summary>
    [Fact]
    public async Task EmailChangeConfirmationFindsItsSessionRevokedAfterTheLock()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var browser = host.Browser();
        var userId = await browser.SignInAsync(_mailer, "race.email@example.test", cancellationToken);
        using (var requested = await browser.PostJsonAsync(EmailChangesPath, new { email = "race.next@example.test" }, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Accepted, requested.StatusCode);
        }

        var token = ConfirmEmailToken(_mailer.To("race.next@example.test")[^1]);

        Task<HttpResponseMessage> confirmation;
        await using (var holder = await LockHolder.OpenAsync(fixture.TargetAdminConnectionString, cancellationToken))
        {
            await holder.ExecuteAsync($"SELECT 1 FROM public.users WHERE id = '{userId}' FOR NO KEY UPDATE", cancellationToken);
            confirmation = browser.PostJsonAsync(EmailChangeConsumePath, new { token }, cancellationToken);
            await WaitForLockWaitersAsync(1, cancellationToken);
            // A revocation that commits while the confirmation waits.
            await holder.ExecuteAsync($"DELETE FROM {Sessions} WHERE user_id = '{userId}'", cancellationToken);
            await holder.CommitAsync(cancellationToken);
        }

        using (var refused = await confirmation.WaitAsync(TimeSpan.FromSeconds(30), cancellationToken))
        {
            await AssertProblemAsync(refused, HttpStatusCode.Unauthorized, "urn:grimoire:problem:unauthenticated", EmailChangeConsumePath, "post");
        }

        Assert.Equal("race.email@example.test", await ScalarAsync<string>($"SELECT email::text FROM public.users WHERE id = '{userId}'", cancellationToken));
        Assert.Equal(1L, await ScalarAsync<long>(
            $"SELECT count(*) FROM {Tokens} WHERE purpose = 'email_change' AND consumed_at IS NULL",
            cancellationToken));
        Assert.Contains(_logs.Entries, static entry => entry.EventId.Id == 1410 && Equals(entry.Properties["outcome"], "session_gone"));
    }

    /// <summary>
    /// Two concurrent correct sign-ins against a bcrypt hash both verify it; the first
    /// to take the user lock rehashes it, and the second, finding a different stored
    /// value, verifies again against the new V3 hash instead of failing.
    /// </summary>
    [Fact]
    public async Task ConcurrentCorrectSignInsOnAnUnrehashedBcryptHashBothSucceed()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        const string email = "race.rehash@example.test";
        var userId = await SeedUserAsync(email, PhoenixBcryptVectors.PhoenixCost4, cancellationToken);
        var first = host.Browser();
        var second = host.Browser();
        second.RemoteAddress = "203.0.113.60";
        await first.FetchAntiforgeryAsync(cancellationToken);
        await second.FetchAntiforgeryAsync(cancellationToken);
        _hasher.Reset();

        Task<HttpResponseMessage> firstSignIn;
        Task<HttpResponseMessage> secondSignIn;
        await using (var holder = await LockHolder.OpenAsync(fixture.TargetAdminConnectionString, cancellationToken))
        {
            await holder.ExecuteAsync($"SELECT 1 FROM public.users WHERE id = '{userId}' FOR NO KEY UPDATE", cancellationToken);
            firstSignIn = PasswordSignInAsync(first, email, PhoenixBcryptVectors.Password, cancellationToken);
            secondSignIn = PasswordSignInAsync(second, email, PhoenixBcryptVectors.Password, cancellationToken);
            await WaitForLockWaitersAsync(2, cancellationToken);
            await holder.CommitAsync(cancellationToken);
        }

        foreach (var signIn in new[] { firstSignIn, secondSignIn })
        {
            using var response = await signIn.WaitAsync(TimeSpan.FromSeconds(30), cancellationToken);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        // Only the second sign-in's re-verification touched the V3 hasher.
        Assert.Equal(1, _hasher.RealVerifications);
        Assert.Equal(0, _hasher.DummyVerifications);
        var stored = await ScalarAsync<string>($"SELECT hashed_password FROM public.users WHERE id = '{userId}'", cancellationToken);
        Assert.Equal(0x01, Convert.FromBase64String(stored)[0]);
        Assert.Equal(2L, await ScalarAsync<long>($"SELECT count(*) FROM {Sessions} WHERE user_id = '{userId}'", cancellationToken));
    }

    public void Dispose()
    {
        _logs.Dispose();
    }

    /// <summary>Waits, within a bounded time, until at least <paramref name="count"/> lock requests are waiting.</summary>
    private async Task WaitForLockWaitersAsync(int count, CancellationToken cancellationToken)
    {
        var deadline = Stopwatch.StartNew();
        while (await ScalarAsync<long>("SELECT count(*) FROM pg_locks WHERE NOT granted", cancellationToken) < count)
        {
            if (deadline.Elapsed > TimeSpan.FromSeconds(15))
            {
                throw new TimeoutException($"Fewer than {count} lock waiters after 15 seconds.");
            }

            await Task.Delay(TimeSpan.FromMilliseconds(20), cancellationToken);
        }
    }

    /// <summary>A separate admin connection with an open transaction that holds locks until committed.</summary>
    private sealed class LockHolder : IAsyncDisposable
    {
        private readonly NpgsqlConnection _connection;
        private readonly NpgsqlTransaction _transaction;

        private LockHolder(NpgsqlConnection connection, NpgsqlTransaction transaction)
        {
            _connection = connection;
            _transaction = transaction;
        }

        public static async Task<LockHolder> OpenAsync(string connectionString, CancellationToken cancellationToken)
        {
            var connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync(cancellationToken);
            var transaction = await connection.BeginTransactionAsync(cancellationToken);
            return new LockHolder(connection, transaction);
        }

        public async Task ExecuteAsync(string sql, CancellationToken cancellationToken)
        {
            await using var command = new NpgsqlCommand(sql, _connection, _transaction);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        public Task CommitAsync(CancellationToken cancellationToken) => _transaction.CommitAsync(cancellationToken);

        public async ValueTask DisposeAsync()
        {
            await _transaction.DisposeAsync();
            await _connection.DisposeAsync();
        }
    }

    private static string V3(string password)
    {
        return new PasswordHasher<AccountUser>().HashPassword(new AccountUser(), password);
    }

    private static string ConfirmEmailToken(AccountMessage message)
    {
        var start = message.Text.IndexOf(ConfirmEmailMarker, StringComparison.Ordinal);
        Assert.True(start >= 0, "The message carries no email-change link.");
        start += ConfirmEmailMarker.Length;
        var end = start;
        while (end < message.Text.Length && (char.IsAsciiLetterOrDigit(message.Text[end]) || message.Text[end] is '-' or '_'))
        {
            end++;
        }

        return message.Text[start..end];
    }

    private static async Task<HttpResponseMessage> PasswordSignInAsync(
        AccountBrowser browser,
        string email,
        string password,
        CancellationToken cancellationToken,
        bool remember = false,
        string? returnUrl = null)
    {
        if (browser.AntiforgeryToken is null)
        {
            await browser.FetchAntiforgeryAsync(cancellationToken);
        }

        return await browser.PostJsonAsync(
            PasswordSessionPath,
            new Dictionary<string, object?>
            {
                ["email"] = email,
                ["password"] = password,
                ["remember"] = remember,
                ["returnUrl"] = returnUrl
            },
            cancellationToken);
    }

    /// <summary>A GET, or an unsafe JSON request carrying the browser's antiforgery token and expected user.</summary>
    private static async Task<HttpResponseMessage> SendAsync(
        AccountBrowser browser,
        HttpMethod method,
        string path,
        object? body,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(method, path);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        if (method != HttpMethod.Get)
        {
            if (browser.AntiforgeryToken is { } token)
            {
                request.Headers.Add("X-XSRF-TOKEN", token);
            }

            if (browser.ExpectedUser is { } expected)
            {
                request.Headers.Add("X-Grimoire-Expected-User", expected.ToString("D"));
            }
        }

        return await browser.SendAsync(request, cancellationToken);
    }

    private static async Task<JsonDocument> AssertProblemAsync(
        HttpResponseMessage response,
        HttpStatusCode status,
        string type,
        string documentedPath,
        string method)
    {
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.True(response.StatusCode == status, $"Expected {(int)status}, got {(int)response.StatusCode}: {body}");
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        AssertAccountHeaders(response);
        var problem = JsonDocument.Parse(body);
        Assert.Equal(type, problem.RootElement.GetProperty("type").GetString());
        TargetOpenApiDocument.AssertConformsToResponse(documentedPath, (int)status, "application/problem+json", problem.RootElement, method);
        return problem;
    }

    private static void AssertAccountHeaders(HttpResponseMessage response)
    {
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        Assert.Equal("frame-ancestors 'none'", Assert.Single(response.Headers.GetValues("Content-Security-Policy")));
        Assert.Equal("nosniff", Assert.Single(response.Headers.GetValues("X-Content-Type-Options")));
    }

    /// <summary>Moves every session of the user so its authentication is <paramref name="age"/> old.</summary>
    private Task AgeAuthenticationAsync(Guid userId, TimeSpan age, CancellationToken cancellationToken)
    {
        var seconds = (long)age.TotalSeconds;
        return ExecuteAsync(
            $"UPDATE {Sessions} SET authenticated_at = now() - make_interval(secs => {seconds}) WHERE user_id = '{userId}'",
            cancellationToken);
    }

    private async Task<Guid> SeedUserAsync(
        string email,
        string? hashedPassword,
        CancellationToken cancellationToken,
        string? locale = "en-US")
    {
        var id = Guid.NewGuid();
        var hash = hashedPassword is null ? "NULL" : $"'{hashedPassword}'";
        var preferred = locale is null ? "NULL" : $"'{locale}'";
        await ExecuteAsync(
            "INSERT INTO public.users (id, email, hashed_password, confirmed_at, is_admin, product_tier, preferred_locale, inserted_at, updated_at) " +
            $"VALUES ('{id}', '{email}', {hash}, '2026-01-01 00:00:00', false, 'free', {preferred}, '2026-01-01 00:00:00', '2026-01-01 00:00:00')",
            cancellationToken);
        return id;
    }

    private Task ExecuteAsync(string sql, CancellationToken cancellationToken)
    {
        return fixture.ExecuteTargetAdminAsync(sql, cancellationToken);
    }

    private Task<T> ScalarAsync<T>(string sql, CancellationToken cancellationToken)
    {
        return fixture.ScalarTargetAdminAsync<T>(sql, cancellationToken);
    }

    private async Task<PasswordHost> StartAsync(
        CancellationToken cancellationToken,
        IReadOnlyDictionary<string, string?>? settings = null)
    {
        await fixture.ResetAsync(LegacySchemaVariant.Absent, cancellationToken);
        await fixture.MigrateAsync(cancellationToken);

        var allSettings = new Dictionary<string, string?>
        {
            ["Target:Platform:ReadinessPollInterval"] = "00:00:00.100"
        };
        foreach (var (key, value) in settings ?? new Dictionary<string, string?>())
        {
            allSettings[key] = value;
        }

        var factory = new TargetWebApplicationFactory(
            fixture.TargetWebConnectionString,
            allSettings,
            builder =>
            {
                builder.UseEnvironment(Environments.Development);
                builder.ConfigureLogging(logging => logging.AddProvider(_logs));
                builder.ConfigureTestServices(services =>
                {
                    services.AddSingleton<IAccountMailer>(_mailer);
                    services.AddSingleton<IPasswordHasher<AccountUser>>(_hasher);
                    AccountTestHosts.UseTestRemoteAddress(services);
                });
            });
        var client = factory.CreateRawClient();
        await AccountTestHosts.WaitUntilReadyAsync(client, cancellationToken);
        return new PasswordHost(factory, client);
    }

    private sealed class PasswordHost(TargetWebApplicationFactory factory, HttpClient client) : IAsyncDisposable
    {
        public AccountBrowser Browser()
        {
            return new AccountBrowser(client);
        }

        public AccountBrowser Browser(string sessionCookie)
        {
            var browser = new AccountBrowser(client);
            browser.Cookies[AccountTestHosts.SessionCookie] = sessionCookie;
            return browser;
        }

        public async ValueTask DisposeAsync()
        {
            client.Dispose();
            await factory.DisposeAsync();
        }
    }
}
