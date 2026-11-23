using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Features.Accounts.Internal.Mail;
using Grimoire.Server.Features.Accounts.Internal.Provider;
using Grimoire.Server.Features.Accounts.Internal.Provider.Authorization;
using Grimoire.Server.Features.Accounts.Internal.Sessions;
using Grimoire.Server.IntegrationTests.Accounts.Provider;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Tokens;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Grimoire.Server.IntegrationTests.Accounts;

/// <summary>
/// Foreign tokens on a database created through <c>migrate</c>: cookies, a magic link,
/// opaque bearer and refresh tokens, and a client this application never issued or
/// registered are each refused, an RS512 ID token signed by a foreign key is never
/// trusted, and every identity flow still works around them.
/// </summary>
[Collection(AccountsPostgreSqlTestGroup.Name)]
public sealed class ForeignTokenRejectionTests(PostgreSqlFixture fixture)
{
    private const string Issuer = "http://localhost:4100/";
    private const string ExternalSlug = "test";
    private const string ExternalLabel = "Test Provider";
    private const string ConfidentialClientId = "foreign-token-confidential";
    private const string ConfidentialRedirect = "http://localhost:4100/test/callback";
    private const string ForeignClientId = "30000000-0000-0000-0000-000000000001";
    private const string ForeignClientSecret = "foreign-client-secret";
    private const string SettingsPath = "/app-api/account/settings";
    private const string LocalePath = "/app-api/account/locale";
    private const string EmailChangesPath = "/app-api/account/email-changes";
    private const string EmailChangeConsumePath = "/app-api/account/email-changes/consume";
    private const string PasswordSessionPath = "/app-api/account/password-sessions";
    private const string PasswordPath = "/app-api/account/password";
    private const string ApprovalConsumePath = "/app-api/account/external-approvals/consume";
    private const string InvalidLinkProblem = "urn:grimoire:problem:invalid-link";

    private const string LinkEmail = "link.reader@example.test";
    private const string ChangedEmail = "link.reader.changed@example.test";
    private const string PasswordEmail = "password.reader@example.test";
    private const string ApprovalEmail = "approval.owner@example.test";

    private static readonly Guid LinkUserId = Guid.Parse("70000000-0000-0000-0000-000000000001");
    private static readonly Guid PasswordUserId = Guid.Parse("70000000-0000-0000-0000-000000000002");
    private static readonly Guid ApprovalUserId = Guid.Parse("70000000-0000-0000-0000-000000000003");

