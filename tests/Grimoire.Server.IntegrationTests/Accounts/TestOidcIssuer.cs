using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Grimoire.Server.IntegrationTests.Accounts;

/// <summary>
/// An in-process upstream OpenID Connect provider on a loopback Kestrel port, for the
/// upstream rows of the security table (design Decision 9, Task 5.5). It serves
/// discovery, JWKS, an authorization endpoint that answers at once, a token endpoint
/// that checks the client authentication method, PKCE, and single-use codes, and
/// UserInfo. Each property below makes the next exchange misbehave in one way.
/// </summary>
internal sealed class TestOidcIssuer : IAsyncDisposable
{
    public const string ClientId = "grimoire-test-client";

    private readonly WebApplication _app;
    private readonly RsaSecurityKey _key;
    private readonly ConcurrentDictionary<string, Grant> _codes = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, JsonObject> _accessTokens = new(StringComparer.Ordinal);
    private readonly ConcurrentQueue<string> _issued = new();

    private TestOidcIssuer(WebApplication app, RsaSecurityKey key)
    {
        _app = app;
        _key = key;
    }

    public string Authority { get; private set; } = string.Empty;

    /// <summary>A per-issuer secret, so a log scan can look for it.</summary>
    public string ClientSecret { get; } = "client-secret-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(12));

    /// <summary>The method the token endpoint accepts: <c>client_secret_basic</c>, <c>client_secret_post</c>, or <c>none</c>.</summary>
    public string ExpectedClientAuthentication { get; set; } = "client_secret_basic";

    public string Subject { get; set; } = "upstream-subject-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(6));

    public string? Email { get; set; }

    /// <summary>The <c>email_verified</c> value as the provider sends it; <c>null</c> omits it.</summary>
    public object? EmailVerified { get; set; } = true;

    public string? IdTokenIssuerOverride { get; set; }

    /// <summary>The <c>issuer</c> the discovery document advertises instead of <see cref="Authority"/>.</summary>
    public string? DiscoveryIssuerOverride { get; set; }

    /// <summary>Members added to (or replacing) the next ID tokens' payload, such as <c>azp</c> or <c>at_hash</c>.</summary>
    public Dictionary<string, object> ExtraIdTokenClaims { get; } = new(StringComparer.Ordinal);

    /// <summary>Members added to the next UserInfo responses.</summary>
    public Dictionary<string, string> ExtraUserInfoClaims { get; } = new(StringComparer.Ordinal);

    /// <summary>The email UserInfo reports instead of <see cref="Email"/>.</summary>
    public string? UserInfoEmailOverride { get; set; }

    /// <summary>The <c>email_verified</c> UserInfo reports; <c>null</c> omits it.</summary>
    public bool? UserInfoEmailVerified { get; set; }

    public string? AudienceOverride { get; set; }

    public string? NonceOverride { get; set; }

    public bool OmitSubject { get; set; }

    /// <summary>The authorization endpoint answers <c>error=access_denied</c>.</summary>
    public bool DenyAuthorization { get; set; }

    /// <summary>The client authentication methods the token endpoint saw, in order.</summary>
    public ConcurrentQueue<string> TokenClientAuthentications { get; } = new();

    /// <summary>The query of every authorization request, in order.</summary>
    public ConcurrentQueue<IReadOnlyDictionary<string, string>> AuthorizationRequests { get; } = new();

    /// <summary>Every code, access token, and ID token this issuer handed out.</summary>
    public IReadOnlyList<string> IssuedValues => [.. _issued];

    public static async Task<TestOidcIssuer> StartAsync(CancellationToken cancellationToken)
    {
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
        {
            ApplicationName = typeof(TestOidcIssuer).Assembly.GetName().Name,
            EnvironmentName = "Testing",
            ContentRootPath = AppContext.BaseDirectory
        });
        builder.Logging.ClearProviders();
        builder.WebHost.UseKestrel(static kestrel => kestrel.Listen(IPAddress.Loopback, 0));

