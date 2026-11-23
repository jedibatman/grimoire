using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Features.Accounts.Internal.Access;
using Grimoire.Server.Features.Accounts.Internal.Persistence;
using Grimoire.Server.Features.Accounts.Internal.Provider;
using Grimoire.Server.Features.Accounts.Internal.Sessions;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Grimoire.Server.IntegrationTests.Accounts.Provider;

/// <summary>
/// The provider rows of the design's security table that Tasks 6.1 and 6.3 own:
/// discovery and JWKS, ID-token verification, forged and substituted bearer tokens,
/// code and PKCE misuse, revocation, deletion, password replacement, demotion, the fixed
/// refresh ceiling, pruning with reuse detection, and the credential-row reset.
/// </summary>
[Collection(AccountsProviderPostgreSqlTestGroup.Name)]
public sealed class ProviderTokenPostgreSqlTests(PostgreSqlFixture fixture)
{
    private const string Issuer = "http://localhost:4100/";

    /// <summary>
    /// The whole discovery document, pinned. Members beyond Decision 12's list are
    /// OpenIddict's, and each describes real behavior: no PAR, no mTLS-bound tokens, no
    /// claims or request objects, and <c>iss</c> on authorization responses.
    /// </summary>
    private const string ExpectedDiscovery = """
        {
          "issuer": "http://localhost:4100/",
          "authorization_endpoint": "http://localhost:4100/openid/authorize",
          "token_endpoint": "http://localhost:4100/oauth/token",
          "introspection_endpoint": "http://localhost:4100/oauth/introspect",
          "revocation_endpoint": "http://localhost:4100/oauth/revoke",
          "userinfo_endpoint": "http://localhost:4100/openid/userinfo",
          "jwks_uri": "http://localhost:4100/openid/jwks",
          "grant_types_supported": ["authorization_code", "refresh_token"],
          "response_types_supported": ["code"],
          "response_modes_supported": ["query"],
          "scopes_supported": ["openid", "profile", "email", "cards:read", "cards:write", "catalog:read", "catalog:admin"],
          "claims_supported": ["sub", "email", "email_verified", "preferred_username"],
          "id_token_signing_alg_values_supported": ["RS512"],
          "code_challenge_methods_supported": ["S256"],
          "subject_types_supported": ["public"],
          "prompt_values_supported": ["login", "none"],
          "token_endpoint_auth_methods_supported": ["none", "client_secret_basic", "client_secret_post"],
          "introspection_endpoint_auth_methods_supported": ["client_secret_basic", "client_secret_post"],
          "revocation_endpoint_auth_methods_supported": ["none", "client_secret_basic", "client_secret_post"],
          "claims_parameter_supported": false,
          "request_parameter_supported": false,
          "request_uri_parameter_supported": false,
          "require_pushed_authorization_requests": false,
          "tls_client_certificate_bound_access_tokens": false,
          "authorization_response_iss_parameter_supported": true
        }
        """;

    [Fact]
    public async Task DiscoveryMatchesThePinnedDocumentAndTheScopeTableStaysEmpty()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ProviderTestHost.StartAsync(fixture, cancellationToken);

        using var response = await host.Client.GetAsync(ProviderDefaults.ConfigurationPath, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(Normalize(ExpectedDiscovery), Normalize(body));

        // The seven scopes live in server options only (design Decision 12).
        Assert.Equal(0L, await fixture.ScalarTargetAdminAsync<long>(
            "SELECT count(*) FROM grimoire_identity.openiddict_scopes;",
            cancellationToken));
    }

    [Fact]
    public async Task IdTokenVerifiesThroughJwksAgainstIssuerAudienceNonceAndAccessTokenHash()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ProviderTestHost.StartAsync(fixture, cancellationToken);
        host.Session.UserId = await ProviderFlowTestSupport.CreateUserAsync(fixture, "verify@example.test", cancellationToken);
        var request = ProviderAuthorizationRequest.ForDocumentationClient();
        var tokens = await ProviderFlowTestSupport.RunAuthorizationCodeFlowAsync(host.Client, request, cancellationToken);

        var keys = await ReadJsonWebKeysAsync(host, cancellationToken);
        var result = await new JsonWebTokenHandler().ValidateTokenAsync(tokens.IdToken, new TokenValidationParameters
        {
            ValidIssuer = Issuer,
            ValidAudience = ProviderFlowTestSupport.DocumentationClientId,
            IssuerSigningKeys = keys.GetSigningKeys(),
            ValidAlgorithms = [SecurityAlgorithms.RsaSha512],
            RequireExpirationTime = true,
            RequireSignedTokens = true
        });
        Assert.True(result.IsValid, result.Exception?.Message);

