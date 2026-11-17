using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Grimoire.Server.Features.Accounts.Internal;
using Grimoire.Server.Features.Accounts.Internal.Mail;
using Grimoire.Server.Features.Accounts.Internal.Sessions;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.TargetDatabase;
using Grimoire.Server.IntegrationTests.Diagnostics;
using Grimoire.Server.IntegrationTests.OpenApi;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Net.Http.Headers;
using Npgsql;

namespace Grimoire.Server.IntegrationTests.Accounts;

/// <summary>
/// Browser sessions, magic-link access, and abuse controls through the real composition
/// root against PostgreSQL 16: the design's session, one-time-token, antiforgery,
/// open-redirect, rate-limit, and redaction rows.
/// </summary>
[Collection(PersistencePostgreSqlTestGroup.Name)]
public sealed class AccountSessionPostgreSqlTests(PostgreSqlFixture fixture) : IDisposable
{
    private const string Sessions = "grimoire_identity.browser_sessions";
    private const string Tokens = "grimoire_identity.one_time_tokens";
    private const string SessionPath = "/app-api/account/session";
    private const string AccessPath = "/app-api/account/access-requests";
    private const string ConsumePath = "/app-api/account/magic-links/consume";

    private readonly CapturingAccountMailer _mailer = new();
    private readonly TestLogCollectorProvider _logs = new();

