using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Features.Accounts.Internal.Persistence;
using Grimoire.Server.Features.Accounts.Internal.Provider;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;
using static OpenIddict.Abstractions.OpenIddictConstants;
using static OpenIddict.Server.OpenIddictServerEvents;

namespace Grimoire.Server.IntegrationTests.Accounts.Provider;

/// <summary>A PKCE verifier and its S256 challenge.</summary>
internal sealed record PkcePair(string Verifier, string Challenge)
{
    public static PkcePair Create()
    {
        var verifier = Base64UrlTextEncoder.Encode(RandomNumberGenerator.GetBytes(32));
        var challenge = Base64UrlTextEncoder.Encode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        return new PkcePair(verifier, challenge);
    }
}

/// <summary>One authorization request. Every value is sent as given; <c>null</c> omits it.</summary>
internal sealed record ProviderAuthorizationRequest(
    string ClientId,
    string RedirectUri,
    string Scope,
    PkcePair Pkce,
    string State,
    string Nonce)
{
    public string Path { get; init; } = ProviderDefaults.AuthorizationPath;

    public string ResponseType { get; init; } = ResponseTypes.Code;

    public string? CodeChallengeMethod { get; init; } = CodeChallengeMethods.Sha256;

    /// <summary>Extra query parameters, such as <c>prompt</c> or <c>max_age</c>.</summary>
    public IReadOnlyDictionary<string, string> Extra { get; init; } = new Dictionary<string, string>();

    public static ProviderAuthorizationRequest ForDocumentationClient(string scope = "openid profile email cards:read")
    {
        return new ProviderAuthorizationRequest(
            ProviderFlowTestSupport.DocumentationClientId,
            ProviderFlowTestSupport.DocumentationRedirectUri,
            scope,
            PkcePair.Create(),
            State: Base64UrlTextEncoder.Encode(RandomNumberGenerator.GetBytes(16)),
            Nonce: Base64UrlTextEncoder.Encode(RandomNumberGenerator.GetBytes(16)));
    }

    public string ToUri()
    {
        var query = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            [Parameters.ClientId] = ClientId,
            [Parameters.RedirectUri] = RedirectUri,
            [Parameters.ResponseType] = ResponseType,
            [Parameters.Scope] = Scope,
            [Parameters.State] = State,
            [Parameters.Nonce] = Nonce,
            [Parameters.CodeChallenge] = Pkce.Challenge,
            [Parameters.CodeChallengeMethod] = CodeChallengeMethod
        };
        foreach (var (key, value) in Extra)
        {
            query[key] = value;
        }

        return QueryHelpers.AddQueryString(Path, query.Where(static entry => entry.Value is not null));
    }
}

/// <summary>A parsed token response, with the raw document for exact assertions.</summary>
internal sealed record ProviderTokens(
    string AccessToken,
    string? RefreshToken,
    string? IdToken,
    string? Scope,
    long ExpiresIn,
    JsonElement Document);

/// <summary>
/// The browser session the stub authorization signs in, until Lane B's pass-through
/// authorization endpoint exists. <c>null</c> <see cref="UserId"/> leaves the request
/// unhandled.
/// </summary>
internal sealed class StubAuthorizationSession
{
    public Guid? UserId { get; set; }

    public DateTimeOffset AuthenticatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>The system clock plus an offset a test moves forward; OpenIddict reads it from DI.</summary>
internal sealed class ProviderTestClock : TimeProvider
{
    public TimeSpan Offset { get; set; }

    public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + Offset;
}

/// <summary>
/// Drives the provider the way a client does: a PKCE authorization-code flow, refreshes,
/// and the token, revocation, introspection, and UserInfo calls. The provider runs in
/// the real composition root against a <see cref="PostgreSqlFixture"/> database.
/// </summary>
internal static class ProviderFlowTestSupport
{
    public const string Issuer = "http://localhost:4100";
    public const string DocumentationClientId = "11111111-1111-1111-1111-111111111111";
    public const string DocumentationRedirectUri = Issuer + "/api/docs/oauth2-redirect";