        var app = builder.Build();
        var key = new RsaSecurityKey(RSA.Create(2048)) { KeyId = "test-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(4)) };
        var issuer = new TestOidcIssuer(app, key);
        app.MapGet("/.well-known/openid-configuration", issuer.Discovery);
        app.MapGet("/jwks", issuer.Keys);
        app.MapGet("/authorize", issuer.Authorize);
        app.MapPost("/token", issuer.TokenAsync);
        app.MapGet("/userinfo", issuer.UserInfo);

        await app.StartAsync(cancellationToken);
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        issuer.Authority = new Uri(address).GetLeftPart(UriPartial.Authority);
        return issuer;
    }

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
        _key.Rsa.Dispose();
    }

    /// <summary>Configuration for a provider at this issuer.</summary>
    public IEnumerable<KeyValuePair<string, string?>> Settings(string slug, string label, string? method = null)
    {
        var prefix = $"Identity:ExternalProviders:{slug}:";
        yield return new($"{prefix}Authority", Authority);
        yield return new($"{prefix}ClientId", ClientId);
        yield return new($"{prefix}Label", label);
        if ((method ?? ExpectedClientAuthentication) != "none")
        {
            yield return new($"{prefix}ClientSecret", ClientSecret);
        }

        if (method is not null)
        {
            yield return new($"{prefix}ClientAuthenticationMethod", method);
        }
    }

    private IResult Discovery()
    {
        return Results.Json(new JsonObject
        {
            ["issuer"] = DiscoveryIssuerOverride ?? Authority,
            ["authorization_endpoint"] = Authority + "/authorize",
            ["token_endpoint"] = Authority + "/token",
            ["userinfo_endpoint"] = Authority + "/userinfo",
            ["jwks_uri"] = Authority + "/jwks",
            ["response_types_supported"] = new JsonArray("code"),
            ["subject_types_supported"] = new JsonArray("public"),
            ["id_token_signing_alg_values_supported"] = new JsonArray("RS256"),
            ["code_challenge_methods_supported"] = new JsonArray("S256"),
            ["token_endpoint_auth_methods_supported"] = new JsonArray("client_secret_basic", "client_secret_post", "none")
        });
    }

    private IResult Keys()
    {
        var parameters = _key.Rsa.ExportParameters(includePrivateParameters: false);
        return Results.Json(new JsonObject
        {
            ["keys"] = new JsonArray(new JsonObject
            {
                ["kty"] = "RSA",
                ["use"] = "sig",
                ["alg"] = "RS256",
                ["kid"] = _key.KeyId,
                ["n"] = Base64UrlEncoder.Encode(parameters.Modulus),
                ["e"] = Base64UrlEncoder.Encode(parameters.Exponent)
            })
        });
    }

    private IResult Authorize(HttpRequest request)
    {
        var query = request.Query.ToDictionary(static entry => entry.Key, static entry => entry.Value.ToString(), StringComparer.Ordinal);
        AuthorizationRequests.Enqueue(query);
        if (!query.TryGetValue("redirect_uri", out var redirectUri) ||
            query.GetValueOrDefault("client_id") != ClientId ||
            query.GetValueOrDefault("response_type") != "code")
        {
            return Results.BadRequest();
        }

        var state = query.GetValueOrDefault("state") ?? string.Empty;
        if (DenyAuthorization)
        {
            return Results.Redirect(QueryHelpers.AddQueryString(
                redirectUri,
                new Dictionary<string, string?> { ["error"] = "access_denied", ["state"] = state }));
        }

        var code = "code-" + Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(24));
        _issued.Enqueue(code);
        _codes[code] = new Grant(
            redirectUri,
            query.GetValueOrDefault("nonce"),
            query.GetValueOrDefault("code_challenge"),
            query.GetValueOrDefault("code_challenge_method"));
        return Results.Redirect(QueryHelpers.AddQueryString(
            redirectUri,
            new Dictionary<string, string?> { ["code"] = code, ["state"] = state }));
    }

    private async Task<IResult> TokenAsync(HttpRequest request)
    {
        var form = await request.ReadFormAsync();
        var method = ClientAuthenticationOf(request, form);
        TokenClientAuthentications.Enqueue(method ?? "invalid");
        if (method != ExpectedClientAuthentication)
        {
            return Results.Json(new JsonObject { ["error"] = "invalid_client" }, statusCode: StatusCodes.Status401Unauthorized);
        }

        if (form["grant_type"] != "authorization_code" ||
            !_codes.TryRemove(form["code"].ToString(), out var grant) ||
            form["redirect_uri"] != grant.RedirectUri ||
            grant.CodeChallengeMethod != "S256" ||
            grant.CodeChallenge != Base64UrlEncoder.Encode(SHA256.HashData(Encoding.ASCII.GetBytes(form["code_verifier"].ToString()))))
        {
            return Results.Json(new JsonObject { ["error"] = "invalid_grant" }, statusCode: StatusCodes.Status400BadRequest);
        }

        var idToken = IdToken(NonceOverride ?? grant.Nonce);
        var accessToken = "access-" + Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(24));
        _issued.Enqueue(accessToken);

        var userInfo = new JsonObject { ["sub"] = Subject, ["name"] = "Upstream User" };
        if ((UserInfoEmailOverride ?? Email) is { } userInfoEmail)
        {
            userInfo["email"] = userInfoEmail;
        }

        if (UserInfoEmailVerified is { } userInfoVerified)
        {
            userInfo["email_verified"] = userInfoVerified;
        }

        foreach (var (name, value) in ExtraUserInfoClaims)
        {
            userInfo[name] = value;
        }

        _accessTokens[accessToken] = userInfo;
        return Results.Json(new JsonObject
        {
            ["access_token"] = accessToken,
            ["token_type"] = "Bearer",
            ["expires_in"] = 300,
            ["id_token"] = idToken
        });
    }

    /// <summary>
    /// A validly signed ID token for the current knobs and <paramref name="nonce"/>, as the
    /// token endpoint would issue it. A test can also send one where no token endpoint was
    /// involved, such as an implicit-flow form post.
    /// </summary>
    public string IdToken(string? nonce)
    {
        var claims = new Dictionary<string, object>(StringComparer.Ordinal)
        {
            ["iss"] = IdTokenIssuerOverride ?? Authority,
            ["aud"] = AudienceOverride ?? ClientId
        };
        if (!OmitSubject)
        {
            claims["sub"] = Subject;
        }

        if (nonce is not null)
        {
            claims["nonce"] = nonce;
        }

        if (Email is not null)
        {
            claims["email"] = Email;
        }

        if (EmailVerified is not null)
        {
            claims["email_verified"] = EmailVerified;
        }

        foreach (var (name, value) in ExtraIdTokenClaims)
        {
            claims[name] = value;
        }

        var now = DateTime.UtcNow;
        var idToken = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Claims = claims,
            IssuedAt = now,
            NotBefore = now,
            Expires = now.AddMinutes(5),
            SigningCredentials = new SigningCredentials(_key, SecurityAlgorithms.RsaSha256)
        });
        _issued.Enqueue(idToken);
        return idToken;
    }

    private IResult UserInfo(HttpRequest request)
    {
        var authorization = request.Headers.Authorization.ToString();
        return authorization.StartsWith("Bearer ", StringComparison.Ordinal) &&
               _accessTokens.TryGetValue(authorization["Bearer ".Length..], out var claims)
            ? Results.Json(claims)
            : Results.Unauthorized();
    }

    private string? ClientAuthenticationOf(HttpRequest request, IFormCollection form)
    {
        var authorization = request.Headers.Authorization.ToString();
        if (authorization.StartsWith("Basic ", StringComparison.Ordinal))
        {
            var decoded = Encoding.UTF8.GetString(Convert.FromBase64String(authorization["Basic ".Length..]));
            var separator = decoded.IndexOf(':', StringComparison.Ordinal);
            // RFC 6749 section 2.3.1: each part is form-encoded.
            var id = WebUtility.UrlDecode(decoded[..separator]);
            var secret = WebUtility.UrlDecode(decoded[(separator + 1)..]);
            return id == ClientId && secret == ClientSecret && !form.ContainsKey("client_secret")
                ? "client_secret_basic"
                : null;
        }

        if (form.ContainsKey("client_secret"))
        {
            return form["client_id"] == ClientId && form["client_secret"] == ClientSecret ? "client_secret_post" : null;
        }

        return form["client_id"] == ClientId ? "none" : null;
    }

    private sealed record Grant(string RedirectUri, string? Nonce, string? CodeChallenge, string? CodeChallengeMethod);
}
