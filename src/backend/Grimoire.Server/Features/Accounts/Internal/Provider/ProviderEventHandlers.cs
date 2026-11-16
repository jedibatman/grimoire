using Microsoft.AspNetCore;
using OpenIddict.Abstractions;
using OpenIddict.Server;
using static OpenIddict.Abstractions.OpenIddictConstants;
using static OpenIddict.Server.OpenIddictServerEvents;

namespace Grimoire.Server.Features.Accounts.Internal.Provider;

/// <summary>
/// The OpenIddict event handlers that hide <c>offline_access</c> from every client-visible
/// scope list (design Decision 12). Only the stored authorization and the refresh token
/// keep it, which is what makes OpenIddict issue and rotate refresh tokens.
/// </summary>
internal static class OfflineAccessSuppression
{
    public static IEnumerable<OpenIddictServerHandlerDescriptor> Descriptors { get; } =
    [
        FromDiscovery.Descriptor,
        FromAccessToken.Descriptor,
        FromTokenResponse.Descriptor,
        FromIntrospectionResponse.Descriptor
    ];

    internal static string? Without(string? scope)
    {
        if (string.IsNullOrEmpty(scope))
        {
            return scope;
        }

        var kept = scope
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(static value => !string.Equals(value, Scopes.OfflineAccess, StringComparison.Ordinal))
            .ToArray();
        return kept.Length == 0 ? null : string.Join(' ', kept);
    }

    /// <summary>Discovery lists exactly the seven advertised scopes.</summary>
    internal sealed class FromDiscovery : IOpenIddictServerHandler<HandleConfigurationRequestContext>
    {
        public static OpenIddictServerHandlerDescriptor Descriptor { get; } =
            OpenIddictServerHandlerDescriptor.CreateBuilder<HandleConfigurationRequestContext>()
                .UseSingletonHandler<FromDiscovery>()
                .SetOrder(OpenIddictServerHandlers.Discovery.AttachScopes.Descriptor.Order + 1)
                .SetType(OpenIddictServerHandlerType.Custom)
                .Build();

