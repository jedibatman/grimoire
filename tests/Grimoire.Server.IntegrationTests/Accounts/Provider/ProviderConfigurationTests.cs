using System.Net;
using Grimoire.Server.Configuration;
using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Features.Accounts.Internal.Credentials;
using Grimoire.Server.Features.Accounts.Internal.Provider;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.IdentityModel.Tokens;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Grimoire.Server.IntegrationTests.Accounts.Provider;

/// <summary>
/// The parts of the provider that need no database: the client manifest's validation and
/// redirect resolution, the JWKS audit, and the token limit sitting behind the gate.
/// </summary>
public sealed class ProviderConfigurationTests
{
    private const string SecretVariable = "GRIMOIRE_MANIFEST_TEST_SECRET";
    private const string SecretValue = "manifest-secret-value-93be10";

    [Theory]
    [InlineData("http://localhost:4100")]
    [InlineData("http://localhost:4100/")]
    public void TheCheckedInManifestResolvesItsRedirectAgainstTheIssuerOrigin(string issuer)
    {
        var configuration = new ConfigurationBuilder()
            .AddJsonFile(Path.Combine(Path.GetDirectoryName(typeof(Program).Assembly.Location)!, "appsettings.json"))
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Identity:Issuer"] = issuer })
            .Build();

        var client = Assert.Single(ProviderClientManifest.Read(configuration, static _ => null));

        Assert.Equal(ProviderFlowTestSupport.DocumentationClientId, client.ClientId);
        Assert.False(client.Confidential);
        Assert.True(client.AllowRefreshTokens);
        Assert.False(client.AllowIntrospection);
        Assert.Equal(["http://localhost:4100/api/docs/oauth2-redirect"], client.RedirectUris.Select(static uri => uri.AbsoluteUri));
        Assert.Equal(ApiScopes.All, client.Scopes);
    }

    [Fact]
    public void AConfidentialClientReadsItsSecretFromTheNamedVariable()
    {
        var client = Assert.Single(ProviderClientManifest.Read(
            Manifest(new() { ["Type"] = "confidential", ["SecretVariable"] = SecretVariable, ["AllowIntrospection"] = "true" }),
            static name => name == SecretVariable ? SecretValue : null));

        Assert.True(client.Confidential);
        Assert.Equal(SecretValue, client.Secret);
        Assert.Equal(ClientTypes.Confidential, client.ClientType);
    }

    [Theory]
    [InlineData("Type", "spa")]
    [InlineData("Type", null)]
    [InlineData("DisplayName", "")]
    [InlineData("RedirectUris:0", "//evil.example.test/callback")]
    [InlineData("RedirectUris:0", "https://evil.example.test/callback")]
    [InlineData("RedirectUris:0", "callback")]
    [InlineData("RedirectUris:0", "/a/../callback")]
    [InlineData("RedirectUris:0", "/callback?next=/")]
    [InlineData("RedirectUris:0", "/callback#fragment")]
    [InlineData("RedirectUris:0", "/call back")]
    [InlineData("RedirectUris:0", "/%2e%2e/callback")]
    [InlineData("RedirectUris:0", "/\\evil.example.test")]
    [InlineData("Scopes:0", "offline_access")]
    [InlineData("Scopes:0", "admin")]
    [InlineData("RedirectUri", "/callback")]
    [InlineData("AllowIntrospection", "true")]
    [InlineData("SecretVariable", SecretVariable)]
    public void InvalidClientEntriesRefuseWithTheManifestReason(string key, string? value)
    {
        var refusal = Assert.Throws<TargetConfigurationRefusedException>(() => ProviderClientManifest.Read(
            Manifest(new() { [key] = value }),
            static name => name == SecretVariable ? SecretValue : null));

        Assert.Equal("target_client_manifest_invalid", refusal.Reason);
        Assert.DoesNotContain("evil", refusal.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(SecretValue, refusal.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void AConfidentialClientWhoseSecretVariableIsUnsetRefuses(string? secret)
    {
        var refusal = Assert.Throws<TargetConfigurationRefusedException>(() => ProviderClientManifest.Read(
            Manifest(new() { ["Type"] = "confidential", ["SecretVariable"] = SecretVariable }),
            _ => secret));

        Assert.Equal("target_client_manifest_invalid", refusal.Reason);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("localhost:4100")]
    [InlineData("http://grimoire.example.test")]
    [InlineData("http://localhost:4100/base")]
    public void MigrateRequiresAUsableIssuer(string? issuer)
    {
        var configuration = Manifest(new() { ["Type"] = "public" });
        configuration["Identity:Issuer"] = issuer;

        var refusal = Assert.Throws<TargetConfigurationRefusedException>(() =>
            ProviderClientManifest.Read(configuration, static _ => null));
        Assert.Equal("target_client_manifest_invalid", refusal.Reason);
    }

    [Fact]
    public void ABadClientIdRefuses()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Identity:Issuer"] = "http://localhost:4100",
                ["Identity:Clients:bad client:DisplayName"] = "Bad",
                ["Identity:Clients:bad client:Type"] = "public",
                ["Identity:Clients:bad client:RedirectUris:0"] = "/callback",
                ["Identity:Clients:bad client:Scopes:0"] = "openid"
            })
            .Build();

        Assert.Equal(
            "target_client_manifest_invalid",
            Assert.Throws<TargetConfigurationRefusedException>(() => ProviderClientManifest.Read(configuration, static _ => null)).Reason);
    }