    /// <summary>
    /// Test-only until Lane B lands: turns off the authorization passthrough and signs in
    /// <paramref name="session"/>'s user from an OpenIddict event handler through
    /// <see cref="ProviderPrincipals"/>, as the real endpoint will.
    /// </summary>
    public static void UseStubAuthorization(IServiceCollection services, StubAuthorizationSession session)
    {
        services.PostConfigure<OpenIddictServerAspNetCoreOptions>(static options =>
            options.EnableAuthorizationEndpointPassthrough = false);
        services.AddOpenIddict().AddServer().AddEventHandler<HandleAuthorizationRequestContext>(builder =>
            builder.UseInlineHandler(async context =>
            {
                if (session.UserId is not { } userId)
                {
                    return;
                }

                var http = context.Transaction.GetHttpRequest()!.HttpContext;
                var cancellationToken = http.RequestAborted;
                await using var db = await http.RequestServices
                    .GetRequiredService<IDbContextFactory<AccountsDbContext>>()
                    .CreateDbContextAsync(cancellationToken);
                var subject = await ProviderPrincipals.FindSubjectAsync(db, userId, cancellationToken)
                    ?? throw new InvalidOperationException("The stub session's user does not exist.");
                var mayRefresh = await ProviderPrincipals.ClientMayRefreshAsync(
                    http.RequestServices.GetRequiredService<IOpenIddictApplicationManager>(),
                    context.ClientId!,
                    cancellationToken);
                context.SignIn(ProviderPrincipals.Create(
                    subject,
                    ProviderPrincipals.FilterScopes(context.Request.GetScopes(), subject.IsAdministrator),
                    session.AuthenticatedAt,
                    mayRefresh));
            }));
    }

    /// <summary>
    /// Registers the documentation client directly as the migration role when it is
    /// absent. Kept for callers written before Task 6.4: <c>migrate</c> now reconciles the
    /// checked-in manifest, so after <c>fixture.MigrateAsync</c> the client already exists
    /// and this does nothing.
    /// </summary>
    public static async Task RegisterDocumentationClientAsync(PostgreSqlFixture fixture, CancellationToken cancellationToken)
    {
        await using var services = MigratorOpenIddict(fixture);
        var applications = services.GetRequiredService<IOpenIddictApplicationManager>();
        if (await applications.FindByClientIdAsync(DocumentationClientId, cancellationToken) is not null)
        {
            return;
        }

        var descriptor = new OpenIddictApplicationDescriptor
        {
            ClientId = DocumentationClientId,
            ClientType = ClientTypes.Public,
            ConsentType = ConsentTypes.Implicit,
            DisplayName = "Grimoire API documentation",
            RedirectUris = { new Uri(DocumentationRedirectUri) },
            Permissions =
            {
                Permissions.Endpoints.Authorization,
                Permissions.Endpoints.Token,
                Permissions.Endpoints.Revocation,
                Permissions.GrantTypes.AuthorizationCode,
                Permissions.GrantTypes.RefreshToken,
                Permissions.ResponseTypes.Code
            },
            Requirements = { Requirements.Features.ProofKeyForCodeExchange }
        };
        foreach (var scope in ApiScopes.All.Where(static scope => scope != ApiScopes.OpenId))
        {
            descriptor.Permissions.Add(Permissions.Prefixes.Scope + scope);
        }

        await applications.CreateAsync(descriptor, cancellationToken);
    }

    public static async Task<Guid> CreateUserAsync(
        PostgreSqlFixture fixture,
        string email,
        CancellationToken cancellationToken,
        bool administrator = false,
        bool confirmed = true)
    {
        var id = Guid.NewGuid();
        var confirmedAt = confirmed ? "'2026-01-01 00:00:00'" : "NULL";
        await fixture.ExecuteTargetAdminAsync(
            "INSERT INTO public.users (id, email, confirmed_at, is_admin, inserted_at, updated_at) " +
            $"VALUES ('{id}', '{email}', {confirmedAt}, {(administrator ? "true" : "false")}, " +
            "'2026-01-01 00:00:00', '2026-01-01 00:00:00');",
            cancellationToken);
        return id;
    }