        public ValueTask HandleAsync(HandleConfigurationRequestContext context)
        {
            ArgumentNullException.ThrowIfNull(context);

            context.Scopes.Remove(Scopes.OfflineAccess);
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>The access token's <c>scope</c> claim never lists it.</summary>
    internal sealed class FromAccessToken : IOpenIddictServerHandler<ProcessSignInContext>
    {
        public static OpenIddictServerHandlerDescriptor Descriptor { get; } =
            OpenIddictServerHandlerDescriptor.CreateBuilder<ProcessSignInContext>()
                .UseSingletonHandler<FromAccessToken>()
                .SetOrder(OpenIddictServerHandlers.PrepareAccessTokenPrincipal.Descriptor.Order + 1)
                .SetType(OpenIddictServerHandlerType.Custom)
                .Build();

        public ValueTask HandleAsync(ProcessSignInContext context)
        {
            ArgumentNullException.ThrowIfNull(context);

            if (context.AccessTokenPrincipal is { } principal && principal.HasScope(Scopes.OfflineAccess))
            {
                principal.SetScopes(principal.GetScopes().Remove(Scopes.OfflineAccess));
            }

            return ValueTask.CompletedTask;
        }
    }

    /// <summary>The token response's <c>scope</c> never lists it.</summary>
    internal sealed class FromTokenResponse : IOpenIddictServerHandler<ApplyTokenResponseContext>
    {
        public static OpenIddictServerHandlerDescriptor Descriptor { get; } =
            OpenIddictServerHandlerDescriptor.CreateBuilder<ApplyTokenResponseContext>()
                .UseSingletonHandler<FromTokenResponse>()
                .SetOrder(int.MinValue + 100_000)
                .SetType(OpenIddictServerHandlerType.Custom)
                .Build();

        public ValueTask HandleAsync(ApplyTokenResponseContext context)
        {
            ArgumentNullException.ThrowIfNull(context);

            context.Response.Scope = Without(context.Response.Scope);
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>
    /// An introspection response's <c>scope</c> never lists it, even for a refresh token,
    /// whose stored principal keeps it.
    /// </summary>
    internal sealed class FromIntrospectionResponse : IOpenIddictServerHandler<ApplyIntrospectionResponseContext>
    {
        public static OpenIddictServerHandlerDescriptor Descriptor { get; } =
            OpenIddictServerHandlerDescriptor.CreateBuilder<ApplyIntrospectionResponseContext>()
                .UseSingletonHandler<FromIntrospectionResponse>()
                .SetOrder(int.MinValue + 100_000)
                .SetType(OpenIddictServerHandlerType.Custom)
                .Build();

        public ValueTask HandleAsync(ApplyIntrospectionResponseContext context)
        {
            ArgumentNullException.ThrowIfNull(context);

            context.Response.Scope = Without(context.Response.Scope);
            return ValueTask.CompletedTask;
        }
    }
}

/// <summary>
/// UserInfo without a valid access token answers <c>401</c> with an empty body and a
/// <c>WWW-Authenticate: Bearer</c> challenge (design Decision 12). Phoenix omitted the
/// <c>Bearer</c> scheme, which was a defect, not a contract.
/// </summary>
internal sealed class UserInfoChallenge : IOpenIddictServerHandler<ApplyUserInfoResponseContext>
{
    public static OpenIddictServerHandlerDescriptor Descriptor { get; } =
        OpenIddictServerHandlerDescriptor.CreateBuilder<ApplyUserInfoResponseContext>()
            .UseSingletonHandler<UserInfoChallenge>()
            .SetOrder(int.MinValue + 100_000)
            .SetType(OpenIddictServerHandlerType.Custom)
            .Build();

    public ValueTask HandleAsync(ApplyUserInfoResponseContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (string.IsNullOrEmpty(context.Response.Error) ||
            context.Transaction.GetHttpRequest()?.HttpContext.Response is not { } response)
        {
            return ValueTask.CompletedTask;
        }

        response.StatusCode = StatusCodes.Status401Unauthorized;
        response.Headers.CacheControl = "no-store";
        response.Headers.Pragma = "no-cache";
        response.Headers.WWWAuthenticate = string.IsNullOrEmpty(context.Request?.AccessToken)
            ? "Bearer"
            : "Bearer error=\"invalid_token\"";
        context.HandleRequest();
        return ValueTask.CompletedTask;
    }
}

/// <summary>
/// UserInfo reads its access token only from the <c>Authorization</c> header, as the
/// <c>/api/v1</c> validation does. OpenIddict otherwise accepts an <c>access_token</c>
/// query or form parameter, which leaks into URLs, logs, and caches. The parameter is
/// dropped before the header is read, so a request that carries only it is answered as
/// one with no token at all.
/// </summary>
internal sealed class UserInfoHeaderTokenOnly : IOpenIddictServerHandler<ExtractUserInfoRequestContext>
{
    public static OpenIddictServerHandlerDescriptor Descriptor { get; } =
        OpenIddictServerHandlerDescriptor.CreateBuilder<ExtractUserInfoRequestContext>()
            .UseSingletonHandler<UserInfoHeaderTokenOnly>()
            .SetOrder(OpenIddict.Server.AspNetCore.OpenIddictServerAspNetCoreHandlers
                .ExtractAccessToken<ExtractUserInfoRequestContext>.Descriptor.Order - 1)
            .SetType(OpenIddictServerHandlerType.Custom)
            .Build();

    public ValueTask HandleAsync(ExtractUserInfoRequestContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (context.Request is { } request)
        {
            request.AccessToken = null;
        }

        return ValueTask.CompletedTask;
    }
}

/// <summary>
/// Discovery endpoint URLs derive from the configured issuer, never from the request's
/// host, which OpenIddict would otherwise use for relative endpoint paths. A client that
/// reached the provider through another host name still gets the issuer's URLs.
/// </summary>
internal sealed class IssuerDerivedEndpoints : IOpenIddictServerHandler<HandleConfigurationRequestContext>
{
    public static OpenIddictServerHandlerDescriptor Descriptor { get; } =
        OpenIddictServerHandlerDescriptor.CreateBuilder<HandleConfigurationRequestContext>()
            .UseSingletonHandler<IssuerDerivedEndpoints>()
            .SetOrder(OpenIddictServerHandlers.Discovery.AttachEndpoints.Descriptor.Order + 1)
            .SetType(OpenIddictServerHandlerType.Custom)
            .Build();

    public ValueTask HandleAsync(HandleConfigurationRequestContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var issuer = context.Options.Issuer
            ?? throw new InvalidOperationException("The provider issuer is not configured.");
        context.Issuer = issuer;
        context.AuthorizationEndpoint = Rebase(issuer, context.AuthorizationEndpoint);
        context.TokenEndpoint = Rebase(issuer, context.TokenEndpoint);
        context.IntrospectionEndpoint = Rebase(issuer, context.IntrospectionEndpoint);
        context.RevocationEndpoint = Rebase(issuer, context.RevocationEndpoint);
        context.UserInfoEndpoint = Rebase(issuer, context.UserInfoEndpoint);
        context.JsonWebKeySetEndpoint = Rebase(issuer, context.JsonWebKeySetEndpoint);
        return ValueTask.CompletedTask;
    }

    private static Uri? Rebase(Uri issuer, Uri? endpoint)
    {
        return endpoint is null ? null : new Uri(issuer, endpoint.AbsolutePath);
    }
}

/// <summary>
/// Introspection requires client authentication, so discovery never advertises
/// <c>none</c> for it; the token and revocation endpoints keep <c>none</c> for public
/// clients.
/// </summary>
internal sealed class IntrospectionAuthenticationMethods : IOpenIddictServerHandler<HandleConfigurationRequestContext>
{
    public static OpenIddictServerHandlerDescriptor Descriptor { get; } =
        OpenIddictServerHandlerDescriptor.CreateBuilder<HandleConfigurationRequestContext>()
            .UseSingletonHandler<IntrospectionAuthenticationMethods>()
            .SetOrder(OpenIddictServerHandlers.Discovery.AttachClientAuthenticationMethods.Descriptor.Order + 1)
            .SetType(OpenIddictServerHandlerType.Custom)
            .Build();

    public ValueTask HandleAsync(HandleConfigurationRequestContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        context.IntrospectionEndpointAuthenticationMethods.Remove(ClientAuthenticationMethods.None);
        return ValueTask.CompletedTask;
    }
}

/// <summary>
/// The authorization endpoints accept only GET, as the baseline does. A POST is refused
/// before its parameters are read, so it never reaches the pass-through endpoint and is
/// never redirected to a client.
/// </summary>
internal sealed class AuthorizationGetOnly : IOpenIddictServerHandler<ExtractAuthorizationRequestContext>
{
    public static OpenIddictServerHandlerDescriptor Descriptor { get; } =
        OpenIddictServerHandlerDescriptor.CreateBuilder<ExtractAuthorizationRequestContext>()
            .UseSingletonHandler<AuthorizationGetOnly>()
            .SetOrder(int.MinValue + 50_000)
            .SetType(OpenIddictServerHandlerType.Custom)
            .Build();

    public ValueTask HandleAsync(ExtractAuthorizationRequestContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (context.Transaction.GetHttpRequest() is { } request && !HttpMethods.IsGet(request.Method))
        {
            context.Reject(Errors.InvalidRequest, "The authorization endpoint accepts only GET requests.");
        }

        return ValueTask.CompletedTask;
    }
}
