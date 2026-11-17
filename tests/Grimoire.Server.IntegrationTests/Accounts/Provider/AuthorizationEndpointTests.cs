using System.Net;
using System.Text.Json;
using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Features.Accounts.Internal.Mail;
using Grimoire.Server.Features.Accounts.Internal.Provider;
using Grimoire.Server.Features.Accounts.Internal.Provider.Authorization;
using Grimoire.Server.IntegrationTests.Diagnostics;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Net.Http.Headers;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Grimoire.Server.IntegrationTests.Accounts.Provider;

/// <summary>
/// The pass-through authorization endpoints and the continuation resume path (Task 6.2,
/// design Decision 12) through the real composition root against PostgreSQL 16, signed in
/// through the real magic-link and external sign-in flows. These are the authorization
/// and prompt rows of the Decision 18 provider security table.
/// <para>
/// The test browser keeps its own cookie jar and sends every cookie on every request, so
/// cookie scoping is asserted on the <c>Set-Cookie</c> attributes instead. Neither this
/// harness nor the in-process upstream issuer exercises real cross-site cookie behavior.
/// </para>
/// </summary>
[Collection(PersistencePostgreSqlTestGroup.Name)]
public sealed class AuthorizationEndpointTests(PostgreSqlFixture fixture) : IDisposable
{
    private const string ContinuationCookie = AuthorizationContinuationCookie.CookieName;
    private const string ContinuePath = ProviderDefaults.AuthorizationContinuePath;
    private const string Sessions = "grimoire_identity.browser_sessions";
    private const string ExternalSlug = "test";

    private readonly CapturingAccountMailer _mailer = new();
    private readonly TestLogCollectorProvider _logs = new();
    private readonly ProviderTestClock _clock = new();

    public void Dispose()
    {
        _logs.Dispose();
    }

    [Theory]
    [InlineData(ProviderDefaults.AuthorizationPath)]
    [InlineData(ProviderDefaults.AuthorizationAliasPath)]
    public async Task ASignedInBrowserGetsACodeWithTheSessionSubjectAndAuthenticationTime(string path)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var browser = host.Browser();
        var userId = await browser.SignInAsync(_mailer, "reader@example.test", cancellationToken);
        var authenticatedAt = await ScalarAsync<DateTime>(
            $"SELECT authenticated_at FROM {Sessions} WHERE user_id = '{userId}'",
            cancellationToken);

        var request = ProviderAuthorizationRequest.ForDocumentationClient("openid email catalog:admin cards:read") with { Path = path };
        string code;
        using (var response = await GetAsync(browser, request.ToUri(), cancellationToken))
        {
            code = AssertCodeRedirect(response, request);
            AssertAuthorizationHeaders(response);
            Assert.Null(SetCookies.Find(response, ContinuationCookie));
        }

        using var redeemed = await ProviderFlowTestSupport.RedeemCodeAsync(host.Client, request, code, cancellationToken);
        var tokens = await ProviderFlowTestSupport.ReadTokensAsync(redeemed, cancellationToken);

        // The code exchange's success response is never cached (RFC 6749 section 5.1).
        Assert.Equal("no-store", redeemed.Headers.CacheControl?.ToString());
        Assert.Equal("no-cache", Assert.Single(redeemed.Headers.Pragma).ToString());
        var identity = ProviderFlowTestSupport.DecodePayload(tokens.IdToken!);
        Assert.Equal(userId.ToString("D"), identity.GetProperty("sub").GetString());
        Assert.Equal(new DateTimeOffset(authenticatedAt, TimeSpan.Zero).ToUnixTimeSeconds(), identity.GetProperty("auth_time").GetInt64());
        Assert.Equal(request.Nonce, identity.GetProperty("nonce").GetString());
        Assert.Equal("reader@example.test", identity.GetProperty("email").GetString());

        // catalog:admin is dropped for a user who is not an internal administrator, from
        // the access token and from the token response's scope alike.
        Assert.Equal(["cards:read", "email", "openid"], Scopes(tokens.AccessToken));
        Assert.Equal(["cards:read", "email", "openid"], tokens.Scope!.Split(' ').Order(StringComparer.Ordinal));
        Assert.NotNull(tokens.RefreshToken);