    /// <summary>
    /// Over HTTPS the session cookie gains <c>Secure</c> and keeps the rest of the
    /// baseline; plain-HTTP localhost keeps it off, as the baseline test shows.
    /// </summary>
    [Fact]
    public async Task TheSessionCookieIsSecureWhenServedOverHttps()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        using var https = host.Factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false,
            HandleCookies = false
        });
        var browser = new AccountBrowser(https);
        await browser.FetchAntiforgeryAsync(cancellationToken);
        using (var access = await browser.RequestAccessAsync("secure.reader@example.test", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Accepted, access.StatusCode);
        }

        using var consumed = await browser.ConsumeAsync(_mailer.LatestToken("secure.reader@example.test"), cancellationToken);
        var body = await consumed.Content.ReadAsStringAsync(cancellationToken);
        Assert.True(consumed.StatusCode == HttpStatusCode.OK, $"consume returned {(int)consumed.StatusCode}: {body}");

        var cookie = SetCookies.Find(consumed, AccountTestHosts.SessionCookie);
        Assert.NotNull(cookie);
        Assert.True(cookie.Secure);
        Assert.True(cookie.HttpOnly);
        Assert.Equal(Microsoft.Net.Http.Headers.SameSiteMode.Lax, cookie.SameSite);
        Assert.Equal("/", cookie.Path.ToString());
        Assert.True(cookie.Domain.Length == 0);
        SetCookies.AssertNotRawKey(cookie.Value.ToString());

        // The cookie authenticates the browser over the same origin.
        using var signIn = JsonDocument.Parse(body);
        Assert.Equal(signIn.RootElement.GetProperty("userId").GetGuid(), await browser.SessionUserAsync(cancellationToken));
    }

    [Fact]
    public async Task NewAccountConfirmationIssuesADigestOnlySessionWithTheBaselineCookie()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var browser = host.Browser();
        browser.AcceptLanguage = "fr-FR, en-GB;q=0.8, en-US;q=0.5";
        await browser.FetchAntiforgeryAsync(cancellationToken);

        using (var access = await browser.RequestAccessAsync("  New.Reader@Example.TEST ", cancellationToken, returnUrl: "/cards?page=2"))
        {
            Assert.Equal(HttpStatusCode.Accepted, access.StatusCode);
            Assert.Empty(await access.Content.ReadAsByteArrayAsync(cancellationToken));
            AssertAccountHeaders(access);
        }

        var message = Assert.Single(_mailer.Messages);
        Assert.Equal("new.reader@example.test", message.To);
        Assert.Equal("Confirm your Grimoire account", message.Subject);
        var token = CapturingAccountMailer.TokenOf(message);
        Assert.Equal(43, token.Length);
        Assert.Contains($"http://localhost:4100/users/log-in/{token}", message.Text, StringComparison.Ordinal);

        // Only the digest is stored, bound to the purpose and the current email.
        var digest = Convert.ToHexStringLower(SHA256.HashData(WebEncoders.Base64UrlDecode(token)));
        Assert.Equal(1L, await ScalarAsync<long>(
            $"SELECT count(*) FROM {Tokens} WHERE encode(token_digest, 'hex') = '{digest}' AND purpose = 'magic_link' " +
            "AND bound_email = 'new.reader@example.test' AND consumed_at IS NULL " +
            "AND expires_at BETWEEN created_at + interval '14 minutes 59 seconds' AND created_at + interval '15 minutes 1 second'",
            cancellationToken));
        Assert.Equal(0L, await ScalarAsync<long>(
            $"SELECT count(*) FROM {Tokens} WHERE payload::text LIKE '%{token}%' OR encode(token_digest, 'escape') LIKE '%{token}%'",
            cancellationToken));
        Assert.Equal("/cards?page=2", await ScalarAsync<string>($"SELECT payload->>'returnUrl' FROM {Tokens}", cancellationToken));

        using var consumed = await browser.ConsumeAsync(token, cancellationToken);
        var body = await consumed.Content.ReadAsStringAsync(cancellationToken);
        Assert.Equal(HttpStatusCode.OK, consumed.StatusCode);
        AssertAccountHeaders(consumed);
        using var signIn = JsonDocument.Parse(body);
        TargetOpenApiDocument.AssertConformsToResponse(ConsumePath, 200, "application/json", signIn.RootElement, "post");
        var userId = signIn.RootElement.GetProperty("userId").GetGuid();
        Assert.Equal("/cards?page=2", signIn.RootElement.GetProperty("next").GetString());

        var cookie = SetCookies.Find(consumed, AccountTestHosts.SessionCookie);
        Assert.NotNull(cookie);
        SetCookies.AssertProtectedSessionCookie(cookie, remembered: false);
        SetCookies.AssertNotRawKey(cookie.Value.ToString());

        // One digest-only row: 32-byte digest, method, own 14-day expiry, not remembered.
        Assert.Equal(1L, await ScalarAsync<long>(
            $"SELECT count(*) FROM {Sessions} WHERE user_id = '{userId}' AND octet_length(key_digest) = 32 " +
            "AND authentication_method = 'magic_link' AND remember = false AND reissued_at IS NULL " +
            "AND expires_at = created_at + interval '14 days' AND authenticated_at = created_at",
            cancellationToken));
        Assert.Equal(0L, await ScalarAsync<long>(
            $"SELECT count(*) FROM {Sessions} WHERE encode(key_digest, 'base64') LIKE '%{cookie.Value}%'",
            cancellationToken));

        // Confirmation, sign-in side effects, and single use.
        Assert.Equal(1L, await ScalarAsync<long>(
            $"SELECT count(*) FROM public.users WHERE id = '{userId}' AND confirmed_at IS NOT NULL " +
            "AND last_login_at IS NOT NULL AND preferred_locale = 'en-GB' AND hashed_password IS NULL",
            cancellationToken));
        Assert.Equal(0L, await ScalarAsync<long>($"SELECT count(*) FROM {Tokens}", cancellationToken));

        using var status = await browser.SessionAsync(cancellationToken);
        Assert.True(status.RootElement.GetProperty("authenticated").GetBoolean());
        Assert.Equal(userId, status.RootElement.GetProperty("userId").GetGuid());
        Assert.Equal("new.reader@example.test", status.RootElement.GetProperty("email").GetString());
    }

    [Fact]
    public async Task RememberedSignInSetsAFourteenDayCookieAndConfirmedUsersGetTheSignInMail()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var browser = host.Browser();
        await browser.SignInAsync(_mailer, "remember@example.test", cancellationToken);
        var second = host.Browser();
        await second.FetchAntiforgeryAsync(cancellationToken);
        using (var access = await second.RequestAccessAsync("remember@example.test", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Accepted, access.StatusCode);
        }

        var message = _mailer.To("remember@example.test")[^1];
        Assert.Equal("Your Grimoire sign-in link", message.Subject);

        using var consumed = await second.ConsumeAsync(CapturingAccountMailer.TokenOf(message), cancellationToken, remember: true);

        Assert.Equal(HttpStatusCode.OK, consumed.StatusCode);
        SetCookies.AssertProtectedSessionCookie(SetCookies.Find(consumed, AccountTestHosts.SessionCookie)!, remembered: true);
        Assert.Equal(1L, await ScalarAsync<long>($"SELECT count(*) FROM {Sessions} WHERE remember", cancellationToken));
        Assert.Equal(2L, await ScalarAsync<long>($"SELECT count(*) FROM {Sessions}", cancellationToken));

        // No Accept-Language header seeds the en-US fallback.
        Assert.Equal("en-US", await ScalarAsync<string>("SELECT preferred_locale FROM public.users", cancellationToken));
    }

    [Theory]
    [InlineData("replayed")]
    [InlineData("expired")]
    [InlineData("email-changed")]
    [InlineData("malformed")]
    [InlineData("unknown")]
    [InlineData("empty")]
    [InlineData("other-purpose")]
    public async Task UnusableLinkIsTheUniformInvalidLinkProblem(string variant)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var browser = host.Browser();
        await browser.FetchAntiforgeryAsync(cancellationToken);
        using (var access = await browser.RequestAccessAsync("links@example.test", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Accepted, access.StatusCode);
        }

        var token = _mailer.LatestToken("links@example.test");
        switch (variant)
        {
            case "replayed":
                var first = host.Browser();
                using (var used = await first.ConsumeAsync(token, cancellationToken))
                {
                    Assert.Equal(HttpStatusCode.OK, used.StatusCode);
                }

                break;
            case "expired":
                await ExecuteAsync($"UPDATE {Tokens} SET expires_at = now() - interval '1 hour'", cancellationToken);
                break;
            case "email-changed":
                await ExecuteAsync("UPDATE public.users SET email = 'changed@example.test'", cancellationToken);
                break;
            case "malformed":
                token = token[..20] + "!" + token[21..];
                break;
            case "unknown":
                token = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
                break;
            case "empty":
                token = string.Empty;
                break;
            default:
                await ExecuteAsync($"UPDATE {Tokens} SET purpose = 'email_change'", cancellationToken);
                break;
        }

        var sessionsBefore = await ScalarAsync<long>($"SELECT count(*) FROM {Sessions}", cancellationToken);
        using var response = await browser.ConsumeAsync(token, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        AssertAccountHeaders(response);
        using var problem = JsonDocument.Parse(body);
        Assert.Equal("urn:grimoire:problem:invalid-link", problem.RootElement.GetProperty("type").GetString());
        Assert.Equal("This link is invalid or it has expired.", problem.RootElement.GetProperty("title").GetString());
        Assert.Null(SetCookies.Find(response, AccountTestHosts.SessionCookie));
        Assert.Equal(sessionsBefore, await ScalarAsync<long>($"SELECT count(*) FROM {Sessions}", cancellationToken));
        Assert.DoesNotContain("links@example.test", body, StringComparison.OrdinalIgnoreCase);
        TargetOpenApiDocument.AssertConformsToResponse(ConsumePath, 400, "application/problem+json", problem.RootElement, "post");
    }

    [Fact]
    public async Task UnconfirmedUserWithAPasswordIsRefusedWithoutConsumingTheLink()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var browser = host.Browser();
        await browser.FetchAntiforgeryAsync(cancellationToken);
        using (var access = await browser.RequestAccessAsync("mixed@example.test", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Accepted, access.StatusCode);
        }

        await ExecuteAsync(
            "UPDATE public.users SET hashed_password = '$2b$12$abcdefghijklmnopqrstuuXjM9w8T2b0aT3H0w8q0v8d6pJr1d3yC' WHERE email = 'mixed@example.test'",
            cancellationToken);

        using var response = await browser.ConsumeAsync(_mailer.LatestToken("mixed@example.test"), cancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(1L, await ScalarAsync<long>($"SELECT count(*) FROM {Tokens} WHERE consumed_at IS NULL", cancellationToken));
        Assert.Equal(0L, await ScalarAsync<long>($"SELECT count(*) FROM {Sessions}", cancellationToken));
        Assert.Equal(1L, await ScalarAsync<long>("SELECT count(*) FROM public.users WHERE confirmed_at IS NULL", cancellationToken));
    }

    [Fact]
    public async Task ConfirmingANewAccountRevokesItsOtherSessionsAndLinks()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var browser = host.Browser();
        await browser.FetchAntiforgeryAsync(cancellationToken);
        for (var attempt = 0; attempt < 2; attempt++)
        {
            using var access = await browser.RequestAccessAsync("confirm@example.test", cancellationToken);
            Assert.Equal(HttpStatusCode.Accepted, access.StatusCode);
        }

        var userId = await ScalarAsync<Guid>("SELECT id FROM public.users WHERE email = 'confirm@example.test'", cancellationToken);
        await ExecuteAsync(
            $"INSERT INTO {Sessions} (id, lineage_id, key_digest, user_id, created_at, authenticated_at, authentication_method, expires_at, remember) " +
            $"VALUES ('60000000-0000-0000-0000-000000000006', '60000000-0000-0000-0000-000000000006', sha256('stale'::bytea), '{userId}', now(), now(), 'magic_link', now() + interval '14 days', false)",
            cancellationToken);
        var earlierToken = CapturingAccountMailer.TokenOf(_mailer.To("confirm@example.test")[0]);

        using (var consumed = await browser.ConsumeAsync(_mailer.LatestToken("confirm@example.test"), cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, consumed.StatusCode);
        }

        Assert.Equal(1L, await ScalarAsync<long>($"SELECT count(*) FROM {Sessions}", cancellationToken));
        Assert.Equal(0L, await ScalarAsync<long>($"SELECT count(*) FROM {Sessions} WHERE key_digest = sha256('stale'::bytea)", cancellationToken));
        Assert.Equal(0L, await ScalarAsync<long>($"SELECT count(*) FROM {Tokens}", cancellationToken));

        var other = host.Browser();
        using var revoked = await other.ConsumeAsync(earlierToken, cancellationToken);
        Assert.Equal(HttpStatusCode.BadRequest, revoked.StatusCode);
    }

    [Fact]
    public async Task AccessAnswersKnownAndUnknownEmailsTheSameAndValidatesTheField()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var known = host.Browser();
        await known.SignInAsync(_mailer, "known@example.test", cancellationToken);

        var anonymous = host.Browser();
        await anonymous.FetchAntiforgeryAsync(cancellationToken);
        using var knownResponse = await anonymous.RequestAccessAsync("known@example.test", cancellationToken);
        using var unknownResponse = await anonymous.RequestAccessAsync("unknown@example.test", cancellationToken);

        Assert.Equal(HttpStatusCode.Accepted, knownResponse.StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, unknownResponse.StatusCode);
        Assert.Equal(
            await knownResponse.Content.ReadAsStringAsync(cancellationToken),
            await unknownResponse.Content.ReadAsStringAsync(cancellationToken));
        Assert.Equal(
            knownResponse.Headers.Select(static header => header.Key).Order(StringComparer.Ordinal),
            unknownResponse.Headers.Select(static header => header.Key).Order(StringComparer.Ordinal));
        Assert.Null(SetCookies.Find(unknownResponse, AccountTestHosts.SessionCookie));

        foreach (var (email, error) in new[]
                 {
                     ("", "can't be blank"),
                     ("   ", "can't be blank"),
                     ("no-at-sign", "must have the @ sign and no spaces"),
                     ("two words@example.test", "must have the @ sign and no spaces"),
                     ("a,b@example.test", "must have the @ sign and no spaces"),
                     (new string('a', 148) + "@example.test", "should be at most 160 character(s)")
                 })
        {
            using var invalid = await anonymous.RequestAccessAsync(email, cancellationToken);
            using var problem = JsonDocument.Parse(await invalid.Content.ReadAsStringAsync(cancellationToken));
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
            Assert.Equal("urn:grimoire:problem:validation", problem.RootElement.GetProperty("type").GetString());
            Assert.Equal(error, problem.RootElement.GetProperty("errors").GetProperty("email")[0].GetString());
            TargetOpenApiDocument.AssertConformsToResponse(AccessPath, 400, "application/problem+json", problem.RootElement, "post");
        }

        // 160 characters is accepted.
        using (var atLimit = await anonymous.RequestAccessAsync(new string('a', 147) + "@example.test", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Accepted, atLimit.StatusCode);
        }

        Assert.Equal(0L, await ScalarAsync<long>(
            "SELECT count(*) FROM public.users WHERE length(email) > 160 OR email LIKE '% %'",
            cancellationToken));
    }

    [Fact]
    public async Task PerEmailMailCapIsSilentAndKeepsEarlierLinksValid()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var browser = host.Browser();
        await browser.FetchAntiforgeryAsync(cancellationToken);

        for (var attempt = 0; attempt < 5; attempt++)
        {
            using var access = await browser.RequestAccessAsync(attempt % 2 == 0 ? "capped@example.test" : "CAPPED@example.test ", cancellationToken);
            Assert.Equal(HttpStatusCode.Accepted, access.StatusCode);
        }

        var messages = _mailer.To("capped@example.test");
        Assert.Equal(3, messages.Count);
        Assert.Equal(3L, await ScalarAsync<long>($"SELECT count(*) FROM {Tokens}", cancellationToken));
        Assert.Contains(_logs.Entries, static entry =>
            entry.EventId.Id == 1400 && Equals(entry.Properties["outcome"], "suppressed"));

        using var earliest = await host.Browser().ConsumeAsync(CapturingAccountMailer.TokenOf(messages[0]), cancellationToken);
        Assert.Equal(HttpStatusCode.OK, earliest.StatusCode);
    }

    [Fact]
    public async Task SameUserReauthenticationRotatesTheKeyAndKeepsARememberedDevice()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var browser = host.Browser();
        var userId = await browser.SignInAsync(_mailer, "rotate@example.test", cancellationToken, remember: true);
        var firstCookie = browser.SessionCookie!;
        var firstLogin = await ScalarAsync<DateTime>($"SELECT last_login_at FROM public.users WHERE id = '{userId}'", cancellationToken);
        await ExecuteAsync($"UPDATE public.users SET last_login_at = last_login_at - interval '1 day' WHERE id = '{userId}'", cancellationToken);

        using (var access = await browser.RequestAccessAsync("rotate@example.test", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Accepted, access.StatusCode);
        }

        // The reauthentication page offers no remember choice; the device stays remembered.
        using (var consumed = await browser.ConsumeAsync(_mailer.LatestToken("rotate@example.test"), cancellationToken, remember: false))
        {
            Assert.Equal(HttpStatusCode.OK, consumed.StatusCode);
            SetCookies.AssertProtectedSessionCookie(SetCookies.Find(consumed, AccountTestHosts.SessionCookie)!, remembered: true);
        }

        Assert.NotEqual(firstCookie, browser.SessionCookie);
        Assert.Equal(1L, await ScalarAsync<long>($"SELECT count(*) FROM {Sessions} WHERE user_id = '{userId}' AND remember", cancellationToken));
        Assert.Equal(1L, await ScalarAsync<long>($"SELECT count(*) FROM {Sessions}", cancellationToken));
        Assert.True(await ScalarAsync<DateTime>($"SELECT last_login_at FROM public.users WHERE id = '{userId}'", cancellationToken) >= firstLogin.AddSeconds(-1));

        var replay = host.Browser();
        replay.Cookies[AccountTestHosts.SessionCookie] = firstCookie;
        Assert.Null(await replay.SessionUserAsync(cancellationToken));
        Assert.Equal(userId, await browser.SessionUserAsync(cancellationToken));
    }

    [Fact]
    public async Task PrincipalSwitchClearsThePriorSession()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var other = host.Browser();
        await other.FetchAntiforgeryAsync(cancellationToken);
        using (var access = await other.RequestAccessAsync("second@example.test", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Accepted, access.StatusCode);
        }

        var secondToken = _mailer.LatestToken("second@example.test");
        var browser = host.Browser();
        var first = await browser.SignInAsync(_mailer, "first@example.test", cancellationToken);
        var firstCookie = browser.SessionCookie!;

        // The magic-link page fetched its token while signed in as the first user.
        using (var switched = await browser.ConsumeAsync(secondToken, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, switched.StatusCode);
        }

        var second = await browser.SessionUserAsync(cancellationToken);
        Assert.NotNull(second);
        Assert.NotEqual(first, second);
        Assert.Equal(0L, await ScalarAsync<long>($"SELECT count(*) FROM {Sessions} WHERE user_id = '{first}'", cancellationToken));
        var replay = host.Browser();
        replay.Cookies[AccountTestHosts.SessionCookie] = firstCookie;
        Assert.Null(await replay.SessionUserAsync(cancellationToken));
    }

    [Fact]
    public async Task LogoutDeletesOnlyThePresentedSession()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var laptop = host.Browser();
        var phone = host.Browser();
        var userId = await laptop.SignInAsync(_mailer, "logout@example.test", cancellationToken);
        await phone.SignInAsync(_mailer, "logout@example.test", cancellationToken);
        var laptopCookie = laptop.SessionCookie!;
        await ExecuteAsync($"UPDATE public.users SET preferred_locale = 'en-GB' WHERE id = '{userId}'", cancellationToken);

        using (var logout = await laptop.DeleteSessionAsync(cancellationToken))
        {
            Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
            AssertAccountHeaders(logout);
            var cleared = SetCookies.Find(logout, AccountTestHosts.SessionCookie);
            Assert.NotNull(cleared);
            Assert.True(cleared.Expires < DateTimeOffset.UtcNow);
            Assert.Equal("/", cleared.Path.ToString());
        }

        Assert.Null(await laptop.SessionUserAsync(cancellationToken));
        Assert.Equal(userId, await phone.SessionUserAsync(cancellationToken));
        Assert.Equal(1L, await ScalarAsync<long>($"SELECT count(*) FROM {Sessions}", cancellationToken));
        Assert.Equal("en-GB", await ScalarAsync<string>($"SELECT preferred_locale FROM public.users WHERE id = '{userId}'", cancellationToken));

        var replay = host.Browser();
        replay.Cookies[AccountTestHosts.SessionCookie] = laptopCookie;
        Assert.Null(await replay.SessionUserAsync(cancellationToken));
    }

    [Theory]
    [InlineData("expired")]
    [InlineData("revoked")]
    [InlineData("user-deleted")]
    [InlineData("tampered")]
    public async Task UnusableSessionIsAnonymous(string variant)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var browser = host.Browser();
        var userId = await browser.SignInAsync(_mailer, "unusable@example.test", cancellationToken);
        switch (variant)
        {
            case "expired":
                await ExecuteAsync($"UPDATE {Sessions} SET expires_at = now() - interval '1 hour'", cancellationToken);
                break;
            case "revoked":
                await ExecuteAsync($"DELETE FROM {Sessions} WHERE user_id = '{userId}'", cancellationToken);
                break;
            case "user-deleted":
                await ExecuteAsync($"DELETE FROM public.users WHERE id = '{userId}'", cancellationToken);
                break;
            default:
                var value = browser.SessionCookie!;
                browser.Cookies[AccountTestHosts.SessionCookie] = value[..10] + (value[10] == 'A' ? 'B' : 'A') + value[11..];
                break;
        }

        Assert.Null(await browser.SessionUserAsync(cancellationToken));
        using var request = new HttpRequestMessage(HttpMethod.Get, "/app-api/bootstrap/catalog/cards");
        using var catalog = await browser.SendAsync(request, cancellationToken);
        Assert.Equal(HttpStatusCode.Unauthorized, catalog.StatusCode);
    }

    /// <summary>
    /// A row at least seven days old is reissued once, by the one request that wins the
    /// conditional update; the replacement keeps the authentication time and gets its
    /// own 14-day expiry, and the prior row stays valid until its own expiry.
    /// </summary>
    [Fact]
    public async Task SevenDayReissueHasExactlyOneWinnerUnderConcurrency()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var browser = host.Browser();
        var userId = await browser.SignInAsync(_mailer, "reissue@example.test", cancellationToken);
        var priorCookie = browser.SessionCookie!;
        await ExecuteAsync(
            $"UPDATE {Sessions} SET created_at = created_at - interval '8 days', authenticated_at = authenticated_at - interval '8 days', expires_at = expires_at - interval '8 days'",
            cancellationToken);
        var authenticatedAt = await ScalarAsync<DateTime>($"SELECT authenticated_at FROM {Sessions}", cancellationToken);

        var responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(async _ =>
        {
            var concurrent = host.Browser();
            concurrent.Cookies[AccountTestHosts.SessionCookie] = priorCookie;
            using var request = new HttpRequestMessage(HttpMethod.Get, SessionPath);
            var response = await concurrent.SendAsync(request, cancellationToken);
            return (Response: response, Cookie: concurrent.SessionCookie);
        }));

        try
        {
            Assert.All(responses, static result => Assert.Equal(HttpStatusCode.OK, result.Response.StatusCode));
            var reissued = responses.Where(static result => SetCookies.Find(result.Response, AccountTestHosts.SessionCookie) is not null).ToArray();
            var winner = Assert.Single(reissued);
            Assert.NotEqual(priorCookie, winner.Cookie);

            Assert.Equal(2L, await ScalarAsync<long>($"SELECT count(*) FROM {Sessions} WHERE user_id = '{userId}'", cancellationToken));
            Assert.Equal(1L, await ScalarAsync<long>($"SELECT count(*) FROM {Sessions} WHERE reissued_at IS NOT NULL", cancellationToken));
            Assert.Equal(1L, await ScalarAsync<long>(
                $"SELECT count(*) FROM {Sessions} WHERE reissued_at IS NULL AND created_at > now() - interval '1 minute' " +
                "AND expires_at = created_at + interval '14 days' AND authentication_method = 'magic_link'",
                cancellationToken));
            Assert.Equal(authenticatedAt, await ScalarAsync<DateTime>(
                $"SELECT authenticated_at FROM {Sessions} WHERE reissued_at IS NULL",
                cancellationToken));

            // The prior row stays valid and is never reissued twice.
            var prior = host.Browser();
            prior.Cookies[AccountTestHosts.SessionCookie] = priorCookie;
            using (var request = new HttpRequestMessage(HttpMethod.Get, SessionPath))
            using (var again = await prior.SendAsync(request, cancellationToken))
            {
                Assert.Equal(HttpStatusCode.OK, again.StatusCode);
                Assert.Null(SetCookies.Find(again, AccountTestHosts.SessionCookie));
            }

            Assert.Equal(userId, await prior.SessionUserAsync(cancellationToken));
            var replacement = host.Browser();
            replacement.Cookies[AccountTestHosts.SessionCookie] = winner.Cookie!;
            Assert.Equal(userId, await replacement.SessionUserAsync(cancellationToken));

            // The recency window follows the original authentication, not the reissue.
            using var status = await replacement.SessionAsync(cancellationToken);
            var recency = status.RootElement.GetProperty("recentAuthenticationExpiresAt").GetDateTimeOffset();
            Assert.True(recency < DateTimeOffset.UtcNow);
        }
        finally
        {
            foreach (var result in responses)
            {
                result.Response.Dispose();
            }
        }
    }

    /// <summary>
    /// The seven-day reissue refreshes a remembered device: the replacement cookie is
    /// persistent with the replacement row's own 14-day expiry. Without remember the
    /// replacement stays a browser-session cookie. The prior cookie stays valid.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SevenDayReissueRefreshesARememberedCookieAndKeepsASessionCookieOtherwise(bool remember)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var browser = host.Browser();
        var userId = await browser.SignInAsync(_mailer, "reissue-cookie@example.test", cancellationToken, remember: remember);
        var priorCookie = browser.SessionCookie!;
        await AgeSessionsAsync(cancellationToken);

        SetCookieHeaderValue cookie;
        using (var request = new HttpRequestMessage(HttpMethod.Get, SessionPath))
        using (var response = await browser.SendAsync(request, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Single(SessionCookiesWritten(response));
            cookie = SetCookies.Find(response, AccountTestHosts.SessionCookie)!;
        }

        Assert.NotEqual(priorCookie, cookie.Value.ToString());
        SetCookies.AssertProtectedSessionCookie(cookie, remembered: remember);
        SetCookies.AssertNotRawKey(cookie.Value.ToString());

        // Both rows of the lineage carry the same remember choice.
        var flag = remember ? "true" : "false";
        Assert.Equal(1L, await ScalarAsync<long>(
            $"SELECT count(*) FROM {Sessions} WHERE reissued_at IS NOT NULL AND remember = {flag}",
            cancellationToken));
        Assert.Equal(1L, await ScalarAsync<long>(
            $"SELECT count(*) FROM {Sessions} WHERE reissued_at IS NULL AND remember = {flag} " +
            "AND created_at > now() - interval '1 minute' AND expires_at = created_at + interval '14 days'",
            cancellationToken));

        if (remember)
        {
            // The persistent cookie expires with the replacement row, not the prior one.
            var replacementExpiry = DateTimeOffset.FromUnixTimeMilliseconds((long)await ScalarAsync<decimal>(
                $"SELECT extract(epoch FROM expires_at) * 1000 FROM {Sessions} WHERE reissued_at IS NULL",
                cancellationToken));
            Assert.InRange(
                (cookie.Expires!.Value - replacementExpiry).Duration(),
                TimeSpan.Zero,
                TimeSpan.FromSeconds(2));
        }

        Assert.Equal(userId, await browser.SessionUserAsync(cancellationToken));
        Assert.Equal(userId, await host.Browser(priorCookie).SessionUserAsync(cancellationToken));
    }

    /// <summary>
    /// A validly issued <c>grimoire_session</c> cookie presented while the platform
    /// database is reachable but its identity migrations are pending: the request is
    /// anonymous, nothing is written (the session is aged, so an authenticating handler
    /// would reissue it), and no response is a <c>500</c>. Once the migration is back the
    /// gate opens without a restart and the same cookie authenticates, so it was valid.
    /// </summary>
    [Fact]
    public async Task ValidSessionCookieIsAnonymousAndWritesNothingWhileMigrationsArePending()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        Guid userId;
        string sessionCookie;
        await using (var issuing = await StartAsync(cancellationToken))
        {
            var signedIn = issuing.Browser();
            userId = await signedIn.SignInAsync(_mailer, "pending-gate@example.test", cancellationToken, remember: true);
            sessionCookie = signedIn.SessionCookie!;
            Assert.Equal(userId, await signedIn.SessionUserAsync(cancellationToken));
        }

        await AgeSessionsAsync(cancellationToken);
        const string History = "grimoire_identity.\"__ef_migrations_history\"";
        var latest = await ScalarAsync<string>(
            $"SELECT \"MigrationId\" FROM {History} ORDER BY \"MigrationId\" DESC LIMIT 1",
            cancellationToken);
        var productVersion = await ScalarAsync<string>(
            $"SELECT \"ProductVersion\" FROM {History} WHERE \"MigrationId\" = '{latest}'",
            cancellationToken);
        await ExecuteAsync($"DELETE FROM {History} WHERE \"MigrationId\" = '{latest}'", cancellationToken);
        var sessionRows = await ScalarAsync<long>($"SELECT count(*) FROM {Sessions}", cancellationToken);
        var keyRows = await ScalarAsync<long>("SELECT count(*) FROM grimoire_platform.data_protection_keys", cancellationToken);
        var before = await fixture.DumpTargetAsync(cancellationToken);

        await using var factory = new TargetWebApplicationFactory(
            fixture.TargetWebConnectionString,
            new Dictionary<string, string?> { ["Target:Platform:ReadinessPollInterval"] = "00:00:00.100" },
            builder =>
            {
                builder.UseEnvironment(Environments.Development);
                builder.ConfigureLogging(logging => logging.AddProvider(_logs));
                builder.ConfigureTestServices(services => services.AddSingleton<IAccountMailer>(_mailer));
            });
        using var client = factory.CreateRawClient();
        Assert.Equal(
            AccountsReadinessCheck.IdentityMigrationsPendingReason,
            factory.Services.GetRequiredService<TargetReadinessMonitor>().Current.Reason);
        Assert.False(factory.Services.GetRequiredService<ITargetReadinessGate>().IsOpen);

        var browser = new AccountBrowser(client);
        browser.Cookies[AccountTestHosts.SessionCookie] = sessionCookie;
        // The session, API, and catalog paths are gated; the shell is served. None
        // authenticates, sets a cookie, or fails.
        foreach (var (path, allowed) in new (string Path, HttpStatusCode[] Allowed)[]
                 {
                     (SessionPath, [HttpStatusCode.ServiceUnavailable]),
                     ("/api/v1/me", [HttpStatusCode.ServiceUnavailable]),
                     ("/app-api/bootstrap/catalog/cards", [HttpStatusCode.ServiceUnavailable]),
                     ("/", [])
                 })
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, path);
            using var response = await browser.SendAsync(request, cancellationToken);
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            Assert.True((int)response.StatusCode < 500 || response.StatusCode == HttpStatusCode.ServiceUnavailable,
                $"{path} returned {(int)response.StatusCode}");
            if (allowed.Length > 0)
            {
                Assert.Contains(response.StatusCode, allowed);
            }

            Assert.Null(SetCookies.Find(response, AccountTestHosts.SessionCookie));
            Assert.DoesNotContain(userId.ToString(), body, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("pending-gate@example.test", body, StringComparison.OrdinalIgnoreCase);
        }

        Assert.Equal(sessionCookie, browser.SessionCookie);
        Assert.Equal(before, await fixture.DumpTargetAsync(cancellationToken));
        Assert.Equal(sessionRows, await ScalarAsync<long>($"SELECT count(*) FROM {Sessions}", cancellationToken));
        Assert.Equal(keyRows, await ScalarAsync<long>("SELECT count(*) FROM grimoire_platform.data_protection_keys", cancellationToken));

        // The migration is back: the gate opens without a restart and the cookie authenticates.
        await ExecuteAsync(
            $"INSERT INTO {History} (\"MigrationId\", \"ProductVersion\") VALUES ('{latest}', '{productVersion}')",
            cancellationToken);
        await AccountTestHosts.WaitUntilReadyAsync(client, cancellationToken);
        Assert.Equal(userId, await browser.SessionUserAsync(cancellationToken));
    }

    /// <summary>
    /// An aged session presented to the consume endpoint is reissued during that same
    /// request; the sign-in then deletes the whole lineage, so neither the old cookie
    /// nor the replacement the handler just wrote authenticates afterwards.
    /// </summary>
    [Fact]
    public async Task AgedSessionReauthenticationRevokesTheWholeLineage()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var browser = host.Browser();
        var userId = await browser.SignInAsync(_mailer, "lineage@example.test", cancellationToken, remember: true);
        using (var access = await browser.RequestAccessAsync("lineage@example.test", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Accepted, access.StatusCode);
        }

        // Aged only now, so the consume request itself is the one that reissues.
        var priorCookie = browser.SessionCookie!;
        await AgeSessionsAsync(cancellationToken);

        string[] written;
        using (var consumed = await browser.ConsumeAsync(_mailer.LatestToken("lineage@example.test"), cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, consumed.StatusCode);
            written = SessionCookiesWritten(consumed);
        }

        // The handler's reissue cookie, then the sign-in cookie, which the browser keeps.
        Assert.Equal(2, written.Length);
        Assert.Equal(written[^1], browser.SessionCookie);
        foreach (var revoked in new[] { priorCookie, written[0] })
        {
            Assert.Null(await host.Browser(revoked).SessionUserAsync(cancellationToken));
        }

        Assert.Equal(userId, await browser.SessionUserAsync(cancellationToken));
        Assert.Equal(1L, await ScalarAsync<long>($"SELECT count(*) FROM {Sessions}", cancellationToken));
        Assert.Equal(1L, await ScalarAsync<long>($"SELECT count(*) FROM {Sessions} WHERE lineage_id = id AND remember", cancellationToken));
    }

    /// <summary>
    /// The SPA's own order: its session read reissues the aged row first, then the
    /// sign-in deletes that replacement and its predecessor alike.
    /// </summary>
    [Fact]
    public async Task SessionReadThenSignInLeavesNoEarlierKeyUsable()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var browser = host.Browser();
        var userId = await browser.SignInAsync(_mailer, "spa-order@example.test", cancellationToken);
        var priorCookie = browser.SessionCookie!;
        await AgeSessionsAsync(cancellationToken);

        Assert.Equal(userId, await browser.SessionUserAsync(cancellationToken));
        var reissuedCookie = browser.SessionCookie!;
        Assert.NotEqual(priorCookie, reissuedCookie);
        Assert.Equal(2L, await ScalarAsync<long>(
            $"SELECT count(*) FROM {Sessions} WHERE lineage_id = (SELECT lineage_id FROM {Sessions} WHERE reissued_at IS NOT NULL)",
            cancellationToken));

        using (var access = await browser.RequestAccessAsync("spa-order@example.test", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Accepted, access.StatusCode);
        }

        using (var consumed = await browser.ConsumeAsync(_mailer.LatestToken("spa-order@example.test"), cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, consumed.StatusCode);
            Assert.Single(SessionCookiesWritten(consumed));
        }

        Assert.Null(await host.Browser(priorCookie).SessionUserAsync(cancellationToken));
        Assert.Null(await host.Browser(reissuedCookie).SessionUserAsync(cancellationToken));
        Assert.Equal(userId, await browser.SessionUserAsync(cancellationToken));
        Assert.Equal(1L, await ScalarAsync<long>($"SELECT count(*) FROM {Sessions}", cancellationToken));
    }

    /// <summary>Logout with a reissued cookie deletes its predecessor too; other browsers stay signed in.</summary>
    [Fact]
    public async Task LogoutOfAReissuedSessionDeletesItsPredecessor()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var browser = host.Browser();
        var userId = await browser.SignInAsync(_mailer, "lineage-logout@example.test", cancellationToken);
        var priorCookie = browser.SessionCookie!;
        await AgeSessionsAsync(cancellationToken);
        Assert.Equal(userId, await browser.SessionUserAsync(cancellationToken));
        var other = host.Browser();
        await other.SignInAsync(_mailer, "lineage-logout@example.test", cancellationToken);

        await browser.FetchAntiforgeryAsync(cancellationToken);
        using (var logout = await browser.DeleteSessionAsync(cancellationToken))
        {
            Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        }

        Assert.Null(await host.Browser(priorCookie).SessionUserAsync(cancellationToken));
        Assert.Null(await browser.SessionUserAsync(cancellationToken));
        Assert.Equal(userId, await other.SessionUserAsync(cancellationToken));
        Assert.Equal(1L, await ScalarAsync<long>($"SELECT count(*) FROM {Sessions}", cancellationToken));
    }

    /// <summary>
    /// A per-user revocation racing a reissue that already holds its lineage lock: the
    /// reissue has updated the prior row and inserted its replacement but not committed.
    /// The revocation (here, the confirmation of a new account) must wait, and once the
    /// reissue commits it must delete the replacement too. Without the lineage locks its
    /// delete waits only on the prior row and never sees the replacement.
    /// </summary>
    [Fact]
    public async Task UserRevocationWaitsForAnInFlightReissueAndDeletesItsReplacement()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var browser = host.Browser();
        await browser.FetchAntiforgeryAsync(cancellationToken);
        using (var access = await browser.RequestAccessAsync("revoke-race@example.test", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Accepted, access.StatusCode);
        }

        var userId = await ScalarAsync<Guid>("SELECT id FROM public.users WHERE email = 'revoke-race@example.test'", cancellationToken);
        const string Prior = "61000000-0000-0000-0000-000000000001";
        const string Replacement = "61000000-0000-0000-0000-000000000002";
        await ExecuteAsync(
            $"INSERT INTO {Sessions} (id, lineage_id, key_digest, user_id, created_at, authenticated_at, authentication_method, expires_at, remember) " +
            $"VALUES ('{Prior}', '{Prior}', sha256('prior'::bytea), '{userId}', now() - interval '8 days', now() - interval '8 days', 'magic_link', now() + interval '6 days', false)",
            cancellationToken);

        // The reissue, as the store runs it, holding its locks and not yet committed.
        await using var reissue = new NpgsqlConnection(fixture.TargetAdminConnectionString);
        await reissue.OpenAsync(cancellationToken);
        await using var reissueTransaction = await reissue.BeginTransactionAsync(cancellationToken);
        foreach (var statement in new[]
                 {
                     $"SELECT pg_advisory_xact_lock(hashtextextended('{Prior}', 0))",
                     $"UPDATE {Sessions} SET reissued_at = now() WHERE id = '{Prior}' AND reissued_at IS NULL",
                     $"INSERT INTO {Sessions} (id, lineage_id, key_digest, user_id, created_at, authenticated_at, authentication_method, expires_at, remember) " +
                     $"VALUES ('{Replacement}', '{Prior}', sha256('replacement'::bytea), '{userId}', now(), now() - interval '8 days', 'magic_link', now() + interval '14 days', false)"
                 })
        {
            await using var command = new NpgsqlCommand(statement, reissue, reissueTransaction);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        var consume = browser.ConsumeAsync(_mailer.LatestToken("revoke-race@example.test"), cancellationToken);

        // Bounded wait until the revocation is blocked behind the reissue.
        var deadline = DateTimeOffset.UtcNow.AddSeconds(20);
        while (await ScalarAsync<long>("SELECT count(*) FROM pg_locks WHERE NOT granted", cancellationToken) == 0)
        {
            Assert.False(consume.IsCompleted, "The revocation finished without waiting for the in-flight reissue.");
            Assert.True(DateTimeOffset.UtcNow < deadline, "The revocation never waited for the in-flight reissue.");
            await Task.Delay(TimeSpan.FromMilliseconds(25), cancellationToken);
        }

        Assert.Equal(1L, await ScalarAsync<long>(
            "SELECT count(*) FROM pg_locks WHERE NOT granted AND locktype = 'advisory'",
            cancellationToken));
        await reissueTransaction.CommitAsync(cancellationToken);

        using (var consumed = await consume.WaitAsync(TimeSpan.FromSeconds(20), cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, consumed.StatusCode);
        }

        Assert.Equal(0L, await ScalarAsync<long>($"SELECT count(*) FROM {Sessions} WHERE lineage_id = '{Prior}'", cancellationToken));
        Assert.Equal(1L, await ScalarAsync<long>($"SELECT count(*) FROM {Sessions}", cancellationToken));
    }

    /// <summary>Several submits racing on one link: exactly one signs in and creates one session.</summary>
    [Fact]
    public async Task ConcurrentConsumersOfOneLinkHaveExactlyOneWinner()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var requester = host.Browser();
        await requester.FetchAntiforgeryAsync(cancellationToken);
        using (var access = await requester.RequestAccessAsync("race@example.test", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Accepted, access.StatusCode);
        }

        var token = _mailer.LatestToken("race@example.test");
        var statuses = await Task.WhenAll(Enumerable.Range(0, 8).Select(async _ =>
        {
            using var response = await host.Browser().ConsumeAsync(token, cancellationToken);
            return response.StatusCode;
        }));

        Assert.Single(statuses, static status => status == HttpStatusCode.OK);
        Assert.All(
            statuses.Where(static status => status != HttpStatusCode.OK),
            static status => Assert.Equal(HttpStatusCode.BadRequest, status));
        Assert.Equal(1L, await ScalarAsync<long>($"SELECT count(*) FROM {Sessions}", cancellationToken));
        Assert.Equal(1L, await ScalarAsync<long>("SELECT count(*) FROM public.users WHERE confirmed_at IS NOT NULL", cancellationToken));
    }

    /// <summary>
    /// A known email takes the same single upsert as a new one, and it changes nothing
    /// on the existing row; concurrent requests for one new email make one user.
    /// </summary>
    [Fact]
    public async Task AccessUpsertLeavesAKnownUserUnchangedAndMakesOneUserUnderConcurrency()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var known = host.Browser();
        var userId = await known.SignInAsync(_mailer, "upsert@example.test", cancellationToken);
        await ExecuteAsync(
            "UPDATE public.users SET updated_at = '2026-01-02 03:04:05', inserted_at = '2026-01-01 00:00:00'",
            cancellationToken);
        var before = await ScalarAsync<string>("SELECT row_to_json(users)::text FROM public.users", cancellationToken);

        var anonymous = host.Browser();
        await anonymous.FetchAntiforgeryAsync(cancellationToken);
        using (var access = await anonymous.RequestAccessAsync("UPSERT@example.test", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Accepted, access.StatusCode);
        }

        Assert.Equal(before, await ScalarAsync<string>("SELECT row_to_json(users)::text FROM public.users", cancellationToken));
        Assert.Equal(userId, await ScalarAsync<Guid>($"SELECT user_id FROM {Tokens} WHERE consumed_at IS NULL", cancellationToken));

        var responses = await Task.WhenAll(Enumerable.Range(0, 6).Select(async _ =>
        {
            using var response = await anonymous.RequestAccessAsync("brand-new@example.test", cancellationToken);
            return response.StatusCode;
        }));

        Assert.All(responses, static status => Assert.Equal(HttpStatusCode.Accepted, status));
        Assert.Equal(1L, await ScalarAsync<long>(
            "SELECT count(*) FROM public.users WHERE email = 'brand-new@example.test' AND confirmed_at IS NULL AND hashed_password IS NULL",
            cancellationToken));
    }

    /// <summary>Account bodies above 16 KiB are refused before they are parsed, with or without a declared length.</summary>
    [Theory]
    [InlineData(AccessPath, true)]
    [InlineData(AccessPath, false)]
    [InlineData(ConsumePath, true)]
    [InlineData(ConsumePath, false)]
    public async Task OversizedAccountBodyIsPayloadTooLarge(string path, bool declaredLength)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var browser = host.Browser();
        await browser.FetchAntiforgeryAsync(cancellationToken);
        var json = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
        {
            email = "big@example.test",
            token = "x",
            padding = new string('a', 16 * 1024)
        }));

        using var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = declaredLength ? new ByteArrayContent(json) : new UnknownLengthContent(json)
        };
        request.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
        request.Headers.Add("X-XSRF-TOKEN", browser.AntiforgeryToken);
        using var response = await browser.SendAsync(request, cancellationToken);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        AssertAccountHeaders(response);
        Assert.Equal("urn:grimoire:problem:payload-too-large", problem.RootElement.GetProperty("type").GetString());
        TargetOpenApiDocument.AssertConformsToResponse(path, 413, "application/problem+json", problem.RootElement, "post");
        Assert.Empty(_mailer.Messages);
        Assert.Equal(0L, await ScalarAsync<long>("SELECT count(*) FROM public.users", cancellationToken));

        // Just under the limit is read normally.
        using var fits = new HttpRequestMessage(HttpMethod.Post, AccessPath)
        {
            Content = new StringContent(
                JsonSerializer.Serialize(new { email = "fits@example.test", returnUrl = "/" + new string('a', 15_000) }),
                Encoding.UTF8,
                "application/json")
        };
        fits.Headers.Add("X-XSRF-TOKEN", browser.AntiforgeryToken);
        using var accepted = await browser.SendAsync(fits, cancellationToken);
        Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
    }

    [Fact]
    public async Task AntiforgeryTokenIsBoundToTheUserItWasIssuedFor()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var browser = host.Browser();
        var anonymousToken = await browser.FetchAntiforgeryAsync(cancellationToken);
        await browser.SignInAsync(_mailer, "bound@example.test", cancellationToken);

        browser.AntiforgeryToken = anonymousToken;
        using (var stale = await browser.DeleteSessionAsync(cancellationToken))
        {
            using var problem = JsonDocument.Parse(await stale.Content.ReadAsStringAsync(cancellationToken));
            Assert.Equal(HttpStatusCode.BadRequest, stale.StatusCode);
            Assert.Equal("urn:grimoire:problem:antiforgery", problem.RootElement.GetProperty("type").GetString());
        }

        Assert.Equal(1L, await ScalarAsync<long>($"SELECT count(*) FROM {Sessions}", cancellationToken));
        await browser.FetchAntiforgeryAsync(cancellationToken);
        using var fresh = await browser.DeleteSessionAsync(cancellationToken);
        Assert.Equal(HttpStatusCode.NoContent, fresh.StatusCode);
        Assert.Equal(0L, await ScalarAsync<long>($"SELECT count(*) FROM {Sessions}", cancellationToken));
    }

    [Theory]
    [InlineData("/cards?page=2", "/cards?page=2")]
    [InlineData("/openid/authorize/continue", "/openid/authorize/continue")]
    [InlineData("//evil.example/cards", "/")]
    [InlineData("https://evil.example/", "/")]
    [InlineData("/\\evil.example", "/")]
    [InlineData("/openid/authorize?client_id=x", "/")]
    [InlineData("/users/log-in/abc123", "/")]
    [InlineData("/users/log%2Din/abc123", "/")]
    [InlineData("/cards/%2e%2e/admin", "/")]
    [InlineData(null, "/")]
    public async Task ReturnPathIsValidatedBeforeItIsStoredAndAgainWhenUsed(string? returnUrl, string expectedNext)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var browser = host.Browser();
        await browser.FetchAntiforgeryAsync(cancellationToken);
        using (var access = await browser.RequestAccessAsync("redirect@example.test", cancellationToken, returnUrl))
        {
            Assert.Equal(HttpStatusCode.Accepted, access.StatusCode);
        }

        Assert.Equal(expectedNext, await ScalarAsync<string>($"SELECT payload->>'returnUrl' FROM {Tokens}", cancellationToken));

        // A stored value that is no longer acceptable is sanitized again on use.
        if (returnUrl is null)
        {
            await ExecuteAsync($"UPDATE {Tokens} SET payload = '{{\"returnUrl\":\"//evil.example\"}}'::jsonb", cancellationToken);
        }

        using var consumed = await browser.ConsumeAsync(_mailer.LatestToken("redirect@example.test"), cancellationToken);
        using var signIn = JsonDocument.Parse(await consumed.Content.ReadAsStringAsync(cancellationToken));
        Assert.Equal(HttpStatusCode.OK, consumed.StatusCode);
        Assert.Equal(expectedNext, signIn.RootElement.GetProperty("next").GetString());
        Assert.Null(consumed.Headers.Location);
    }

    [Fact]
    public async Task OversizedReturnPathFallsBackToTheDefault()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var browser = host.Browser();
        await browser.FetchAntiforgeryAsync(cancellationToken);

        using var access = await browser.RequestAccessAsync("long@example.test", cancellationToken, "/" + new string('a', 2_000));

        Assert.Equal(HttpStatusCode.Accepted, access.StatusCode);
        Assert.Equal("/", await ScalarAsync<string>($"SELECT payload->>'returnUrl' FROM {Tokens}", cancellationToken));
    }

    /// <summary>
    /// The per-IP limiter partitions by the connection address only: a forwarded header
    /// neither escapes the limit nor spends another client's budget.
    /// </summary>
    [Fact]
    public async Task AccessRequestsAreLimitedPerConnectionAddressIgnoringForwardedHeaders()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(
            cancellationToken,
            new Dictionary<string, string?> { ["Identity:RateLimits:AccessRequestsPerMinute"] = "2" });
        var browser = host.Browser();
        browser.RemoteAddress = "203.0.113.10";
        await browser.FetchAntiforgeryAsync(cancellationToken);

        for (var attempt = 0; attempt < 2; attempt++)
        {
            using var allowed = await browser.RequestAccessAsync($"limit{attempt}@example.test", cancellationToken);
            Assert.Equal(HttpStatusCode.Accepted, allowed.StatusCode);
        }

        using (var request = new HttpRequestMessage(HttpMethod.Post, AccessPath))
        {
            request.Content = JsonContentFor("limit-forwarded@example.test");
            request.Headers.Add("X-XSRF-TOKEN", browser.AntiforgeryToken);
            request.Headers.Add("X-Forwarded-For", "198.51.100.77");
            request.Headers.Add("Forwarded", "for=198.51.100.78");
            request.Headers.Add("X-Real-IP", "198.51.100.79");
            using var limited = await browser.SendAsync(request, cancellationToken);
            var body = await limited.Content.ReadAsStringAsync(cancellationToken);
            Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
            Assert.True(limited.Headers.RetryAfter?.Delta > TimeSpan.Zero, "Retry-After is missing.");
            AssertAccountHeaders(limited);
            using var problem = JsonDocument.Parse(body);
            Assert.Equal("urn:grimoire:problem:rate-limited", problem.RootElement.GetProperty("type").GetString());
            Assert.Equal(429, problem.RootElement.GetProperty("status").GetInt32());
            TargetOpenApiDocument.AssertConformsToResponse(AccessPath, 429, "application/problem+json", problem.RootElement, "post");
        }

        Assert.Empty(_mailer.To("limit-forwarded@example.test"));

        // Another connection address keeps its own budget.
        var neighbour = host.Browser();
        neighbour.RemoteAddress = "203.0.113.11";
        await neighbour.FetchAntiforgeryAsync(cancellationToken);
        using (var other = await neighbour.RequestAccessAsync("neighbour@example.test", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Accepted, other.StatusCode);
        }

        var limitedEvent = Assert.Single(_logs.Entries, static entry => entry.EventId.Id == 1405);
        Assert.Equal(LogLevel.Warning, limitedEvent.Level);
        Assert.DoesNotContain("203.0.113.10", limitedEvent.SearchableText, StringComparison.Ordinal);
        Assert.DoesNotContain("198.51.100", limitedEvent.SearchableText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DevelopmentMailboxServesJsonAndHtmlWithoutCaching()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken, useCaptureMailer: false);
        var browser = host.Browser();
        await browser.FetchAntiforgeryAsync(cancellationToken);
        using (var access = await browser.RequestAccessAsync("mailbox@example.test", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Accepted, access.StatusCode);
        }

        using (var request = new HttpRequestMessage(HttpMethod.Get, "/dev/mailbox"))
        {
            request.Headers.Accept.ParseAdd("application/json");
            using var response = await browser.SendAsync(request, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
            Assert.Equal("nosniff", Assert.Single(response.Headers.GetValues("X-Content-Type-Options")));
            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            var message = Assert.Single(body.RootElement.GetProperty("messages").EnumerateArray());
            Assert.Equal(
                ["sentAt", "subject", "text", "to"],
                message.EnumerateObject().Select(static property => property.Name).Order(StringComparer.Ordinal));
            Assert.Equal("mailbox@example.test", message.GetProperty("to").GetString());
            Assert.Contains("http://localhost:4100/users/log-in/", message.GetProperty("text").GetString(), StringComparison.Ordinal);
        }

        using (var request = new HttpRequestMessage(HttpMethod.Get, "/dev/mailbox"))
        {
            using var html = await browser.SendAsync(request, cancellationToken);
            Assert.Equal("text/html", html.Content.Headers.ContentType?.MediaType);
            Assert.Contains("mailbox@example.test", await html.Content.ReadAsStringAsync(cancellationToken), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task PruningRemovesOnlyExpiredSessionsAndLinks()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var browser = host.Browser();
        var userId = await browser.SignInAsync(_mailer, "prune@example.test", cancellationToken);
        await host.Browser().SignInAsync(_mailer, "prune@example.test", cancellationToken);
        using (var access = await host.Browser().RequestAccessAsync("prune@example.test", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Accepted, access.StatusCode);
        }

        await ExecuteAsync(
            $"UPDATE {Sessions} SET expires_at = now() - interval '1 hour' WHERE id = (SELECT id FROM {Sessions} ORDER BY created_at LIMIT 1)",
            cancellationToken);
        await ExecuteAsync(
            $"INSERT INTO {Tokens} (id, token_digest, purpose, user_id, bound_email, created_at, expires_at) " +
            $"VALUES (gen_random_uuid(), sha256('old'::bytea), 'magic_link', '{userId}', 'prune@example.test', now() - interval '1 hour', now() - interval '45 minutes')",
            cancellationToken);

        var pruning = host.Factory.Services.GetServices<IHostedService>().OfType<AccountsPruningService>().Single();
        await pruning.PruneOnceAsync(cancellationToken);

        Assert.Equal(1L, await ScalarAsync<long>($"SELECT count(*) FROM {Sessions}", cancellationToken));
        // The consumed-but-unexpired link and the fresh link stay; only the expired one goes.
        Assert.Equal(0L, await ScalarAsync<long>($"SELECT count(*) FROM {Tokens} WHERE token_digest = sha256('old'::bytea)", cancellationToken));
        Assert.Equal(2L, await ScalarAsync<long>($"SELECT count(*) FROM {Tokens} WHERE expires_at > now()", cancellationToken));
        Assert.Equal(2L, await ScalarAsync<long>($"SELECT count(*) FROM {Tokens}", cancellationToken));
        Assert.Contains(_logs.Entries, static entry =>
            entry.EventId.Id == 1407 && Equals(entry.Properties["sessions"], 1) && Equals(entry.Properties["oneTimeTokens"], 1));
    }

    /// <summary>
    /// Identity events at shipped levels carry only fixed tokens and internal IDs: never
    /// an email, a link token, a cookie, a session key, or an antiforgery token.
    /// </summary>
    [Fact]
    public async Task IdentityEventsAreRedacted()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var browser = host.Browser();
        var userId = await browser.SignInAsync(_mailer, "Redacted.Person@Example.test", cancellationToken);
        var token = CapturingAccountMailer.TokenOf(_mailer.Messages[^1]);
        var cookie = browser.SessionCookie!;
        var antiforgery = browser.AntiforgeryToken!;
        using (var invalid = await host.Browser().ConsumeAsync("bogus-token-value-that-must-not-be-logged", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        }

        using (var logout = await browser.DeleteSessionAsync(cancellationToken))
        {
            Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        }

        var identity = _logs.Entries.Where(static entry => entry.Category == "Grimoire.Server.Identity").ToArray();
        Assert.Contains(identity, static entry => entry.EventId.Id == 1400);
        Assert.Contains(identity, static entry => entry.EventId.Id == 1401);
        Assert.Contains(identity, static entry => entry.EventId.Id == 1402 && Equals(entry.Properties["method"], "magic_link"));
        Assert.Contains(identity, static entry => entry.EventId.Id == 1404);
        Assert.Contains(identity, entry => entry.EventId.Id == 1401 && Equals(entry.Properties["userId"], userId));
        Assert.All(identity, static entry => Assert.InRange(entry.EventId.Id, 1400, 1499));

        var emitted = string.Join('\n', _logs.Entries.Select(static entry => entry.SearchableText));
        foreach (var secret in new[]
                 {
                     "redacted.person@example.test",
                     "Redacted.Person",
                     token,
                     cookie,
                     antiforgery,
                     "bogus-token-value-that-must-not-be-logged",
                     "Password="
                 })
        {
            Assert.DoesNotContain(secret, emitted, StringComparison.OrdinalIgnoreCase);
        }
    }

    public void Dispose()
    {
        _logs.Dispose();
    }

    private static void AssertAccountHeaders(HttpResponseMessage response)
    {
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        Assert.Equal("frame-ancestors 'none'", Assert.Single(response.Headers.GetValues("Content-Security-Policy")));
        Assert.Equal("nosniff", Assert.Single(response.Headers.GetValues("X-Content-Type-Options")));
    }

    private Task AgeSessionsAsync(CancellationToken cancellationToken)
    {
        return ExecuteAsync(
            $"UPDATE {Sessions} SET created_at = created_at - interval '8 days', " +
            "authenticated_at = authenticated_at - interval '8 days', expires_at = expires_at - interval '8 days'",
            cancellationToken);
    }

    /// <summary>Every non-empty session cookie value a response sets, in header order.</summary>
    private static string[] SessionCookiesWritten(HttpResponseMessage response)
    {
        return response.Headers.TryGetValues("Set-Cookie", out var values)
            ? [.. values
                .Select(static value => SetCookieHeaderValue.TryParse(value, out var cookie) ? cookie : null)
                .Where(static cookie => cookie is not null &&
                                        cookie.Name.Equals(AccountTestHosts.SessionCookie, StringComparison.Ordinal) &&
                                        cookie.Value.Length > 0)
                .Select(static cookie => cookie!.Value.ToString())]
            : [];
    }

    private static StringContent JsonContentFor(string email)
    {
        return new StringContent(JsonSerializer.Serialize(new { email }), Encoding.UTF8, "application/json");
    }

    private Task ExecuteAsync(string sql, CancellationToken cancellationToken)
    {
        return fixture.ExecuteTargetAdminAsync(sql, cancellationToken);
    }

    private Task<T> ScalarAsync<T>(string sql, CancellationToken cancellationToken)
    {
        return fixture.ScalarTargetAdminAsync<T>(sql, cancellationToken);
    }

    private async Task<AccountHost> StartAsync(
        CancellationToken cancellationToken,
        IReadOnlyDictionary<string, string?>? settings = null,
        bool useCaptureMailer = true)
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
                    if (useCaptureMailer)
                    {
                        services.AddSingleton<IAccountMailer>(_mailer);
                    }

                    AccountTestHosts.UseTestRemoteAddress(services);
                });
            });
        var client = factory.CreateRawClient();
        await AccountTestHosts.WaitUntilReadyAsync(client, cancellationToken);
        return new AccountHost(factory, client);
    }

    private sealed class AccountHost(TargetWebApplicationFactory factory, HttpClient client) : IAsyncDisposable
    {
        public TargetWebApplicationFactory Factory { get; } = factory;

        /// <summary>A new browser with its own cookie jar and no Accept-Language header.</summary>
        public AccountBrowser Browser()
        {
            return new AccountBrowser(client);
        }

        /// <summary>A new browser that presents <paramref name="sessionCookie"/> and nothing else.</summary>
        public AccountBrowser Browser(string sessionCookie)
        {
            var browser = new AccountBrowser(client);
            browser.Cookies[AccountTestHosts.SessionCookie] = sessionCookie;
            return browser;
        }

        public async ValueTask DisposeAsync()
        {
            client.Dispose();
            await Factory.DisposeAsync();
        }
    }

    /// <summary>A JSON body sent without a <c>Content-Length</c>, so only the bounded read can refuse it.</summary>
    private sealed class UnknownLengthContent(byte[] body) : HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream stream, System.Net.TransportContext? context)
        {
            return stream.WriteAsync(body, 0, body.Length);
        }

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }
}