    /// <summary>Sends the authorization request and returns the code from the client redirect.</summary>
    public static async Task<string> AuthorizeAsync(
        HttpClient client,
        ProviderAuthorizationRequest request,
        CancellationToken cancellationToken)
    {
        using var response = await client.GetAsync(request.ToUri(), cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        Assert.True(
            response.StatusCode == HttpStatusCode.Redirect,
            $"authorize returned {(int)response.StatusCode}: {body}");
        var location = response.Headers.Location!;
        Assert.StartsWith(request.RedirectUri + "?", location.ToString(), StringComparison.Ordinal);
        var query = QueryHelpers.ParseQuery(location.Query);
        Assert.Equal(request.State, query[Parameters.State].ToString());
        return query[Parameters.Code].ToString();
    }

    public static Task<HttpResponseMessage> RedeemCodeAsync(
        HttpClient client,
        ProviderAuthorizationRequest request,
        string code,
        CancellationToken cancellationToken,
        string? verifier = null)
    {
        return PostFormAsync(
            client,
            ProviderDefaults.TokenPath,
            new Dictionary<string, string?>
            {
                [Parameters.GrantType] = GrantTypes.AuthorizationCode,
                [Parameters.ClientId] = request.ClientId,
                [Parameters.Code] = code,
                [Parameters.RedirectUri] = request.RedirectUri,
                [Parameters.CodeVerifier] = verifier ?? request.Pkce.Verifier
            },
            cancellationToken);
    }

    /// <summary>The whole flow: authorize with S256 PKCE, then redeem the code.</summary>
    public static async Task<ProviderTokens> RunAuthorizationCodeFlowAsync(
        HttpClient client,
        ProviderAuthorizationRequest request,
        CancellationToken cancellationToken)
    {
        var code = await AuthorizeAsync(client, request, cancellationToken);
        using var response = await RedeemCodeAsync(client, request, code, cancellationToken);
        return await ReadTokensAsync(response, cancellationToken);
    }

    public static Task<HttpResponseMessage> RefreshAsync(
        HttpClient client,
        string clientId,
        string refreshToken,
        CancellationToken cancellationToken)
    {
        return PostFormAsync(
            client,
            ProviderDefaults.TokenPath,
            new Dictionary<string, string?>
            {
                [Parameters.GrantType] = GrantTypes.RefreshToken,
                [Parameters.ClientId] = clientId,
                [Parameters.RefreshToken] = refreshToken
            },
            cancellationToken);
    }

    public static async Task<ProviderTokens> ReadTokensAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"token returned {(int)response.StatusCode}: {body}");
        var document = JsonElement.Parse(body);
        return new ProviderTokens(
            document.GetProperty(Parameters.AccessToken).GetString()!,
            Optional(document, Parameters.RefreshToken),
            Optional(document, Parameters.IdToken),
            Optional(document, Parameters.Scope),
            document.GetProperty(Parameters.ExpiresIn).GetInt64(),
            document);
    }

    public static async Task<HttpResponseMessage> PostFormAsync(
        HttpClient client,
        string path,
        IReadOnlyDictionary<string, string?> form,
        CancellationToken cancellationToken,
        Action<HttpRequestMessage>? configure = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = new FormUrlEncodedContent(form
                .Where(static entry => entry.Value is not null)
                .Select(static entry => new KeyValuePair<string, string>(entry.Key, entry.Value!)))
        };
        configure?.Invoke(request);
        return await client.SendAsync(request, cancellationToken);
    }

    /// <summary>The JSON payload of a compact JWS, without validating it.</summary>
    public static JsonElement DecodePayload(string jwt)
    {
        var parts = jwt.Split('.');
        Assert.Equal(3, parts.Length);
        return JsonElement.Parse(Base64UrlTextEncoder.Decode(parts[1]));
    }

    /// <summary>The JOSE header of a compact JWS or JWE, without validating it.</summary>
    public static JsonElement DecodeHeader(string token)
    {
        return JsonElement.Parse(Base64UrlTextEncoder.Decode(token.Split('.')[0]));
    }

    private static string? Optional(JsonElement document, string name)
    {
        return document.TryGetProperty(name, out var value) ? value.GetString() : null;
    }

    private static ServiceProvider MigratorOpenIddict(PostgreSqlFixture fixture)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<AccountsDbContext>(options =>
            AccountsDbContextOptions.Configure(options, fixture.TargetMigratorConnectionString));
        services.AddOpenIddict().AddCore(static options =>
            options.UseEntityFrameworkCore().UseDbContext<AccountsDbContext>());
        return services.BuildServiceProvider();
    }
}