    [Fact]
    public async Task TheJwksAuditPassesForAuditedKeysAndRefusesAMismatchedKeyId()
    {
        var protector = CredentialMaterial.CreateProtector(new EphemeralDataProtectionProvider());
        var credentials = new[]
        {
            CredentialMaterial.CreateSigning(protector, DateTimeOffset.UtcNow),
            CredentialMaterial.CreateEncryption(protector, DateTimeOffset.UtcNow)
        };
        var keys = ProviderCredentialStore.Load(protector, credentials);

        Assert.Null(await ProviderJsonWebKeyAudit.AuditAsync(keys, credentials[0].KeyId, credentials[1].KeyId));
        Assert.Equal("jwks_key_id", await ProviderJsonWebKeyAudit.AuditAsync(keys, "another-key-id", credentials[1].KeyId));
        Assert.Equal(
            "jwks_symmetric_member",
            await ProviderJsonWebKeyAudit.AuditAsync(keys, credentials[0].KeyId, credentials[0].KeyId));
    }

    [Fact]
    public void TheJwksAuditRefusesPrivateSymmetricOrExtraEntries()
    {
        static JsonWebKey Rsa() => new() { Kty = JsonWebAlgorithmsKeyTypes.RSA, Kid = "signing", N = "AQAB", E = "AQAB" };

        Assert.Null(ProviderJsonWebKeyAudit.Inspect([Rsa()], "signing", "encryption"));

        var withPrivate = Rsa();
        withPrivate.D = "AQAB";
        Assert.Equal("jwks_private_member", ProviderJsonWebKeyAudit.Inspect([withPrivate], "signing", "encryption"));

        var symmetric = new JsonWebKey { Kty = JsonWebAlgorithmsKeyTypes.Octet, Kid = "encryption", K = "AQAB" };
        Assert.Equal("jwks_symmetric_member", ProviderJsonWebKeyAudit.Inspect([Rsa(), symmetric], "signing", "encryption"));

        Assert.Equal("jwks_key_id", ProviderJsonWebKeyAudit.Inspect([Rsa(), Rsa()], "signing", "encryption"));
        Assert.Equal("jwks_key_id", ProviderJsonWebKeyAudit.Inspect([], "signing", "encryption"));
    }

    /// <summary>
    /// The limiter runs after the gate: with the gate closed, requests past the token
    /// limit still get the gate's 503, never 429.
    /// </summary>
    [Fact]
    public async Task AClosedGateAnswers503BeforeTheTokenLimitCounts()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = TargetWebApplicationFactory.Unreachable(
            new Dictionary<string, string?> { ["Identity:RateLimits:TokenRequestsPerMinute"] = "1" });
        using var client = factory.CreateClient();