        // OpenIddict made one ad hoc authorization for this flow; no permanent consent row.
        Assert.Equal(
            "ad-hoc",
            await ScalarAsync<string>("SELECT \"Type\" FROM grimoire_identity.openiddict_authorizations", cancellationToken));
        Assert.Contains(_logs.Entries, entry => entry.EventId.Id == 1430 && Equals(entry.Properties["userId"], userId));
    }

    [Fact]
    public async Task AnInternalAdministratorKeepsCatalogAdmin()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var browser = host.Browser();
        var userId = await browser.SignInAsync(_mailer, "admin@example.test", cancellationToken);
        await fixture.ExecuteTargetAdminAsync($"UPDATE public.users SET is_admin = true WHERE id = '{userId}'", cancellationToken);

        var request = ProviderAuthorizationRequest.ForDocumentationClient("openid catalog:admin");
        string code;
        using (var response = await GetAsync(browser, request.ToUri(), cancellationToken))
        {
            code = AssertCodeRedirect(response, request);
        }

        using var redeemed = await ProviderFlowTestSupport.RedeemCodeAsync(host.Client, request, code, cancellationToken);
        var tokens = await ProviderFlowTestSupport.ReadTokensAsync(redeemed, cancellationToken);

        Assert.Equal(["catalog:admin", "openid"], Scopes(tokens.AccessToken));
    }

    [Theory]
    [InlineData(ProviderDefaults.AuthorizationPath)]
    [InlineData(ProviderDefaults.AuthorizationAliasPath)]
    public async Task AnAnonymousRequestIsKeptAndResumedOnItsOwnPathAfterMagicLinkSignIn(string path)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var browser = host.Browser();
        var request = ProviderAuthorizationRequest.ForDocumentationClient() with
        {
            Path = path,
            Extra = new Dictionary<string, string> { [Parameters.MaxAge] = "300", [Parameters.LoginHint] = "reader@example.test" }
        };

        using (var anonymous = await GetAsync(browser, request.ToUri(), cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Redirect, anonymous.StatusCode);
            Assert.Equal(AuthorizationEndpoints.SignInLocation, anonymous.Headers.Location!.OriginalString);
            AssertAuthorizationHeaders(anonymous);
            AssertContinuationCookie(SetCookies.Find(anonymous, ContinuationCookie));
        }

        var next = await SignInByLinkAsync(browser, "reader@example.test", ContinuePath, cancellationToken);
        Assert.Equal(ContinuePath, next);

        // The resume path re-sends the stored request on its own path, without max_age or
        // prompt, and clears the cookie; OpenIddict validates it again from the start.
        string resumed;
        using (var resume = await GetAsync(browser, ContinuePath, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.SeeOther, resume.StatusCode);
            AssertAuthorizationHeaders(resume);
            resumed = resume.Headers.Location!.OriginalString;
            AssertCleared(SetCookies.Find(resume, ContinuationCookie));
        }

        Assert.StartsWith(path + "?", resumed, StringComparison.Ordinal);
        var parameters = QueryHelpers.ParseQuery(new Uri("http://localhost" + resumed).Query);
        Assert.False(parameters.ContainsKey(Parameters.MaxAge));
        Assert.False(parameters.ContainsKey(Parameters.Prompt));
        Assert.Equal(request.State, parameters[Parameters.State].ToString());
        Assert.Equal("reader@example.test", parameters[Parameters.LoginHint].ToString());

        string code;
        using (var authorized = await GetAsync(browser, resumed, cancellationToken))
        {
            code = AssertCodeRedirect(authorized, request);
        }

        using (var redeemed = await ProviderFlowTestSupport.RedeemCodeAsync(host.Client, request, code, cancellationToken))
        {
            var tokens = await ProviderFlowTestSupport.ReadTokensAsync(redeemed, cancellationToken);
            Assert.Equal(request.Nonce, ProviderFlowTestSupport.DecodePayload(tokens.IdToken!).GetProperty("nonce").GetString());
        }

        // The continuation is used once.
        Assert.False(browser.Cookies.ContainsKey(ContinuationCookie));
        using (var again = await GetAsync(browser, ContinuePath, cancellationToken))
        {
            await AssertErrorPageAsync(again, "This Sign-In Cannot Continue");
        }

        // Diagnostics name the outcome, never the request, state, nonce, challenge, or code.
        var emitted = string.Join('\n', _logs.Entries.Select(static entry => entry.SearchableText));
        foreach (var secret in new[] { request.State, request.Nonce, request.Pkce.Challenge, code, "reader@example.test" })
        {
            Assert.DoesNotContain(secret, emitted, StringComparison.Ordinal);
        }

        Assert.Contains(_logs.Entries, static entry => entry.EventId.Id == 1431 && Equals(entry.Properties["outcome"], "sign_in_required"));
        Assert.Contains(_logs.Entries, static entry => entry.EventId.Id == 1433);
        Assert.Contains(_logs.Entries, static entry => entry.EventId.Id == 1434 && Equals(entry.Properties["outcome"], "continuation_missing"));
    }

    /// <summary>
    /// The same resume after a password sign-in: the SPA posts the resume path as the
    /// return path, and the kept request then issues a code for the password user.
    /// </summary>
    [Fact]
    public async Task AnAnonymousRequestIsResumedAfterPasswordSignIn()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        const string Email = "password.reader@example.test";
        var userId = Guid.NewGuid();
        await fixture.ExecuteTargetAdminAsync(
            "INSERT INTO public.users (id, email, hashed_password, confirmed_at, is_admin, product_tier, preferred_locale, inserted_at, updated_at) " +
            $"VALUES ('{userId}', '{Email}', '{PhoenixBcryptVectors.PhoenixCost4}', '2026-01-01 00:00:00', false, 'free', 'en-US', " +
            "'2026-01-01 00:00:00', '2026-01-01 00:00:00')",
            cancellationToken);
        var browser = host.Browser();
        var request = ProviderAuthorizationRequest.ForDocumentationClient();

        using (var anonymous = await GetAsync(browser, request.ToUri(), cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Redirect, anonymous.StatusCode);
            Assert.Equal(AuthorizationEndpoints.SignInLocation, anonymous.Headers.Location!.OriginalString);
            AssertContinuationCookie(SetCookies.Find(anonymous, ContinuationCookie));
        }

        await browser.FetchAntiforgeryAsync(cancellationToken);
        using (var signIn = await browser.PostJsonAsync(
            "/app-api/account/password-sessions",
            new Dictionary<string, object?>
            {
                ["email"] = Email,
                ["password"] = PhoenixBcryptVectors.Password,
                ["remember"] = false,
                ["returnUrl"] = ContinuePath
            },
            cancellationToken))
        {
            var body = await signIn.Content.ReadAsStringAsync(cancellationToken);
            Assert.True(signIn.StatusCode == HttpStatusCode.OK, $"password sign-in returned {(int)signIn.StatusCode}: {body}");
            using var signedIn = JsonDocument.Parse(body);
            Assert.Equal(userId, signedIn.RootElement.GetProperty("userId").GetGuid());
            Assert.Equal(ContinuePath, signedIn.RootElement.GetProperty("next").GetString());
        }

        browser.ExpectedUser = userId;
        var code = await ResumeAsync(browser, request, cancellationToken);
        Assert.False(browser.Cookies.ContainsKey(ContinuationCookie));

        using var redeemed = await ProviderFlowTestSupport.RedeemCodeAsync(host.Client, request, code, cancellationToken);
        var tokens = await ProviderFlowTestSupport.ReadTokensAsync(redeemed, cancellationToken);
        var identity = ProviderFlowTestSupport.DecodePayload(tokens.IdToken!);
        Assert.Equal(userId.ToString("D"), identity.GetProperty("sub").GetString());
        Assert.Equal(request.Nonce, identity.GetProperty("nonce").GetString());
        Assert.Equal(1L, await ScalarAsync<long>(
            $"SELECT count(*) FROM {Sessions} WHERE user_id = '{userId}' AND authentication_method = 'password'",
            cancellationToken));
    }

    [Fact]
    public async Task TheMostRecentAnonymousRequestWins()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var browser = host.Browser();
        var first = ProviderAuthorizationRequest.ForDocumentationClient();
        var second = ProviderAuthorizationRequest.ForDocumentationClient() with { Path = ProviderDefaults.AuthorizationAliasPath };

        foreach (var request in new[] { first, second })
        {
            using var response = await GetAsync(browser, request.ToUri(), cancellationToken);
            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        }

        await SignInByLinkAsync(browser, "reader@example.test", ContinuePath, cancellationToken);
        using var resume = await GetAsync(browser, ContinuePath, cancellationToken);
        var resumed = resume.Headers.Location!.OriginalString;
        Assert.StartsWith(ProviderDefaults.AuthorizationAliasPath + "?", resumed, StringComparison.Ordinal);
        using var authorized = await GetAsync(browser, resumed, cancellationToken);
        AssertCodeRedirect(authorized, second);
    }

    [Fact]
    public async Task AnonymousPromptNoneGetsLoginRequiredWithItsStateAndStoresNothing()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var browser = host.Browser();
        var request = ProviderAuthorizationRequest.ForDocumentationClient() with
        {
            Extra = new Dictionary<string, string> { [Parameters.Prompt] = PromptValues.None }
        };

        using var response = await GetAsync(browser, request.ToUri(), cancellationToken);

        var query = AssertClientRedirect(response, request);
        Assert.Equal(Errors.LoginRequired, query[Parameters.Error].ToString());
        Assert.False(query.ContainsKey(Parameters.Code));
        Assert.Null(SetCookies.Find(response, ContinuationCookie));
        Assert.Empty(browser.Cookies);
        Assert.Contains(_logs.Entries, static entry => entry.EventId.Id == 1432);
    }

    [Fact]
    public async Task PromptLoginSignsTheBrowserOutAndResumesAfterReauthentication()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var browser = host.Browser();
        var userId = await browser.SignInAsync(_mailer, "reader@example.test", cancellationToken);
        var firstSession = browser.SessionCookie;
        var request = ProviderAuthorizationRequest.ForDocumentationClient() with
        {
            Extra = new Dictionary<string, string> { [Parameters.Prompt] = PromptValues.Login }
        };

        using (var forced = await GetAsync(browser, request.ToUri(), cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Redirect, forced.StatusCode);
            Assert.Equal(AuthorizationEndpoints.SignInLocation, forced.Headers.Location!.OriginalString);
            AssertContinuationCookie(SetCookies.Find(forced, ContinuationCookie));
            AssertCleared(SetCookies.Find(forced, AccountTestHosts.SessionCookie));
        }

        Assert.Equal(0L, await ScalarAsync<long>($"SELECT count(*) FROM {Sessions}", cancellationToken));
        Assert.Null(await browser.SessionUserAsync(cancellationToken));
        Assert.Contains(_logs.Entries, entry =>
            entry.EventId.Id == 1431 && Equals(entry.Properties["outcome"], "prompt_login") && Equals(entry.Properties["userId"], userId));

        _clock.Offset = TimeSpan.FromMinutes(2);
        Assert.Equal(userId, await SignInAgainAsync(browser, "reader@example.test", cancellationToken));
        Assert.NotEqual(firstSession, browser.SessionCookie);
        var authenticatedAt = await ScalarAsync<DateTime>($"SELECT authenticated_at FROM {Sessions}", cancellationToken);

        var code = await ResumeAsync(browser, request, cancellationToken);
        using var redeemed = await ProviderFlowTestSupport.RedeemCodeAsync(host.Client, request, code, cancellationToken);
        var tokens = await ProviderFlowTestSupport.ReadTokensAsync(redeemed, cancellationToken);
        Assert.Equal(
            new DateTimeOffset(authenticatedAt, TimeSpan.Zero).ToUnixTimeSeconds(),
            ProviderFlowTestSupport.DecodePayload(tokens.IdToken!).GetProperty("auth_time").GetInt64());
    }

    [Fact]
    public async Task AnExpiredMaxAgeSignsTheBrowserOutAndAFreshOneDoesNot()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var browser = host.Browser();
        await browser.SignInAsync(_mailer, "reader@example.test", cancellationToken);
        _clock.Offset = TimeSpan.FromMinutes(10);

        var fresh = ProviderAuthorizationRequest.ForDocumentationClient() with
        {
            Extra = new Dictionary<string, string> { [Parameters.MaxAge] = "3600" }
        };
        using (var response = await GetAsync(browser, fresh.ToUri(), cancellationToken))
        {
            AssertCodeRedirect(response, fresh);
        }

        // prompt=none cannot reauthenticate: login_required, and the session stays.
        var silent = ProviderAuthorizationRequest.ForDocumentationClient() with
        {
            Extra = new Dictionary<string, string> { [Parameters.MaxAge] = "60", [Parameters.Prompt] = PromptValues.None }
        };
        using (var response = await GetAsync(browser, silent.ToUri(), cancellationToken))
        {
            Assert.Equal(Errors.LoginRequired, AssertClientRedirect(response, silent)[Parameters.Error].ToString());
            Assert.Null(SetCookies.Find(response, ContinuationCookie));
        }

        Assert.Equal(1L, await ScalarAsync<long>($"SELECT count(*) FROM {Sessions}", cancellationToken));

        var stale = ProviderAuthorizationRequest.ForDocumentationClient() with
        {
            Extra = new Dictionary<string, string> { [Parameters.MaxAge] = "60" }
        };
        using (var response = await GetAsync(browser, stale.ToUri(), cancellationToken))
        {
            Assert.Equal(AuthorizationEndpoints.SignInLocation, response.Headers.Location!.OriginalString);
            AssertContinuationCookie(SetCookies.Find(response, ContinuationCookie));
        }

        Assert.Equal(0L, await ScalarAsync<long>($"SELECT count(*) FROM {Sessions}", cancellationToken));
        Assert.Contains(_logs.Entries, static entry => entry.EventId.Id == 1431 && Equals(entry.Properties["outcome"], "max_age_expired"));

        await SignInAgainAsync(browser, "reader@example.test", cancellationToken);
        AssertCodeRedirectLocation(await ResumeLocationAsync(browser, stale, cancellationToken), stale);
    }

    /// <summary>
    /// A <c>max_age</c> that is not a non-negative integer is refused as <c>invalid_request</c>
    /// on the validated redirect URI, for a signed-in or anonymous browser, with no code, no
    /// sign-out, and nothing stored.
    /// </summary>
    [Theory]
    [InlineData("abc", true)]
    [InlineData("-1", true)]
    [InlineData("1.5", true)]
    [InlineData("", true)]
    [InlineData(" 60", true)]
    [InlineData("abc", false)]
    public async Task AMaxAgeThatIsNotANonNegativeIntegerIsInvalidRequest(string maxAge, bool signedIn)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var browser = host.Browser();
        if (signedIn)
        {
            await browser.SignInAsync(_mailer, "reader@example.test", cancellationToken);
        }

        var request = ProviderAuthorizationRequest.ForDocumentationClient() with
        {
            Extra = new Dictionary<string, string> { [Parameters.MaxAge] = maxAge }
        };
        using var response = await GetAsync(browser, request.ToUri(), cancellationToken);

        var query = AssertClientRedirect(response, request);
        Assert.Equal(Errors.InvalidRequest, query[Parameters.Error].ToString());
        Assert.False(query.ContainsKey(Parameters.Code));
        Assert.Null(SetCookies.Find(response, ContinuationCookie));
        Assert.Equal(signedIn ? 1L : 0L, await ScalarAsync<long>($"SELECT count(*) FROM {Sessions}", cancellationToken));
        Assert.Contains(_logs.Entries, static entry =>
            entry.EventId.Id == 1434 && Equals(entry.Properties["outcome"], "invalid_max_age"));
    }

    /// <summary>
    /// A huge <c>max_age</c> is clamped, so it cannot overflow: a signed-in browser gets a code.
    /// <c>max_age=0</c> always asks for a fresh sign-in, even straight after one.
    /// </summary>
    [Fact]
    public async Task AHugeMaxAgeIsClampedAndZeroAlwaysReauthenticates()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var browser = host.Browser();
        await browser.SignInAsync(_mailer, "reader@example.test", cancellationToken);

        var zero = ProviderAuthorizationRequest.ForDocumentationClient() with
        {
            Extra = new Dictionary<string, string> { [Parameters.MaxAge] = "0" }
        };
        using (var response = await GetAsync(browser, zero.ToUri(), cancellationToken))
        {
            Assert.Equal(AuthorizationEndpoints.SignInLocation, response.Headers.Location!.OriginalString);
            AssertContinuationCookie(SetCookies.Find(response, ContinuationCookie));
        }

        Assert.Equal(0L, await ScalarAsync<long>($"SELECT count(*) FROM {Sessions}", cancellationToken));

        // prompt=none cannot reauthenticate, so max_age=0 there is login_required.
        await SignInAgainAsync(browser, "reader@example.test", cancellationToken);
        var silent = zero with
        {
            Extra = new Dictionary<string, string> { [Parameters.MaxAge] = "0", [Parameters.Prompt] = PromptValues.None }
        };
        using (var response = await GetAsync(browser, silent.ToUri(), cancellationToken))
        {
            Assert.Equal(Errors.LoginRequired, AssertClientRedirect(response, silent)[Parameters.Error].ToString());
        }

        _clock.Offset = TimeSpan.FromHours(2);
        foreach (var huge in new[] { "99999999999999999", "99999999999999999999999999999", "2147483648", "000000000000000000060000000" })
        {
            var request = ProviderAuthorizationRequest.ForDocumentationClient() with
            {
                Extra = new Dictionary<string, string> { [Parameters.MaxAge] = huge }
            };
            using var response = await GetAsync(browser, request.ToUri(), cancellationToken);
            AssertCodeRedirect(response, request);
        }

        Assert.Equal(1L, await ScalarAsync<long>($"SELECT count(*) FROM {Sessions}", cancellationToken));
    }

    [Fact]
    public async Task AnUnknownClientOrUnregisteredRedirectGetsTheLocalErrorPageAndNoRedirect()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var browser = host.Browser();
        await browser.SignInAsync(_mailer, "reader@example.test", cancellationToken);

        var unknownClient = ProviderAuthorizationRequest.ForDocumentationClient() with { ClientId = "unknown-client-marker" };
        var foreignRedirect = ProviderAuthorizationRequest.ForDocumentationClient() with
        {
            RedirectUri = "https://evil.example/redirect-marker"
        };
        foreach (var request in new[] { unknownClient, foreignRedirect })
        {
            foreach (var signedIn in new[] { true, false })
            {
                var client = signedIn ? browser : host.Browser();
                using var response = await GetAsync(client, request.ToUri(), cancellationToken);
                var body = await AssertErrorPageAsync(
                    response,
                    "This Sign-In Request Is Not Valid",
                    "unknown-client-marker",
                    "redirect-marker",
                    "evil.example",
                    request.State);
                Assert.Null(SetCookies.Find(response, ContinuationCookie));
                Assert.DoesNotContain("<script", body, StringComparison.OrdinalIgnoreCase);
            }
        }

        Assert.Equal(0L, await ScalarAsync<long>("SELECT count(*) FROM grimoire_identity.openiddict_tokens", cancellationToken));
        Assert.Contains(_logs.Entries, static entry => entry.EventId.Id == 1434 && Equals(entry.Properties["outcome"], "invalid_request"));
    }

    [Fact]
    public async Task ASignedInPostIssuesNoCodeAndShowsTheLocalErrorPage()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var browser = host.Browser();
        await browser.SignInAsync(_mailer, "reader@example.test", cancellationToken);
        var request = ProviderAuthorizationRequest.ForDocumentationClient();
        var uri = new Uri("http://localhost" + request.ToUri());
        var form = QueryHelpers.ParseQuery(uri.Query).ToDictionary(static entry => entry.Key, static entry => entry.Value.ToString());

        using var post = new HttpRequestMessage(HttpMethod.Post, ProviderDefaults.AuthorizationPath)
        {
            Content = new FormUrlEncodedContent(form)
        };
        using var response = await browser.SendAsync(post, cancellationToken);

        await AssertErrorPageAsync(response, "This Sign-In Request Is Not Valid", request.State);
        Assert.Equal(0L, await ScalarAsync<long>("SELECT count(*) FROM grimoire_identity.openiddict_tokens", cancellationToken));
    }

    [Fact]
    public async Task AnUnsupportedPromptIsRefusedWithoutACode()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var browser = host.Browser();
        await browser.SignInAsync(_mailer, "reader@example.test", cancellationToken);
        var request = ProviderAuthorizationRequest.ForDocumentationClient() with
        {
            Extra = new Dictionary<string, string> { [Parameters.Prompt] = PromptValues.Consent }
        };

        using var response = await GetAsync(browser, request.ToUri(), cancellationToken);

        // OpenIddict refuses an unsupported prompt value before it validates the redirect
        // URI, so the refusal is the local error page rather than a client redirect.
        await AssertErrorPageAsync(response, "This Sign-In Request Is Not Valid", request.State);
        Assert.Equal(0L, await ScalarAsync<long>("SELECT count(*) FROM grimoire_identity.openiddict_tokens", cancellationToken));
        Assert.Equal(1L, await ScalarAsync<long>($"SELECT count(*) FROM {Sessions}", cancellationToken));
    }

    [Fact]
    public async Task ARequestThatCannotBeKeptGetsTheLocalErrorPageAndNoCookie()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var browser = host.Browser();

        var oversize = ProviderAuthorizationRequest.ForDocumentationClient() with { State = new string('s', 2048) };
        var repeated = ProviderAuthorizationRequest.ForDocumentationClient();
        foreach (var uri in new[] { oversize.ToUri(), repeated.ToUri() + "&login_hint=a&login_hint=b" })
        {
            using var response = await GetAsync(browser, uri, cancellationToken);
            await AssertErrorPageAsync(response, "This Sign-In Request Cannot Be Kept", new string('s', 64), "login_hint");
            Assert.Null(SetCookies.Find(response, ContinuationCookie));
        }

        Assert.Empty(browser.Cookies);
        Assert.Contains(_logs.Entries, static entry => entry.EventId.Id == 1434 && Equals(entry.Properties["outcome"], "request_too_large"));
        Assert.Contains(_logs.Entries, static entry => entry.EventId.Id == 1434 && Equals(entry.Properties["outcome"], "repeated_parameter"));

        // A request close to the cap is kept.
        var request = ProviderAuthorizationRequest.ForDocumentationClient();
        var room = AuthorizationContinuationCookie.MaxQueryLength - 16 - (request.ToUri().Length - request.Path.Length - 1) + request.State.Length;
        var largest = request with { State = new string('s', room) };
        using var kept = await GetAsync(browser, largest.ToUri(), cancellationToken);
        Assert.Equal(AuthorizationEndpoints.SignInLocation, kept.Headers.Location!.OriginalString);
        AssertContinuationCookie(SetCookies.Find(kept, ContinuationCookie));
    }

    [Fact]
    public async Task AMissingTamperedOrExpiredContinuationGetsTheLocalErrorPage()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var browser = host.Browser();

        using (var missing = await GetAsync(browser, ContinuePath, cancellationToken))
        {
            await AssertErrorPageAsync(missing, "This Sign-In Cannot Continue");
        }

        var request = ProviderAuthorizationRequest.ForDocumentationClient();
        using (var stored = await GetAsync(browser, request.ToUri(), cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Redirect, stored.StatusCode);
        }

        var value = browser.Cookies[ContinuationCookie];
        browser.Cookies[ContinuationCookie] = value[..^4] + (value[^4..] == "AAAA" ? "BBBB" : "AAAA");
        using (var tampered = await GetAsync(browser, ContinuePath, cancellationToken))
        {
            await AssertErrorPageAsync(tampered, "This Sign-In Cannot Continue");
            AssertCleared(SetCookies.Find(tampered, ContinuationCookie));
        }

        // Another purpose's protected value (the session cookie) is not a continuation.
        await browser.SignInAsync(_mailer, "reader@example.test", cancellationToken);
        browser.Cookies[ContinuationCookie] = browser.SessionCookie!;
        using (var foreign = await GetAsync(browser, ContinuePath, cancellationToken))
        {
            await AssertErrorPageAsync(foreign, "This Sign-In Cannot Continue");
        }

        using (var stored = await GetAsync(host.Browser(), request.ToUri(), cancellationToken))
        {
            browser.Cookies[ContinuationCookie] = SetCookies.Find(stored, ContinuationCookie)!.Value.ToString();
        }

        _clock.Offset = AuthorizationContinuationCookie.Lifetime + TimeSpan.FromSeconds(5);
        using (var expired = await GetAsync(browser, ContinuePath, cancellationToken))
        {
            await AssertErrorPageAsync(expired, "This Sign-In Cannot Continue");
        }

        Assert.Contains(_logs.Entries, static entry => entry.EventId.Id == 1434 && Equals(entry.Properties["outcome"], "continuation_invalid"));
        Assert.Contains(_logs.Entries, static entry => entry.EventId.Id == 1434 && Equals(entry.Properties["outcome"], "continuation_expired"));
        Assert.Equal(0L, await ScalarAsync<long>("SELECT count(*) FROM grimoire_identity.openiddict_tokens", cancellationToken));
    }

    /// <summary>
    /// External sign-in through the in-process upstream issuer, started from the
    /// "Continue authorization" mode (the SPA sends the resume path as the return path),
    /// resumes the authorization: <c>/auth/{slug}/complete</c> redirects to the resume
    /// path, which re-sends the stored request. The harness sends every cookie on every
    /// request, so this does not prove the <c>SameSite=Lax</c> cross-site return.
    /// </summary>
    [Fact]
    public async Task ExternalSignInInContinueAuthorizationModeResumesTheAuthorization()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var issuer = await TestOidcIssuer.StartAsync(cancellationToken);
        issuer.Email = "external.reader@example.test";
        await using var host = await StartAsync(cancellationToken, issuer);
        var browser = host.Browser();
        var request = ProviderAuthorizationRequest.ForDocumentationClient();

        using (var anonymous = await GetAsync(browser, request.ToUri(), cancellationToken))
        {
            Assert.Equal(AuthorizationEndpoints.SignInLocation, anonymous.Headers.Location!.OriginalString);
        }

        await browser.FetchAntiforgeryAsync(cancellationToken);
        Uri upstream;
        using (var start = new HttpRequestMessage(HttpMethod.Post, $"/auth/{ExternalSlug}")
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = browser.AntiforgeryToken!,
                ["returnUrl"] = ContinuePath
            })
        })
        {
            using var started = await browser.SendAsync(start, cancellationToken);
            Assert.Equal(HttpStatusCode.Found, started.StatusCode);
            upstream = started.Headers.Location!;
        }

        string callback;
        using (var provider = await host.Upstream.GetAsync(upstream, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Redirect, provider.StatusCode);
            callback = provider.Headers.Location!.PathAndQuery;
        }

        var complete = await RedirectAsync(browser, callback, HttpStatusCode.Found, cancellationToken);
        Assert.Equal($"/auth/{ExternalSlug}/complete", complete);
        Assert.Equal(ContinuePath, await RedirectAsync(browser, complete, HttpStatusCode.Found, cancellationToken));
        Assert.NotNull(await browser.SessionUserAsync(cancellationToken));

        var resumed = await RedirectAsync(browser, ContinuePath, HttpStatusCode.SeeOther, cancellationToken);
        using var authorized = await GetAsync(browser, resumed, cancellationToken);
        var code = AssertCodeRedirect(authorized, request);
        using var redeemed = await ProviderFlowTestSupport.RedeemCodeAsync(host.Client, request, code, cancellationToken);
        var tokens = await ProviderFlowTestSupport.ReadTokensAsync(redeemed, cancellationToken);
        Assert.Equal(
            (await browser.SessionUserAsync(cancellationToken))!.Value.ToString("D"),
            ProviderFlowTestSupport.DecodePayload(tokens.IdToken!).GetProperty("sub").GetString());
    }

    /// <summary>
    /// A refused external sign-in started from Continue Authorization lands back in that mode,
    /// whether the provider refuses at the callback or the completion refuses the identity, and
    /// the stored request still resumes after a later sign-in.
    /// </summary>
    [Theory]
    [InlineData("denied", "/users/log-in?reason=external-failed&continue=authorize")]
    [InlineData("unverified", "/users/log-in?reason=external-email-unverified&continue=authorize")]
    public async Task ARefusedExternalSignInInContinueAuthorizationModeReturnsToThatMode(string refusal, string expected)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var issuer = await TestOidcIssuer.StartAsync(cancellationToken);
        issuer.Email = "external.refused@example.test";
        issuer.DenyAuthorization = refusal == "denied";
        issuer.EmailVerified = refusal != "unverified";
        await using var host = await StartAsync(cancellationToken, issuer);
        var browser = host.Browser();
        var request = ProviderAuthorizationRequest.ForDocumentationClient();
        using (await GetAsync(browser, request.ToUri(), cancellationToken))
        {
        }

        var upstream = await StartExternalSignInAsync(browser, ContinuePath, cancellationToken);
        string callback;
        using (var provider = await host.Upstream.GetAsync(upstream, cancellationToken))
        {
            callback = provider.Headers.Location!.PathAndQuery;
        }

        var landed = await RedirectAsync(browser, callback, HttpStatusCode.Found, cancellationToken);
        if (refusal != "denied")
        {
            Assert.Equal($"/auth/{ExternalSlug}/complete", landed);
            landed = await RedirectAsync(browser, landed, HttpStatusCode.Found, cancellationToken);
        }

        Assert.Equal(expected, landed);
        Assert.Null(await browser.SessionUserAsync(cancellationToken));

        await SignInByLinkAsync(browser, "external.refused@example.test", ContinuePath, cancellationToken);
        var resumed = await RedirectAsync(browser, ContinuePath, HttpStatusCode.SeeOther, cancellationToken);
        using var authorized = await GetAsync(browser, resumed, cancellationToken);
        AssertCodeRedirect(authorized, request);
    }

    /// <summary>
    /// A refused sign-in start keeps Continue Authorization mode only when its own form returns
    /// to the resume path; any other return path, and every link start, gets the fixed page alone.
    /// </summary>
    [Fact]
    public async Task ARefusedStartKeepsContinueAuthorizationModeOnlyForTheResumePath()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var issuer = await TestOidcIssuer.StartAsync(cancellationToken);
        await using var host = await StartAsync(cancellationToken, issuer);
        var browser = host.Browser();

        async Task<string> RefusedAsync(string path, string? returnUrl)
        {
            var form = new Dictionary<string, string> { ["__RequestVerificationToken"] = "not-a-token" };
            if (returnUrl is not null)
            {
                form["returnUrl"] = returnUrl;
            }

            using var start = new HttpRequestMessage(HttpMethod.Post, path) { Content = new FormUrlEncodedContent(form) };
            using var refused = await browser.SendAsync(start, cancellationToken);
            Assert.Equal(HttpStatusCode.SeeOther, refused.StatusCode);
            return refused.Headers.Location!.OriginalString;
        }

        Assert.Equal(
            "/users/log-in?reason=external-failed&continue=authorize",
            await RefusedAsync($"/auth/{ExternalSlug}", ContinuePath));
        Assert.Equal(
            "/users/log-in?reason=external-failed&continue=authorize",
            await RefusedAsync("/auth/not-configured", ContinuePath));
        Assert.Equal("/users/log-in?reason=external-failed", await RefusedAsync($"/auth/{ExternalSlug}", "/collection"));
        Assert.Equal("/users/log-in?reason=external-failed", await RefusedAsync($"/auth/{ExternalSlug}", null));
        Assert.Equal(
            "/users/log-in?reason=external-failed",
            await RefusedAsync($"/auth/{ExternalSlug}", ContinuePath + "?x=1"));
        Assert.Equal(
            "/users/settings?reason=external-link-failed",
            await RefusedAsync($"/auth/{ExternalSlug}/link", ContinuePath));

        // The action query keeps the mode by itself, for a sign-in start only and only exactly.
        Assert.Equal(
            "/users/log-in?reason=external-failed&continue=authorize",
            await RefusedAsync($"/auth/{ExternalSlug}?continue=authorize", null));
        Assert.Equal(
            "/users/log-in?reason=external-failed&continue=authorize",
            await RefusedAsync("/auth/not-configured?continue=authorize", "/collection"));
        Assert.Equal(
            "/users/log-in?reason=external-failed",
            await RefusedAsync($"/auth/{ExternalSlug}?continue=other", null));
        Assert.Equal(
            "/users/settings?reason=external-link-failed",
            await RefusedAsync($"/auth/{ExternalSlug}/link?continue=authorize", null));
    }

    /// <summary>
    /// The <c>continue=authorize</c> action query never changes where a successful sign-in
    /// returns: the form's <c>returnUrl</c> alone decides that.
    /// </summary>
    [Fact]
    public async Task TheContinueQueryDoesNotChangeASuccessfulSignInsReturnPath()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var issuer = await TestOidcIssuer.StartAsync(cancellationToken);
        issuer.Email = "external.query@example.test";
        await using var host = await StartAsync(cancellationToken, issuer);
        var browser = host.Browser();

        var upstream = await StartExternalSignInAsync(browser, "/collection", cancellationToken, "?continue=authorize");
        string callback;
        using (var provider = await host.Upstream.GetAsync(upstream, cancellationToken))
        {
            callback = provider.Headers.Location!.PathAndQuery;
        }

        var complete = await RedirectAsync(browser, callback, HttpStatusCode.Found, cancellationToken);
        Assert.Equal("/collection", await RedirectAsync(browser, complete, HttpStatusCode.Found, cancellationToken));
        Assert.NotNull(await browser.SessionUserAsync(cancellationToken));
    }

    private static async Task<Uri> StartExternalSignInAsync(
        AccountBrowser browser,
        string returnUrl,
        CancellationToken cancellationToken,
        string query = "")
    {
        await browser.FetchAntiforgeryAsync(cancellationToken);
        using var start = new HttpRequestMessage(HttpMethod.Post, $"/auth/{ExternalSlug}{query}")
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = browser.AntiforgeryToken!,
                ["returnUrl"] = returnUrl
            })
        };
        using var started = await browser.SendAsync(start, cancellationToken);
        Assert.Equal(HttpStatusCode.Found, started.StatusCode);
        return started.Headers.Location!;
    }

    private static async Task<HttpResponseMessage> GetAsync(AccountBrowser browser, string pathAndQuery, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, pathAndQuery);
        return await browser.SendAsync(request, cancellationToken);
    }

    private static async Task<string> RedirectAsync(
        AccountBrowser browser,
        string pathAndQuery,
        HttpStatusCode status,
        CancellationToken cancellationToken)
    {
        using var response = await GetAsync(browser, pathAndQuery, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        Assert.True(response.StatusCode == status, $"{pathAndQuery} returned {(int)response.StatusCode}: {body}");
        return response.Headers.Location!.OriginalString;
    }

    /// <summary>Requests a link with <paramref name="returnUrl"/> and consumes it; returns the sign-in <c>next</c>.</summary>
    private async Task<string> SignInByLinkAsync(
        AccountBrowser browser,
        string email,
        string returnUrl,
        CancellationToken cancellationToken)
    {
        await browser.FetchAntiforgeryAsync(cancellationToken);
        using (var access = await browser.RequestAccessAsync(email, cancellationToken, returnUrl))
        {
            Assert.Equal(HttpStatusCode.Accepted, access.StatusCode);
        }

        using var consumed = await browser.ConsumeAsync(_mailer.LatestToken(email), cancellationToken);
        var body = await consumed.Content.ReadAsStringAsync(cancellationToken);
        Assert.True(consumed.StatusCode == HttpStatusCode.OK, $"consume returned {(int)consumed.StatusCode}: {body}");
        using var signIn = JsonDocument.Parse(body);
        browser.ExpectedUser = signIn.RootElement.GetProperty("userId").GetGuid();
        await browser.FetchAntiforgeryAsync(cancellationToken);
        return signIn.RootElement.GetProperty("next").GetString()!;
    }

    /// <summary>A sign-in from the "Continue authorization" page after the browser was signed out.</summary>
    private async Task<Guid> SignInAgainAsync(AccountBrowser browser, string email, CancellationToken cancellationToken)
    {
        browser.ExpectedUser = null;
        Assert.Equal(ContinuePath, await SignInByLinkAsync(browser, email, ContinuePath, cancellationToken));
        return browser.ExpectedUser!.Value;
    }

    private static async Task<string> ResumeLocationAsync(
        AccountBrowser browser,
        ProviderAuthorizationRequest request,
        CancellationToken cancellationToken)
    {
        var resumed = await RedirectAsync(browser, ContinuePath, HttpStatusCode.SeeOther, cancellationToken);
        Assert.StartsWith(request.Path + "?", resumed, StringComparison.Ordinal);
        Assert.DoesNotContain("prompt=", resumed, StringComparison.Ordinal);
        Assert.DoesNotContain("max_age=", resumed, StringComparison.Ordinal);
        return await RedirectAsync(browser, resumed, HttpStatusCode.Redirect, cancellationToken);
    }

    private static async Task<string> ResumeAsync(
        AccountBrowser browser,
        ProviderAuthorizationRequest request,
        CancellationToken cancellationToken)
    {
        return AssertCodeRedirectLocation(await ResumeLocationAsync(browser, request, cancellationToken), request);
    }

    private static Dictionary<string, Microsoft.Extensions.Primitives.StringValues> AssertClientRedirect(
        HttpResponseMessage response,
        ProviderAuthorizationRequest request)
    {
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var location = response.Headers.Location!.ToString();
        Assert.StartsWith(request.RedirectUri + "?", location, StringComparison.Ordinal);
        var query = QueryHelpers.ParseQuery(new Uri(location).Query);
        Assert.Equal(request.State, query[Parameters.State].ToString());
        return query;
    }

    private static string AssertCodeRedirect(HttpResponseMessage response, ProviderAuthorizationRequest request)
    {
        var query = AssertClientRedirect(response, request);
        Assert.False(query.ContainsKey(Parameters.Error), query.GetValueOrDefault(Parameters.Error).ToString());
        return query[Parameters.Code].ToString();
    }

    private static string AssertCodeRedirectLocation(string location, ProviderAuthorizationRequest request)
    {
        Assert.StartsWith(request.RedirectUri + "?", location, StringComparison.Ordinal);
        var query = QueryHelpers.ParseQuery(new Uri(location).Query);
        Assert.Equal(request.State, query[Parameters.State].ToString());
        Assert.False(query.ContainsKey(Parameters.Error));
        return query[Parameters.Code].ToString();
    }

    private static void AssertAuthorizationHeaders(HttpResponseMessage response)
    {
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        Assert.Equal("frame-ancestors 'none'", Assert.Single(response.Headers.GetValues("Content-Security-Policy")));
        Assert.Equal("no-referrer", Assert.Single(response.Headers.GetValues("Referrer-Policy")));
        Assert.Equal("nosniff", Assert.Single(response.Headers.GetValues("X-Content-Type-Options")));
    }

    private static void AssertContinuationCookie(SetCookieHeaderValue? cookie)
    {
        Assert.NotNull(cookie);
        Assert.True(cookie.HttpOnly);
        Assert.Equal(Microsoft.Net.Http.Headers.SameSiteMode.Lax, cookie.SameSite);
        Assert.Equal(ContinuePath, cookie.Path.ToString());
        Assert.False(cookie.Secure);
        Assert.True(cookie.Domain.Length == 0);
        Assert.Equal(TimeSpan.FromMinutes(15), cookie.MaxAge);
        SetCookies.AssertNotRawKey(cookie.Value.ToString());
    }

    private static void AssertCleared(SetCookieHeaderValue? cookie)
    {
        Assert.NotNull(cookie);
        Assert.Equal(0, cookie.Value.Length);
        Assert.True(cookie.Expires is { } expires && expires < DateTimeOffset.UtcNow);
    }

    /// <summary>The local error page: <c>400</c> HTML with fixed copy, no redirect, and nothing from the request.</summary>
    private static async Task<string> AssertErrorPageAsync(
        HttpResponseMessage response,
        string title,
        params string[] notReflected)
    {
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.True(response.StatusCode == HttpStatusCode.BadRequest, $"Expected 400, got {(int)response.StatusCode}: {body}");
        Assert.Null(response.Headers.Location);
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
        AssertAuthorizationHeaders(response);
        Assert.Contains($"<h1>{title}</h1>", body, StringComparison.Ordinal);
        Assert.Contains("<main>", body, StringComparison.Ordinal);
        Assert.Contains("<html lang=\"en\">", body, StringComparison.Ordinal);
        foreach (var value in notReflected)
        {
            Assert.DoesNotContain(value, body, StringComparison.Ordinal);
        }

        return body;
    }

    private static string[] Scopes(string accessToken)
    {
        var claim = ProviderFlowTestSupport.DecodePayload(accessToken).GetProperty("scope");
        var values = claim.ValueKind == JsonValueKind.Array
            ? claim.EnumerateArray().Select(static value => value.GetString()!).ToArray()
            : claim.GetString()!.Split(' ');
        return [.. values.Order(StringComparer.Ordinal)];
    }

    private Task<T> ScalarAsync<T>(string sql, CancellationToken cancellationToken)
    {
        return fixture.ScalarTargetAdminAsync<T>(sql, cancellationToken);
    }

    private async Task<AuthorizationHost> StartAsync(CancellationToken cancellationToken, TestOidcIssuer? issuer = null)
    {
        await fixture.ResetAsync(LegacySchemaVariant.Absent, cancellationToken);
        await fixture.MigrateAsync(cancellationToken);
        await ProviderFlowTestSupport.RegisterDocumentationClientAsync(fixture, cancellationToken);

        var settings = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["Target:Platform:ReadinessPollInterval"] = "00:00:00.100"
        };
        if (issuer is not null)
        {
            foreach (var (key, value) in issuer.Settings(ExternalSlug, "Test Provider"))
            {
                settings[key] = value;
            }
        }

        var factory = new TargetWebApplicationFactory(
            fixture.TargetWebConnectionString,
            settings,
            builder =>
            {
                builder.UseEnvironment(Environments.Development);
                builder.ConfigureLogging(logging => logging.AddProvider(_logs));
                builder.ConfigureTestServices(services =>
                {
                    services.AddSingleton<IAccountMailer>(_mailer);
                    services.AddSingleton<TimeProvider>(_clock);
                });
            });
        var client = factory.CreateRawClient();
        await AccountTestHosts.WaitUntilReadyAsync(client, cancellationToken);
        var upstream = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
        return new AuthorizationHost(factory, client, upstream);
    }

    private sealed class AuthorizationHost(TargetWebApplicationFactory factory, HttpClient client, HttpClient upstream) : IAsyncDisposable
    {
        public HttpClient Client => client;

        public HttpClient Upstream => upstream;

        public AccountBrowser Browser() => new(client);

        public async ValueTask DisposeAsync()
        {
            upstream.Dispose();
            client.Dispose();
            await factory.DisposeAsync();
        }
    }
}