    [Fact]
    public async Task ForeignTokensAreRefusedAndEveryIdentityFlowStillWorks()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var secretVariable = "GRIMOIRE_TEST_FOREIGN_TOKEN_SECRET_" + Guid.NewGuid().ToString("N");
        var confidentialSecret = "confidential-" + Guid.NewGuid().ToString("N");
        Environment.SetEnvironmentVariable(secretVariable, confidentialSecret);
        try
        {
            await using var issuer = await TestOidcIssuer.StartAsync(cancellationToken);
            using var provider = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
            await fixture.ResetAsync(cancellationToken);
            await TargetServices.MigrateAsync(MigrateSettings(secretVariable), cancellationToken);

            var flows = new FlowContext(confidentialSecret, issuer, provider);
            var hostSettings = issuer.Settings(ExternalSlug, ExternalLabel)
                .ToDictionary(static entry => entry.Key, static entry => entry.Value, StringComparer.Ordinal);
            await using var host = await ProviderTestHost.StartAsync(
                fixture,
                cancellationToken,
                settings: hostSettings,
                reset: false,
                stubAuthorization: false,
                startupFilter: new BearerPolicyProbes());
            var artifacts = await SeedAsync(cancellationToken);

            await ForeignCookiesAreAnonymousAsync(host, artifacts, cancellationToken);
            await UnknownMagicLinkIsRefusedAsync(host, artifacts, cancellationToken);
            await ForeignTokensAndClientAreRefusedAsync(host, artifacts, cancellationToken);
            await RunIdentityFlowsAsync(host, flows, artifacts, cancellationToken);
        }
        finally
        {
            Environment.SetEnvironmentVariable(secretVariable, null);
        }
    }

    /// <summary>
    /// Foreign session and remember-me cookies, and a foreign session token presented in
    /// this application's own cookie name, each alone and all together: the browser is
    /// anonymous, session-protected calls are refused, and authorization asks it to sign in.
    /// </summary>
    private static async Task ForeignCookiesAreAnonymousAsync(
        ProviderTestHost host,
        ForeignTokens artifacts,
        CancellationToken cancellationToken)
    {
        var foreignSession = CrossRuntimeArtifacts.PlugSigned(CrossRuntimeArtifacts.SessionTerm(artifacts.SessionToken));
        var foreignRememberMe = CrossRuntimeArtifacts.PlugSigned(CrossRuntimeArtifacts.BinaryTerm(artifacts.SessionToken));
        var targetNamed = CrossRuntimeArtifacts.Base64Url(artifacts.SessionToken);
        Dictionary<string, string>[] cookieSets =
        [
            new() { [CrossRuntimeArtifacts.PhoenixSessionCookie] = foreignSession },
            new() { [CrossRuntimeArtifacts.PhoenixRememberMeCookie] = foreignRememberMe },
            new() { [AccountSessionDefaults.CookieName] = targetNamed },
            new()
            {
                [CrossRuntimeArtifacts.PhoenixSessionCookie] = foreignSession,
                [CrossRuntimeArtifacts.PhoenixRememberMeCookie] = foreignRememberMe,
                [AccountSessionDefaults.CookieName] = targetNamed
            }
        ];

        foreach (var cookies in cookieSets)
        {
            // A fresh browser per request, so a cookie the target clears is still presented next time.
            AccountBrowser Browser()
            {
                var browser = new AccountBrowser(host.Client);
                foreach (var (name, value) in cookies)
                {
                    browser.Cookies[name] = value;
                }

                return browser;
            }

            var names = string.Join(", ", cookies.Keys);
            var status = Browser();
            Assert.Null(await status.SessionUserAsync(cancellationToken));
            Assert.True(status.SessionCookie is null || status.SessionCookie == targetNamed, names);
            foreach (var path in new[] { BearerPolicyProbes.AppApiAuthenticated, SettingsPath })
            {
                using var response = await GetAsync(Browser(), path, cancellationToken);
                Assert.True(response.StatusCode == HttpStatusCode.Unauthorized, $"{path} with {names}: {(int)response.StatusCode}");
                Assert.False(
                    SetCookies.Find(response, AccountSessionDefaults.CookieName) is { } issued && issued.Value.Length > 0,
                    $"{path} with {names} issued a session cookie.");
            }

            var interactive = ProviderAuthorizationRequest.ForDocumentationClient();
            using (var authorize = await GetAsync(Browser(), interactive.ToUri(), cancellationToken))
            {
                Assert.Equal(HttpStatusCode.Redirect, authorize.StatusCode);
                Assert.Equal(AuthorizationEndpoints.SignInLocation, authorize.Headers.Location!.OriginalString);
            }

            var silent = ProviderAuthorizationRequest.ForDocumentationClient() with
            {
                Extra = new Dictionary<string, string> { [Parameters.Prompt] = PromptValues.None }
            };
            using (var authorize = await GetAsync(Browser(), silent.ToUri(), cancellationToken))
            {
                var query = AssertClientRedirect(authorize, silent);
                Assert.Equal(Errors.LoginRequired, query[Parameters.Error].ToString());
                Assert.False(query.ContainsKey(Parameters.Code), names);
            }
        }
    }

    /// <summary>A magic link this application never issued is the uniform invalid link and signs nothing in.</summary>
    private async Task UnknownMagicLinkIsRefusedAsync(
        ProviderTestHost host,
        ForeignTokens artifacts,
        CancellationToken cancellationToken)
    {
        var sessionsBefore = await CountAsync("grimoire_identity.browser_sessions", cancellationToken);
        var browser = new AccountBrowser(host.Client);
        using (var consumed = await browser.ConsumeAsync(artifacts.MagicLinkToken, cancellationToken))
        {
            await AssertProblemAsync(consumed, HttpStatusCode.BadRequest, InvalidLinkProblem);
            Assert.Null(SetCookies.Find(consumed, AccountSessionDefaults.CookieName));
        }

        Assert.Null(browser.SessionCookie);
        Assert.Null(await browser.SessionUserAsync(cancellationToken));
        Assert.Equal(sessionsBefore, await CountAsync("grimoire_identity.browser_sessions", cancellationToken));
    }

    /// <summary>
    /// A foreign opaque access token is no bearer token, a foreign refresh token is no grant,
    /// and a foreign client and its secret are unknown.
    /// </summary>
    private static async Task ForeignTokensAndClientAreRefusedAsync(
        ProviderTestHost host,
        ForeignTokens artifacts,
        CancellationToken cancellationToken)
    {
        await AssertBearerRejectedAsync(host, artifacts.AccessToken, cancellationToken);
        await AssertBearerRejectedAsync(host, artifacts.RefreshToken, cancellationToken);

        using (var refresh = await host.RefreshAsync(artifacts.RefreshToken, cancellationToken))
        {
            await AssertOAuthErrorAsync(refresh, HttpStatusCode.BadRequest, Errors.InvalidGrant);
        }

        using (var foreignClient = await ProviderFlowTestSupport.PostFormAsync(
            host.Client,
            ProviderDefaults.TokenPath,
            new Dictionary<string, string?>
            {
                [Parameters.GrantType] = GrantTypes.RefreshToken,
                [Parameters.RefreshToken] = artifacts.RefreshToken
            },
            cancellationToken,
            message => message.Headers.Authorization = ProviderTestHost.BasicAuthentication(ForeignClientId, ForeignClientSecret)))
        {
            await AssertOAuthErrorAsync(foreignClient, HttpStatusCode.Unauthorized, Errors.InvalidClient);
        }

        var foreignAuthorize = ProviderAuthorizationRequest.ForDocumentationClient() with
        {
            ClientId = ForeignClientId,
            RedirectUri = "http://localhost:4000/callback"
        };
        using (var authorize = await host.Client.GetAsync(foreignAuthorize.ToUri(), cancellationToken))
        {
            // An unknown client gets the local error page, never a redirect.
            Assert.Null(authorize.Headers.Location);
            Assert.Equal("text/html", authorize.Content.Headers.ContentType?.MediaType);
        }
    }

    /// <summary>
    /// Every identity flow: magic-link sign-in, settings, the
    /// email change, the authorization code flow, token, refresh, UserInfo, the foreign
    /// ID token (as a bearer token and as a signed-in <c>id_token_hint</c>), introspection,
    /// revocation, external sign-in and approval consumption, password sign-in and
    /// replacement, one pruning run, and logout.
    /// </summary>
    private static async Task RunIdentityFlowsAsync(
        ProviderTestHost host,
        FlowContext flows,
        ForeignTokens artifacts,
        CancellationToken cancellationToken)
    {
        // Magic-link sign-in, settings, and an email change.
        var browser = new AccountBrowser(host.Client);
        Assert.Equal(LinkUserId, await browser.SignInAsync(host.Mailer, LinkEmail, cancellationToken));
        using (var settings = await GetAsync(browser, SettingsPath, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, settings.StatusCode);
        }

        using (var locale = await SendJsonAsync(browser, HttpMethod.Put, LocalePath, new { locale = "en-GB" }, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.NoContent, locale.StatusCode);
        }

        using (var change = await browser.PostJsonAsync(EmailChangesPath, new { email = ChangedEmail }, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Accepted, change.StatusCode);
        }

        var changeToken = LinkToken(host.Mailer.To(ChangedEmail)[^1], "/users/settings/confirm-email/");
        using (var confirmed = await browser.PostJsonAsync(EmailChangeConsumePath, new { token = changeToken }, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.NoContent, confirmed.StatusCode);
        }

        // The authorization code flow through the real endpoint, then token, UserInfo, and refresh.
        var request = ProviderAuthorizationRequest.ForDocumentationClient();
        var code = await AuthorizeForCodeAsync(browser, request, cancellationToken);
        ProviderTokens tokens;
        using (var redeemed = await ProviderFlowTestSupport.RedeemCodeAsync(host.Client, request, code, cancellationToken))
        {
            tokens = await ProviderFlowTestSupport.ReadTokensAsync(redeemed, cancellationToken);
        }

        Assert.Equal(HttpStatusCode.OK, await host.UserInfoStatusAsync(tokens.AccessToken, cancellationToken));
        Assert.Equal(HttpStatusCode.OK, await ApiProbeStatusAsync(host, tokens.AccessToken, cancellationToken));
        ProviderTokens rotated;
        using (var refreshed = await host.RefreshAsync(tokens.RefreshToken!, cancellationToken))
        {
            rotated = await ProviderFlowTestSupport.ReadTokensAsync(refreshed, cancellationToken);
        }

        // A confidential client's flow and introspection: its own tokens are active, foreign ones are not.
        var confidential = ProviderAuthorizationRequest.ForDocumentationClient("openid cards:read") with
        {
            ClientId = ConfidentialClientId,
            RedirectUri = ConfidentialRedirect
        };
        var confidentialCode = await AuthorizeForCodeAsync(browser, confidential, cancellationToken);
        ProviderTokens confidentialTokens;
        using (var redeemed = await ProviderFlowTestSupport.PostFormAsync(
            host.Client,
            ProviderDefaults.TokenPath,
            new Dictionary<string, string?>
            {
                [Parameters.GrantType] = GrantTypes.AuthorizationCode,
                [Parameters.Code] = confidentialCode,
                [Parameters.RedirectUri] = confidential.RedirectUri,
                [Parameters.CodeVerifier] = confidential.Pkce.Verifier
            },
            cancellationToken,
            flows.AuthenticateConfidentialClient))
        {
            confidentialTokens = await ProviderFlowTestSupport.ReadTokensAsync(redeemed, cancellationToken);
        }

        await ForeignIdTokenIsRejectedAsync(host, browser, LinkUserId, confidentialTokens.IdToken!, cancellationToken);
        Assert.True(await IntrospectAsync(host, flows, confidentialTokens.AccessToken, cancellationToken));
        Assert.False(await IntrospectAsync(host, flows, artifacts.AccessToken, cancellationToken));
        Assert.False(await IntrospectAsync(host, flows, artifacts.RefreshToken, cancellationToken));

        // Revocation ends the rotated refresh token.
        using (var revoked = await ProviderFlowTestSupport.PostFormAsync(
            host.Client,
            ProviderDefaults.RevocationPath,
            new Dictionary<string, string?>
            {
                [Parameters.Token] = rotated.RefreshToken,
                [Parameters.ClientId] = ProviderFlowTestSupport.DocumentationClientId
            },
            cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, revoked.StatusCode);
        }

        using (var afterRevocation = await host.RefreshAsync(rotated.RefreshToken!, cancellationToken))
        {
            await AssertOAuthErrorAsync(afterRevocation, HttpStatusCode.BadRequest, Errors.InvalidGrant);
        }

        // External sign-in for a verified email the target already holds mails an approval;
        // consuming it links the identity and signs the owner in.
        flows.Issuer.Email = ApprovalEmail;
        Assert.Equal(
            "/users/log-in?reason=external-approval-sent",
            await RunExternalSignInAsync(new AccountBrowser(host.Client), flows.Provider, cancellationToken));
        var approver = new AccountBrowser(host.Client);
        await approver.FetchAntiforgeryAsync(cancellationToken);
        var approvalToken = LinkToken(host.Mailer.To(ApprovalEmail)[^1], "/users/external-identities/confirm/");
        using (var approved = await approver.PostJsonAsync(ApprovalConsumePath, new { token = approvalToken }, cancellationToken))
        {
            var body = await approved.Content.ReadAsStringAsync(cancellationToken);
            Assert.True(approved.StatusCode == HttpStatusCode.OK, body);
        }

        Assert.Equal(ApprovalUserId, await approver.SessionUserAsync(cancellationToken));

        // Password sign-in with a stored bcrypt value, then replacement.
        var byPassword = new AccountBrowser(host.Client);
        await byPassword.FetchAntiforgeryAsync(cancellationToken);
        using (var signIn = await byPassword.PostJsonAsync(
            PasswordSessionPath,
            new { email = PasswordEmail, password = PhoenixBcryptVectors.Password, remember = false },
            cancellationToken))
        {
            var body = await signIn.Content.ReadAsStringAsync(cancellationToken);
            Assert.True(signIn.StatusCode == HttpStatusCode.OK, body);
        }

        byPassword.ExpectedUser = PasswordUserId;
        await byPassword.FetchAntiforgeryAsync(cancellationToken);
        const string replacement = "a replacement passphrase";
        using (var replaced = await byPassword.PostJsonAsync(
            PasswordPath,
            new { password = replacement, passwordConfirmation = replacement },
            cancellationToken))
        {
            Assert.Equal(HttpStatusCode.NoContent, replaced.StatusCode);
        }

        // One pruning run, then logout.
        await host.Services.GetServices<IHostedService>().OfType<AccountsPruningService>().Single()
            .PruneOnceAsync(cancellationToken);
        using (var logout = await browser.DeleteSessionAsync(cancellationToken))
        {
            Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        }

        Assert.Null(await browser.SessionUserAsync(cancellationToken));
    }

    /// <summary>
    /// An RS512 ID token signed by a key the target never provisioned, with the target's
    /// own issuer and its active key identifier, built from a genuine ID token issued to
    /// the confidential client. As a bearer token it is rejected. As the
    /// <c>id_token_hint</c> of a signed-in <c>prompt=none</c> documentation-client request it
    /// is never trusted: the genuine token is refused there for its audience, while the
    /// forged copy is discarded as unverifiable and the code is the session's own.
    /// </summary>
    private static async Task ForeignIdTokenIsRejectedAsync(
        ProviderTestHost host,
        AccountBrowser signedIn,
        Guid sessionUserId,
        string genuineIdToken,
        CancellationToken cancellationToken)
    {
        string activeKeyId;
        using (var jwks = await host.Client.GetAsync(ProviderDefaults.JsonWebKeySetPath, cancellationToken))
        {
            activeKeyId = Assert.Single(new JsonWebKeySet(await jwks.Content.ReadAsStringAsync(cancellationToken)).Keys).Kid;
        }

        // The genuine header and payload, byte for byte: only the signing key differs.
        var parts = genuineIdToken.Split('.');
        var header = Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(parts[0]));
        var payload = Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(parts[1]));
        using (var decodedHeader = JsonDocument.Parse(header))
        using (var decodedPayload = JsonDocument.Parse(payload))
        {
            Assert.Equal(SecurityAlgorithms.RsaSha512, decodedHeader.RootElement.GetProperty("alg").GetString());
            Assert.Equal(activeKeyId, decodedHeader.RootElement.GetProperty("kid").GetString());
            Assert.Equal(Issuer, decodedPayload.RootElement.GetProperty("iss").GetString());
        }

        using var foreignKey = RSA.Create(3072);
        var forged = CrossRuntimeArtifacts.SignRs512(foreignKey, header, payload);
        Assert.NotEqual(genuineIdToken, forged);

        // Required by the scenario, but no proof about the signature: the target refuses
        // every ID token as a bearer token, the genuine one included. The signature proof
        // is the id_token_hint comparison below, where the genuine token is validated and
        // refused for its audience while the forged copy is dropped as unverifiable.
        await AssertBearerRejectedAsync(host, forged, cancellationToken);

        ProviderAuthorizationRequest Hinted(string hint) => ProviderAuthorizationRequest.ForDocumentationClient() with
        {
            Extra = new Dictionary<string, string>
            {
                [Parameters.Prompt] = PromptValues.None,
                [Parameters.IdTokenHint] = hint
            }
        };

        int HintRefusals() => host.Logs.Entries.Count(static entry =>
            entry.SearchableText.Contains("identity token used as a hint was issued to a different client", StringComparison.Ordinal));

        // The genuine token was issued to the confidential client, so as a hint on a
        // documentation-client request it is validated and refused, hint-specifically:
        // the local error page, no redirect, and no code.
        Assert.Equal(0, HintRefusals());
        using (var refused = await GetAsync(signedIn, Hinted(genuineIdToken).ToUri(), cancellationToken))
        {
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.Null(refused.Headers.Location);
            Assert.Contains("This Sign-In Request Is Not Valid", await refused.Content.ReadAsStringAsync(cancellationToken), StringComparison.Ordinal);
        }

        Assert.Equal(1, HintRefusals());

        // The same bytes under the foreign signature never validate, so OpenIddict 7.8
        // discards the hint before its audience check: no hint refusal, and the code the
        // signed-in browser gets is the session's. Had the foreign signature been trusted,
        // this request would have been refused exactly as the genuine one was.
        var discarded = Hinted(forged);
        var code = await AuthorizeForCodeAsync(signedIn, discarded, cancellationToken);
        Assert.Equal(1, HintRefusals());
        using var redeemed = await ProviderFlowTestSupport.RedeemCodeAsync(host.Client, discarded, code, cancellationToken);
        var issued = await ProviderFlowTestSupport.ReadTokensAsync(redeemed, cancellationToken);
        Assert.Equal(
            sessionUserId.ToString("D"),
            ProviderFlowTestSupport.DecodePayload(issued.IdToken!).GetProperty("sub").GetString());
    }

    private async Task<ForeignTokens> SeedAsync(CancellationToken cancellationToken)
    {
        await fixture.ExecuteTargetAdminAsync(
            $"""
            INSERT INTO public.users
                (id, email, hashed_password, confirmed_at, is_admin, product_tier, preferred_locale, inserted_at, updated_at)
            VALUES
                ('{LinkUserId}', '{LinkEmail}', NULL, '2026-01-01 00:00:00', false, 'free', 'en-US', '2026-01-01 00:00:00', '2026-01-01 00:00:00'),
                ('{PasswordUserId}', '{PasswordEmail}', '{PhoenixBcryptVectors.PhoenixCost4}', '2026-01-01 00:00:00', false, 'free', 'en-US', '2026-01-01 00:00:00', '2026-01-01 00:00:00'),
                ('{ApprovalUserId}', '{ApprovalEmail}', NULL, '2026-01-01 00:00:00', false, 'free', 'en-US', '2026-01-01 00:00:00', '2026-01-01 00:00:00');
            """,
            cancellationToken);
        return new ForeignTokens(
            CrossRuntimeArtifacts.RandomToken(),
            CrossRuntimeArtifacts.Base64Url(CrossRuntimeArtifacts.RandomToken()),
            CrossRuntimeArtifacts.Base64Url(CrossRuntimeArtifacts.RandomToken()),
            CrossRuntimeArtifacts.Base64Url(CrossRuntimeArtifacts.RandomToken()));
    }

    private Task<long> CountAsync(string table, CancellationToken cancellationToken)
    {
        return fixture.ScalarTargetAdminAsync<long>($"SELECT count(*) FROM {table}", cancellationToken);
    }

    private Dictionary<string, string?> MigrateSettings(string secretVariable)
    {
        var settings = fixture.TargetSettings();
        var prefix = $"Identity:Clients:{ConfidentialClientId}:";
        settings[prefix + "DisplayName"] = "Foreign-token confidential client";
        settings[prefix + "Type"] = "confidential";
        settings[prefix + "SecretVariable"] = secretVariable;
        settings[prefix + "RedirectUris:0"] = "/test/callback";
        settings[prefix + "AllowRefreshTokens"] = "true";
        settings[prefix + "AllowIntrospection"] = "true";
        for (var index = 0; index < ApiScopes.All.Count; index++)
        {
            settings[$"{prefix}Scopes:{index}"] = ApiScopes.All[index];
        }

        return settings;
    }

    private static async Task AssertBearerRejectedAsync(ProviderTestHost host, string token, CancellationToken cancellationToken)
    {
        Assert.Equal(HttpStatusCode.Unauthorized, await host.UserInfoStatusAsync(token, cancellationToken));
        Assert.Equal(HttpStatusCode.Unauthorized, await ApiProbeStatusAsync(host, token, cancellationToken));
    }

    private static async Task<HttpStatusCode> ApiProbeStatusAsync(ProviderTestHost host, string token, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, BearerPolicyProbes.ApiScope(ApiScopes.CardsRead));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await host.Client.SendAsync(request, cancellationToken);
        return response.StatusCode;
    }

    private static async Task<bool> IntrospectAsync(
        ProviderTestHost host,
        FlowContext flows,
        string token,
        CancellationToken cancellationToken)
    {
        using var response = await ProviderFlowTestSupport.PostFormAsync(
            host.Client,
            ProviderDefaults.IntrospectionPath,
            ProviderTestHost.TokenForm(token),
            cancellationToken,
            flows.AuthenticateConfidentialClient);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"introspection returned {(int)response.StatusCode}: {body}");
        return JsonElement.Parse(body).GetProperty("active").GetBoolean();
    }

    private static async Task<string> AuthorizeForCodeAsync(
        AccountBrowser browser,
        ProviderAuthorizationRequest request,
        CancellationToken cancellationToken)
    {
        using var response = await GetAsync(browser, request.ToUri(), cancellationToken);
        var query = AssertClientRedirect(response, request);
        Assert.False(query.ContainsKey(Parameters.Error), query.GetValueOrDefault(Parameters.Error).ToString());
        var code = query[Parameters.Code].ToString();
        Assert.False(string.IsNullOrEmpty(code));
        return code;
    }

    /// <summary>A redirect to the client's registered redirect URI carrying the request's state.</summary>
    private static Dictionary<string, Microsoft.Extensions.Primitives.StringValues> AssertClientRedirect(
        HttpResponseMessage response,
        ProviderAuthorizationRequest request)
    {
        Assert.True(
            response.StatusCode == HttpStatusCode.Redirect,
            $"authorize returned {(int)response.StatusCode} to {response.Headers.Location}");
        var location = response.Headers.Location!;
        Assert.StartsWith(request.RedirectUri + "?", location.ToString(), StringComparison.Ordinal);
        var query = QueryHelpers.ParseQuery(location.Query);
        Assert.Equal(request.State, query[Parameters.State].ToString());
        return query;
    }

    private static async Task<string> RunExternalSignInAsync(
        AccountBrowser browser,
        HttpClient provider,
        CancellationToken cancellationToken)
    {
        await browser.FetchAntiforgeryAsync(cancellationToken);
        Uri authorize;
        using (var start = new HttpRequestMessage(HttpMethod.Post, $"/auth/{ExternalSlug}")
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = browser.AntiforgeryToken!
            })
        })
        using (var started = await browser.SendAsync(start, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Found, started.StatusCode);
            authorize = started.Headers.Location!;
        }

        string callback;
        using (var atProvider = await provider.GetAsync(authorize, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Redirect, atProvider.StatusCode);
            callback = atProvider.Headers.Location!.PathAndQuery;
        }

        var location = await FollowAsync(browser, callback, cancellationToken);
        return location == $"/auth/{ExternalSlug}/complete"
            ? await FollowAsync(browser, location, cancellationToken)
            : location;
    }

    private static async Task<string> FollowAsync(AccountBrowser browser, string path, CancellationToken cancellationToken)
    {
        using var response = await GetAsync(browser, path, cancellationToken);
        Assert.Equal(HttpStatusCode.Found, response.StatusCode);
        return response.Headers.Location!.OriginalString;
    }

    private static async Task<HttpResponseMessage> GetAsync(AccountBrowser browser, string path, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        return await browser.SendAsync(request, cancellationToken);
    }

    private static async Task<HttpResponseMessage> SendJsonAsync(
        AccountBrowser browser,
        HttpMethod method,
        string path,
        object body,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(method, path) { Content = JsonContent.Create(body) };
        request.Headers.Add("X-XSRF-TOKEN", browser.AntiforgeryToken);
        request.Headers.Add("X-Grimoire-Expected-User", browser.ExpectedUser!.Value.ToString("D"));
        return await browser.SendAsync(request, cancellationToken);
    }

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string type)
    {
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.True(response.StatusCode == status, $"Expected {(int)status}, got {(int)response.StatusCode}: {body}");
        Assert.Equal(type, JsonElement.Parse(body).GetProperty("type").GetString());
    }

    private static async Task AssertOAuthErrorAsync(HttpResponseMessage response, HttpStatusCode status, string error)
    {
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.True(response.StatusCode == status, $"Expected {(int)status}, got {(int)response.StatusCode}: {body}");
        Assert.Equal(error, JsonElement.Parse(body).GetProperty(Parameters.Error).GetString());
    }

    /// <summary>The token in the first link carrying <paramref name="marker"/>.</summary>
    private static string LinkToken(AccountMessage message, string marker)
    {
        var start = message.Text.IndexOf(marker, StringComparison.Ordinal);
        Assert.True(start >= 0, $"The message carries no {marker} link.");
        start += marker.Length;
        var end = start;
        while (end < message.Text.Length && (char.IsAsciiLetterOrDigit(message.Text[end]) || message.Text[end] is '-' or '_'))
        {
            end++;
        }

        return message.Text[start..end];
    }

    /// <summary>Tokens this application never issued: random bytes in each token's shape.</summary>
    private sealed record ForeignTokens(
        byte[] SessionToken,
        string MagicLinkToken,
        string AccessToken,
        string RefreshToken);

    private sealed record FlowContext(string ConfidentialSecret, TestOidcIssuer Issuer, HttpClient Provider)
    {
        public void AuthenticateConfidentialClient(HttpRequestMessage message)
        {
            message.Headers.Authorization = ProviderTestHost.BasicAuthentication(ConfidentialClientId, ConfidentialSecret);
        }
    }
}