        var payload = ProviderFlowTestSupport.DecodePayload(tokens.IdToken!);
        Assert.Equal(request.Nonce, payload.GetProperty("nonce").GetString());
        Assert.Equal(host.Session.UserId.ToString(), payload.GetProperty("sub").GetString());
        Assert.Equal(3600, payload.GetProperty("exp").GetInt64() - payload.GetProperty("iat").GetInt64());
        Assert.True(payload.TryGetProperty("auth_time", out _));

        // at_hash: the left half of the SHA-512 of the access token, for RS512.
        var hash = SHA512.HashData(Encoding.ASCII.GetBytes(tokens.AccessToken));
        Assert.Equal(
            Base64UrlEncoder.Encode(hash[..(hash.Length / 2)]),
            payload.GetProperty("at_hash").GetString());
    }

    [Fact]
    public async Task ForgedSubstitutedOrIdTokensAreRejectedAsBearerTokens()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ProviderTestHost.StartAsync(fixture, cancellationToken);
        var userId = await ProviderFlowTestSupport.CreateUserAsync(fixture, "forge@example.test", cancellationToken);
        var tokens = await host.SignInAsync(userId, cancellationToken);
        Assert.Equal(HttpStatusCode.OK, await host.UserInfoStatusAsync(tokens.AccessToken, cancellationToken));

        var parts = tokens.AccessToken.Split('.');
        var kid = ProviderFlowTestSupport.DecodeHeader(tokens.AccessToken).GetProperty("kid").GetString()!;
        var jwks = await ReadJsonWebKeysAsync(host, cancellationToken);
        var modulus = Base64UrlEncoder.DecodeBytes(Assert.Single(jwks.Keys).N);

        string Header(string algorithm) => Base64UrlEncoder.Encode(
            $$"""{"alg":"{{algorithm}}","typ":"at+jwt","kid":"{{kid}}"}""");

        var noneToken = $"{Header("none")}.{parts[1]}.";

        var hsInput = $"{Header("HS256")}.{parts[1]}";
        var hsToken = $"{hsInput}.{Base64UrlEncoder.Encode(HMACSHA256.HashData(modulus, Encoding.ASCII.GetBytes(hsInput)))}";

        using var otherKey = RSA.Create(3072);
        var wrongKeyInput = $"{Header("RS512")}.{parts[1]}";
        var wrongKeyToken = $"{wrongKeyInput}.{Base64UrlEncoder.Encode(otherKey.SignData(
            Encoding.ASCII.GetBytes(wrongKeyInput), HashAlgorithmName.SHA512, RSASignaturePadding.Pkcs1))}";

        var payload = JsonNode.Parse(Base64UrlEncoder.Decode(parts[1]))!.AsObject();
        payload["sub"] = Guid.NewGuid().ToString();
        var modifiedToken = $"{parts[0]}.{Base64UrlEncoder.Encode(payload.ToJsonString())}.{parts[2]}";

        foreach (var forged in new[] { noneToken, hsToken, wrongKeyToken, modifiedToken, tokens.IdToken! })
        {
            Assert.Equal(HttpStatusCode.Unauthorized, await host.UserInfoStatusAsync(forged, cancellationToken));
        }
    }

    [Fact]
    public async Task CodeAndPkceMisuseIsRefused()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ProviderTestHost.StartAsync(fixture, cancellationToken);
        host.Session.UserId = await ProviderFlowTestSupport.CreateUserAsync(fixture, "pkce@example.test", cancellationToken);

        // PKCE is required, and only S256: a missing or plain challenge is refused, and no
        // code is ever issued.
        foreach (var request in new[]
        {
            ProviderAuthorizationRequest.ForDocumentationClient() with { CodeChallengeMethod = CodeChallengeMethods.Plain },
            ProviderAuthorizationRequest.ForDocumentationClient() with
            {
                Pkce = new PkcePair("unused", null!),
                CodeChallengeMethod = null
            }
        })
        {
            using var response = await host.Client.GetAsync(request.ToUri(), cancellationToken);
            if (response.Headers.Location is { } location)
            {
                var query = QueryHelpers.ParseQuery(location.Query);
                Assert.Equal(Errors.InvalidRequest, query[Parameters.Error].ToString());
                Assert.False(query.ContainsKey(Parameters.Code));
            }
            else
            {
                Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            }
        }

        // Each misuse at the token endpoint, on a fresh code, issues nothing.
        async Task AssertRefusedAsync(Func<ProviderAuthorizationRequest, string, Dictionary<string, string?>> form)
        {
            var request = ProviderAuthorizationRequest.ForDocumentationClient();
            var code = await ProviderFlowTestSupport.AuthorizeAsync(host.Client, request, cancellationToken);
            using var response = await ProviderFlowTestSupport.PostFormAsync(
                host.Client, ProviderDefaults.TokenPath, form(request, code), cancellationToken);
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            Assert.True(
                response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized,
                $"{(int)response.StatusCode}: {body}");
            Assert.DoesNotContain(Parameters.AccessToken, body, StringComparison.Ordinal);
        }

        Dictionary<string, string?> Redeem(ProviderAuthorizationRequest request, string code) => new()
        {
            [Parameters.GrantType] = GrantTypes.AuthorizationCode,
            [Parameters.ClientId] = request.ClientId,
            [Parameters.Code] = code,
            [Parameters.RedirectUri] = request.RedirectUri,
            [Parameters.CodeVerifier] = request.Pkce.Verifier
        };

        await AssertRefusedAsync((request, code) => new(Redeem(request, code)) { [Parameters.CodeVerifier] = PkcePair.Create().Verifier });
        await AssertRefusedAsync((request, code) => new(Redeem(request, code)) { [Parameters.CodeVerifier] = null });
        await AssertRefusedAsync((request, code) => new(Redeem(request, code))
        {
            [Parameters.RedirectUri] = "http://localhost:4100/api/docs/other"
        });
        await AssertRefusedAsync((request, code) => new(Redeem(request, code)) { [Parameters.ClientId] = "unknown-client" });

        // A reused code is refused, and its first redemption's tokens are revoked.
        var reused = ProviderAuthorizationRequest.ForDocumentationClient();
        var reusedCode = await ProviderFlowTestSupport.AuthorizeAsync(host.Client, reused, cancellationToken);
        ProviderTokens first;
        using (var redeemed = await ProviderFlowTestSupport.RedeemCodeAsync(host.Client, reused, reusedCode, cancellationToken))
        {
            first = await ProviderFlowTestSupport.ReadTokensAsync(redeemed, cancellationToken);
        }

        using (var again = await ProviderFlowTestSupport.RedeemCodeAsync(host.Client, reused, reusedCode, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.BadRequest, again.StatusCode);
        }

        Assert.Equal(HttpStatusCode.Unauthorized, await host.UserInfoStatusAsync(first.AccessToken, cancellationToken));
        using var refresh = await host.RefreshAsync(first.RefreshToken!, cancellationToken);
        Assert.Equal(HttpStatusCode.BadRequest, refresh.StatusCode);
    }

    [Fact]
    public async Task RevocationEndsTheRefreshAndAccessTokenAtOnce()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ProviderTestHost.StartAsync(fixture, cancellationToken);
        var userId = await ProviderFlowTestSupport.CreateUserAsync(fixture, "revoke@example.test", cancellationToken);
        var tokens = await host.SignInAsync(userId, cancellationToken);

        foreach (var token in new[] { tokens.RefreshToken!, tokens.AccessToken })
        {
            using var response = await ProviderFlowTestSupport.PostFormAsync(
                host.Client,
                ProviderDefaults.RevocationPath,
                new Dictionary<string, string?>
                {
                    [Parameters.Token] = token,
                    [Parameters.ClientId] = ProviderFlowTestSupport.DocumentationClientId
                },
                cancellationToken);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        using var refresh = await host.RefreshAsync(tokens.RefreshToken!, cancellationToken);
        Assert.Equal(HttpStatusCode.BadRequest, refresh.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, await host.UserInfoStatusAsync(tokens.AccessToken, cancellationToken));
    }

    [Fact]
    public async Task DeletedUsersTokensStopWorking()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ProviderTestHost.StartAsync(fixture, cancellationToken);
        var userId = await ProviderFlowTestSupport.CreateUserAsync(fixture, "deleted@example.test", cancellationToken);
        var tokens = await host.SignInAsync(userId, cancellationToken);

        await fixture.ExecuteTargetAdminAsync($"DELETE FROM public.users WHERE id = '{userId}';", cancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, await host.UserInfoStatusAsync(tokens.AccessToken, cancellationToken));
        using var refresh = await host.RefreshAsync(tokens.RefreshToken!, cancellationToken);
        Assert.Equal(HttpStatusCode.BadRequest, refresh.StatusCode);
        Assert.Equal(Errors.InvalidGrant, JsonElement.Parse(await refresh.Content.ReadAsStringAsync(cancellationToken))
            .GetProperty("error").GetString());
    }

    /// <summary>
    /// The contract password replacement calls: it joins the caller's transaction, so a
    /// rollback leaves every token working and a commit ends them all at once.
    /// </summary>
    [Fact]
    public async Task RevocationContractEndsEveryProviderTokenWithTheCallersTransaction()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ProviderTestHost.StartAsync(fixture, cancellationToken);
        var userId = await ProviderFlowTestSupport.CreateUserAsync(fixture, "replaced@example.test", cancellationToken);
        var other = await ProviderFlowTestSupport.CreateUserAsync(fixture, "bystander@example.test", cancellationToken);
        var tokens = await host.SignInAsync(userId, cancellationToken);
        var otherTokens = await host.SignInAsync(other, cancellationToken);

        await RevokeAsync(commit: false);
        Assert.Equal(HttpStatusCode.OK, await host.UserInfoStatusAsync(tokens.AccessToken, cancellationToken));

        await RevokeAsync(commit: true);
        Assert.Equal(HttpStatusCode.Unauthorized, await host.UserInfoStatusAsync(tokens.AccessToken, cancellationToken));
        using (var refresh = await host.RefreshAsync(tokens.RefreshToken!, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.BadRequest, refresh.StatusCode);
        }

        // Another user's tokens are untouched.
        Assert.Equal(HttpStatusCode.OK, await host.UserInfoStatusAsync(otherTokens.AccessToken, cancellationToken));
        using (var refresh = await host.RefreshAsync(otherTokens.RefreshToken!, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, refresh.StatusCode);
        }

        async Task RevokeAsync(bool commit)
        {
            await using var scope = host.Services.CreateAsyncScope();
            var contexts = scope.ServiceProvider.GetRequiredService<IDbContextFactory<AccountsDbContext>>();
            await using var db = await contexts.CreateDbContextAsync(cancellationToken);
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            await scope.ServiceProvider.GetRequiredService<IAccountRevocation>().RevokeAllAsync(db, userId, cancellationToken);
            if (commit)
            {
                await transaction.CommitAsync(cancellationToken);
            }
            else
            {
                await transaction.RollbackAsync(cancellationToken);
            }
        }
    }

    [Fact]
    public async Task RefreshAfterDemotionDropsCatalogAdmin()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ProviderTestHost.StartAsync(fixture, cancellationToken);
        var userId = await ProviderFlowTestSupport.CreateUserAsync(
            fixture, "admin@example.test", cancellationToken, administrator: true);
        var tokens = await host.SignInAsync(userId, cancellationToken, "openid cards:read catalog:admin");
        Assert.Contains(ApiScopes.CatalogAdmin, tokens.Scope!.Split(' '));

        await fixture.ExecuteTargetAdminAsync($"UPDATE public.users SET is_admin = false WHERE id = '{userId}';", cancellationToken);

        using var refreshed = await host.RefreshAsync(tokens.RefreshToken!, cancellationToken);
        var rotated = await ProviderFlowTestSupport.ReadTokensAsync(refreshed, cancellationToken);
        Assert.Equal(["cards:read", "openid"], rotated.Scope!.Split(' ').Order(StringComparer.Ordinal));
        Assert.DoesNotContain(ApiScopes.CatalogAdmin, AccessTokenScopes(rotated.AccessToken));
    }

    [Fact]
    public async Task RotationNeverExtendsTheRefreshCeiling()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ProviderTestHost.StartAsync(fixture, cancellationToken);
        var userId = await ProviderFlowTestSupport.CreateUserAsync(fixture, "ceiling@example.test", cancellationToken);
        var tokens = await host.SignInAsync(userId, cancellationToken);

        host.Clock.Offset += TimeSpan.FromDays(7);
        var second = await RefreshOkAsync(tokens.RefreshToken!);
        host.Clock.Offset += TimeSpan.FromDays(6);
        var third = await RefreshOkAsync(second.RefreshToken!);

        // Fourteen days after the first refresh token, the rotated one has expired too.
        host.Clock.Offset += TimeSpan.FromDays(1) + TimeSpan.FromMinutes(1);
        using var expired = await host.RefreshAsync(third.RefreshToken!, cancellationToken);
        Assert.Equal(HttpStatusCode.BadRequest, expired.StatusCode);

        async Task<ProviderTokens> RefreshOkAsync(string refreshToken)
        {
            using var response = await host.RefreshAsync(refreshToken, cancellationToken);
            return await ProviderFlowTestSupport.ReadTokensAsync(response, cancellationToken);
        }
    }

    /// <summary>
    /// Pruning keeps a redeemed refresh token for <c>max(refresh lifetime, 14 days)</c>, so
    /// its replay still revokes the authorization; past that age, revoked entries go.
    /// </summary>
    [Fact]
    public async Task RedeemedRefreshTokenReplayedAfterAPruneRunRevokesItsAuthorization()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        // The real authorization endpoint issues the code, behind a magic-link sign-in.
        await using var host = await ProviderTestHost.StartAsync(fixture, cancellationToken, stubAuthorization: false);
        var (_, userId, _, tokens) = await host.SignInThroughBrowserAsync(
            "prune@example.test",
            ProviderAuthorizationRequest.ForDocumentationClient(),
            cancellationToken);
        ProviderTokens rotated;
        using (var refreshed = await host.RefreshAsync(tokens.RefreshToken!, cancellationToken))
        {
            rotated = await ProviderFlowTestSupport.ReadTokensAsync(refreshed, cancellationToken);
        }

        var pruning = host.Services.GetServices<IHostedService>().OfType<AccountsPruningService>().Single();
        host.Clock.Offset += TimeSpan.FromDays(13);
        await pruning.PruneOnceAsync(cancellationToken);
        Assert.Equal(1L, await CountAsync("\"Status\" = 'redeemed' AND \"Type\" LIKE '%refresh_token'"));

        using (var replay = await host.RefreshAsync(tokens.RefreshToken!, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.BadRequest, replay.StatusCode);
        }

        using (var rotatedRefresh = await host.RefreshAsync(rotated.RefreshToken!, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.BadRequest, rotatedRefresh.StatusCode);
        }

        host.Clock.Offset += TimeSpan.FromDays(2);
        await pruning.PruneOnceAsync(cancellationToken);
        Assert.Equal(0L, await CountAsync("true"));
        Assert.Equal(0L, await fixture.ScalarTargetAdminAsync<long>(
            $"SELECT count(*) FROM grimoire_identity.openiddict_authorizations WHERE \"Subject\" = '{userId}';",
            cancellationToken));
        var pruned = host.Logs.Entries.Last(static entry => entry.EventId.Id == 1420);
        Assert.True(Convert.ToInt64(pruned.Properties["tokens"], System.Globalization.CultureInfo.InvariantCulture) > 0);

        Task<long> CountAsync(string condition) => fixture.ScalarTargetAdminAsync<long>(
            $"SELECT count(*) FROM grimoire_identity.openiddict_tokens WHERE \"Subject\" = '{userId}' AND {condition};",
            cancellationToken);
    }

    /// <summary>
    /// A bearer token is read only from the <c>Authorization</c> header, on <c>/api/v1</c>
    /// and on UserInfo. The same valid token in the query string or a form body is no
    /// token at all: the <c>401</c> envelope on <c>/api/v1</c>, the bare challenge on UserInfo.
    /// </summary>
    [Fact]
    public async Task AccessTokensAreReadOnlyFromTheAuthorizationHeader()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ProviderTestHost.StartAsync(fixture, cancellationToken, startupFilter: new BearerPolicyProbes());
        var userId = await ProviderFlowTestSupport.CreateUserAsync(fixture, "header.only@example.test", cancellationToken);
        var tokens = await host.SignInAsync(userId, cancellationToken);
        var probe = BearerPolicyProbes.ApiScope(ApiScopes.CardsRead);
        var query = "?" + Parameters.AccessToken + "=" + Uri.EscapeDataString(tokens.AccessToken);
        var form = new Dictionary<string, string?> { [Parameters.AccessToken] = tokens.AccessToken };

        // The header is accepted, for contrast.
        using (var header = new HttpRequestMessage(HttpMethod.Get, probe))
        {
            header.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", tokens.AccessToken);
            using var accepted = await host.Client.SendAsync(header, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        }

        Assert.Equal(HttpStatusCode.OK, await host.UserInfoStatusAsync(tokens.AccessToken, cancellationToken));

        using (var fromQuery = await host.Client.GetAsync(probe + query, cancellationToken))
        {
            await AssertPublicApiInvalidTokenAsync(fromQuery, cancellationToken);
        }

        using (var fromForm = await ProviderFlowTestSupport.PostFormAsync(host.Client, probe, form, cancellationToken))
        {
            await AssertPublicApiInvalidTokenAsync(fromForm, cancellationToken);
        }

        using (var fromQuery = await host.Client.GetAsync(ProviderDefaults.UserInfoPath + query, cancellationToken))
        {
            AssertUserInfoChallenge(fromQuery);
        }

        using (var fromForm = await ProviderFlowTestSupport.PostFormAsync(host.Client, ProviderDefaults.UserInfoPath, form, cancellationToken))
        {
            AssertUserInfoChallenge(fromForm);
        }

        static async Task AssertPublicApiInvalidTokenAsync(HttpResponseMessage response, CancellationToken cancellationToken)
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            Assert.True(response.StatusCode == HttpStatusCode.Unauthorized, $"Expected 401, got {(int)response.StatusCode}: {body}");
            Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
            Assert.Equal(PublicApiFailures.InvalidTokenChallenge, Assert.Single(response.Headers.GetValues("WWW-Authenticate")));
            var errors = Assert.Single(JsonElement.Parse(body).EnumerateObject());
            Assert.Equal("errors", errors.Name);
            var detail = Assert.Single(errors.Value.EnumerateObject());
            Assert.Equal(("detail", PublicApiFailures.InvalidTokenDetail), (detail.Name, detail.Value.GetString()));
        }

        static void AssertUserInfoChallenge(HttpResponseMessage response)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.Equal("Bearer", Assert.Single(response.Headers.GetValues("WWW-Authenticate")));
        }
    }

    /// <summary>The documented local reset: stop web, delete the rows, run migrate, start web.</summary>
    [Fact]
    public async Task CredentialRowResetRejectsTokensIssuedBeforeIt()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        string kid;
        ProviderTokens tokens;
        await using (var before = await ProviderTestHost.StartAsync(fixture, cancellationToken))
        {
            var userId = await ProviderFlowTestSupport.CreateUserAsync(fixture, "reset@example.test", cancellationToken);
            tokens = await before.SignInAsync(userId, cancellationToken);
            kid = Assert.Single((await ReadJsonWebKeysAsync(before, cancellationToken)).Keys).Kid;
        }

        await fixture.ExecuteTargetAdminAsync("DELETE FROM grimoire_identity.credentials;", cancellationToken);
        await fixture.MigrateAsync(cancellationToken);

        await using var after = await ProviderTestHost.StartAsync(fixture, cancellationToken, reset: false);
        Assert.NotEqual(kid, Assert.Single((await ReadJsonWebKeysAsync(after, cancellationToken)).Keys).Kid);
        Assert.Equal(HttpStatusCode.Unauthorized, await after.UserInfoStatusAsync(tokens.AccessToken, cancellationToken));
        using var refresh = await after.RefreshAsync(tokens.RefreshToken!, cancellationToken);
        Assert.Equal(HttpStatusCode.BadRequest, refresh.StatusCode);
    }

    private static async Task<JsonWebKeySet> ReadJsonWebKeysAsync(ProviderTestHost host, CancellationToken cancellationToken)
    {
        using var response = await host.Client.GetAsync(ProviderDefaults.JsonWebKeySetPath, cancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return new JsonWebKeySet(await response.Content.ReadAsStringAsync(cancellationToken));
    }

    private static IEnumerable<string> AccessTokenScopes(string accessToken)
    {
        var claim = ProviderFlowTestSupport.DecodePayload(accessToken).GetProperty("scope");
        return claim.ValueKind == JsonValueKind.Array
            ? claim.EnumerateArray().Select(static value => value.GetString()!)
            : claim.GetString()!.Split(' ');
    }

    /// <summary>Object members and string arrays sorted, so only content is compared.</summary>
    private static string Normalize(string json)
    {
        static JsonNode? Sort(JsonNode? node) => node switch
        {
            JsonObject value => new JsonObject(value
                .OrderBy(static member => member.Key, StringComparer.Ordinal)
                .Select(static member => KeyValuePair.Create(member.Key, Sort(member.Value?.DeepClone())))),
            JsonArray value => new JsonArray([.. value
                .Select(static item => item?.DeepClone())
                .OrderBy(static item => item?.ToJsonString(), StringComparer.Ordinal)]),
            _ => node?.DeepClone()
        };

        return Sort(JsonNode.Parse(json))!.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }
}
