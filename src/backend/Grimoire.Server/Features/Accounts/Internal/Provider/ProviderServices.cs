using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Features.Accounts.Internal.Provider.Authorization;
using Microsoft.Extensions.Options;
using OpenIddict.Server;
using OpenIddict.Server.AspNetCore;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Grimoire.Server.Features.Accounts.Internal.Provider;

/// <summary>
/// Registers the OpenIddict server and validation (design Decision 12). Registration
/// touches no database and no key: the issuer and transport rule come from
/// <see cref="AccountsOptions"/>, the keys from <see cref="ProviderCredentialStore"/>,
/// and the options are first built only after the readiness gate opens.
/// </summary>
internal static class ProviderServices
{
    public static IServiceCollection AddProvider(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<ProviderCredentialStore>();
        services.AddSingleton<IConfigureOptions<OpenIddictServerOptions>, ProviderCredentialOptions>();
        services.AddOptions<OpenIddictServerOptions>()
            .Configure<IOptions<AccountsOptions>>(static (options, accounts) =>
                options.Issuer = new Uri(accounts.Value.Issuer, UriKind.Absolute));
        services.AddOptions<OpenIddictServerAspNetCoreOptions>()
            .Configure<IOptions<AccountsOptions>>(static (options, accounts) =>
                // AccountsOptionsValidator already refuses plain http for any other host.
                options.DisableTransportSecurityRequirement = IsLoopbackIssuer(accounts.Value.Issuer));

        services.AddOpenIddict()
            .AddServer(static options =>
            {
                options
                    .SetAuthorizationEndpointUris(ProviderDefaults.AuthorizationPath, ProviderDefaults.AuthorizationAliasPath)
                    .SetTokenEndpointUris(ProviderDefaults.TokenPath)
                    .SetRevocationEndpointUris(ProviderDefaults.RevocationPath)
                    .SetIntrospectionEndpointUris(ProviderDefaults.IntrospectionPath)
                    .SetUserInfoEndpointUris(ProviderDefaults.UserInfoPath)
                    .SetJsonWebKeySetEndpointUris(ProviderDefaults.JsonWebKeySetPath)
                    .SetConfigurationEndpointUris(ProviderDefaults.ConfigurationPath);

                options
                    .AllowAuthorizationCodeFlow()
                    .AllowRefreshTokenFlow()
                    .RequireProofKeyForCodeExchange()
                    .RegisterScopes([.. ApiScopes.All])
                    .DisableAccessTokenEncryption()
                    .DisableSlidingRefreshTokenExpiration()
                    .SetRefreshTokenReuseLeeway(TimeSpan.Zero)
                    .SetAuthorizationCodeLifetime(ProviderDefaults.AuthorizationCodeLifetime)
                    .SetAccessTokenLifetime(ProviderDefaults.AccessTokenLifetime)
                    .SetIdentityTokenLifetime(ProviderDefaults.IdentityTokenLifetime)
                    .SetRefreshTokenLifetime(ProviderDefaults.RefreshTokenLifetime);

                // Exact discovery lists: the defaults include aud/exp/iat/iss claims,
                // form_post and fragment, plain PKCE, and private_key_jwt.
                options.Configure(static server =>
                {
                    server.Claims.Clear();
                    server.Claims.UnionWith([Claims.Subject, Claims.Email, Claims.EmailVerified, Claims.PreferredUsername]);
                    server.ResponseModes.Clear();
                    server.ResponseModes.Add(ResponseModes.Query);
                    server.CodeChallengeMethods.Clear();
                    server.CodeChallengeMethods.Add(CodeChallengeMethods.Sha256);
                    server.ClientAuthenticationMethods.Clear();
                    server.ClientAuthenticationMethods.UnionWith([
                        ClientAuthenticationMethods.None,
                        ClientAuthenticationMethods.ClientSecretBasic,
                        ClientAuthenticationMethods.ClientSecretPost]);
                    server.PromptValues.Clear();
                    server.PromptValues.UnionWith([PromptValues.Login, PromptValues.None]);
                });

                foreach (var descriptor in OfflineAccessSuppression.Descriptors)
                {
                    options.AddEventHandler(descriptor);
                }

                options.AddEventHandler(UserInfoChallenge.Descriptor);
                options.AddEventHandler(UserInfoHeaderTokenOnly.Descriptor);
                options.AddEventHandler(IssuerDerivedEndpoints.Descriptor);
                options.AddEventHandler(IntrospectionAuthenticationMethods.Descriptor);
                options.AddEventHandler(AuthorizationGetOnly.Descriptor);

                var aspNetCore = options.UseAspNetCore();
                if (ProviderDefaults.AuthorizationEndpointPassthrough)
                {
                    aspNetCore.EnableAuthorizationEndpointPassthrough();
                }

                if (ProviderDefaults.TokenEndpointPassthrough)
                {
                    aspNetCore.EnableTokenEndpointPassthrough();
                }

                if (ProviderDefaults.UserInfoEndpointPassthrough)
                {
                    aspNetCore.EnableUserInfoEndpointPassthrough();
                }
            })
            .AddValidation(static options =>
            {
                // Same issuer and keys as the local server; only access tokens are
                // accepted, and each token's stored entry and authorization are checked,
                // so revocation, password replacement, and deletion apply at once. The
                // token is read only from the Authorization header: a token in a query
                // string or form body leaks into URLs, logs, and caches.
                options.UseLocalServer();
                options.UseAspNetCore()
                    .DisableAccessTokenExtractionFromQueryString()
                    .DisableAccessTokenExtractionFromBodyForm();
                options.EnableTokenEntryValidation();
                options.EnableAuthorizationEntryValidation();
            });

        AuthorizationEndpoints.AddServices(services);
        return services;
    }

    internal static bool IsLoopbackIssuer(string issuer)
    {
        return Uri.TryCreate(issuer, UriKind.Absolute, out var uri) && AccountsOptionsValidator.IsLoopback(uri.Host);
    }
}