        for (var attempt = 0; attempt < 3; attempt++)
        {
            using var response = await ProviderFlowTestSupport.PostFormAsync(
                client,
                ProviderDefaults.TokenPath,
                new Dictionary<string, string?> { [Parameters.GrantType] = GrantTypes.AuthorizationCode },
                cancellationToken);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        }
    }

    /// <summary>
    /// OpenIddict returns <c>scope</c> from introspection only to an audience caller, which
    /// no manifest client is, so the flows never reach this guard. Drive it directly: any
    /// <c>offline_access</c> is removed, and a list of only that scope disappears.
    /// </summary>
    [Theory]
    [InlineData("openid offline_access cards:read", "openid cards:read")]
    [InlineData("offline_access", null)]
    [InlineData("cards:read", "cards:read")]
    [InlineData(null, null)]
    public async Task IntrospectionResponsesNeverListOfflineAccess(string? scope, string? expected)
    {
        Assert.Contains(OfflineAccessSuppression.FromIntrospectionResponse.Descriptor, OfflineAccessSuppression.Descriptors);
        var context = new OpenIddict.Server.OpenIddictServerEvents.ApplyIntrospectionResponseContext(
            new OpenIddict.Server.OpenIddictServerTransaction
            {
                Options = new OpenIddict.Server.OpenIddictServerOptions(),
                Logger = NullLogger.Instance,
                EndpointType = OpenIddict.Server.OpenIddictServerEndpointType.Introspection,
                Response = new OpenIddict.Abstractions.OpenIddictResponse { Scope = scope }
            });

        await new OfflineAccessSuppression.FromIntrospectionResponse().HandleAsync(context);

        Assert.Equal(expected, context.Response.Scope);
    }

    /// <summary>
    /// A failed pruning run is a warning with the fixed outcome <c>failed</c> for each
    /// part, sessions (1407) and provider entries (1420), and never the exception or its
    /// message; the other part still runs.
    /// </summary>
    [Fact]
    public async Task APruningFailureIsAWarningWithAFixedOutcomeAndNoMessage()
    {
        const string Sentinel = "pruning-failure-sentinel-5b1e";
        using var logs = new Diagnostics.TestLogCollectorProvider();
        using var loggers = LoggerFactory.Create(builder => builder.AddProvider(logs));
        var services = new ServiceCollection();
        services.AddScoped<OpenIddict.Abstractions.IOpenIddictTokenManager>(
            static _ => throw new InvalidOperationException(Sentinel));
        await using var provider = services.BuildServiceProvider();
        var pruning = new Features.Accounts.Internal.Sessions.AccountsPruningService(
            gate: null!,
            new FailingAccountsContexts(Sentinel),
            provider.GetRequiredService<IServiceScopeFactory>(),
            TimeProvider.System,
            loggers);

        await pruning.PruneOnceAsync(TestContext.Current.CancellationToken);

        foreach (var eventId in new[] { 1407, 1420 })
        {
            var failed = Assert.Single(logs.Entries, entry => entry.EventId.Id == eventId);
            Assert.Equal(LogLevel.Warning, failed.Level);
            Assert.Equal("failed", failed.Properties["outcome"]);
            Assert.Null(failed.Exception);
        }

        Assert.DoesNotContain(Sentinel, string.Join('\n', logs.Entries.Select(static entry => entry.SearchableText)), StringComparison.Ordinal);
    }

    private sealed class FailingAccountsContexts(string message)
        : Microsoft.EntityFrameworkCore.IDbContextFactory<Features.Accounts.Internal.Persistence.AccountsDbContext>
    {
        public Features.Accounts.Internal.Persistence.AccountsDbContext CreateDbContext() =>
            throw new InvalidOperationException(message);
    }

    private static IConfigurationRoot Manifest(Dictionary<string, string?> overrides)
    {
        var values = new Dictionary<string, string?>
        {
            ["Identity:Issuer"] = "http://localhost:4100",
            ["Identity:Clients:client:DisplayName"] = "Client",
            ["Identity:Clients:client:Type"] = "public",
            ["Identity:Clients:client:RedirectUris:0"] = "/callback",
            ["Identity:Clients:client:Scopes:0"] = "openid"
        };
        foreach (var (key, value) in overrides)
        {
            values["Identity:Clients:client:" + key] = value;
        }

        return new ConfigurationBuilder().AddInMemoryCollection(values).Build();
    }
}
