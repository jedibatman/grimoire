using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Features.Accounts.Internal.Provider;
using Grimoire.Server.Features.Accounts.Internal.Sessions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;

namespace Grimoire.Server.Features.Accounts.Internal.Authorization;

/// <summary>
/// Scheme separation and the server-side policies (design Decision 13):
/// <list type="bullet">
/// <item>the default scheme is a policy scheme that forwards <c>/app-api/**</c> to the
/// Accounts session scheme, <c>/api/v1/**</c> to OpenIddict bearer validation (except an
/// explicitly anonymous endpoint, which validates no token), and every
/// other path to a scheme that never authenticates, so a cookie never authorizes
/// <c>/api/v1</c> and a bearer token never authorizes <c>/app-api</c>;</item>
/// <item>the fallback policy and the default policy deny every caller, authenticated or
/// not, so an endpoint that declares neither an Accounts policy nor anonymous access is
/// denied, including one with bare <c>.RequireAuthorization()</c> or <c>[Authorize]</c>,
/// which applies the default policy: an anonymous caller is challenged and an
/// authenticated one is forbidden;</item>
/// <item><see cref="AccountsPolicies.AuthenticatedUser"/> accepts only the session
/// scheme and requires the persisted user the session resolved;</item>
/// <item><see cref="AccountsPolicies.InternalAdministrator"/> and
/// <see cref="AccountsPolicies.AnalyticsCapability"/> require that persisted user plus
/// its administrator status or product tier. They name no scheme, so the path policy
/// scheme picks one: the session on <c>/app-api/**</c>, and bearer validation on
/// <c>/api/v1/**</c>. Neither ever reads a claim;</item>
/// <item>the seven <c>ApiScope:&lt;scope&gt;</c> policies are added by
/// <see cref="BearerPolicies"/>.</item>
/// </list>
/// Every policy resolves the persisted user once per request through
/// <see cref="RequestUserContext"/>; a missing user is unauthenticated.
/// </summary>
internal static class AccountsAuthorization
{
    public static IServiceCollection AddAccountsAuthentication(this IServiceCollection services)
    {
        services.AddHttpContextAccessor();
        services
            .AddAuthentication(static options => options.DefaultScheme = AccountSessionDefaults.PathPolicyScheme)
            .AddPolicyScheme(
                AccountSessionDefaults.PathPolicyScheme,
                displayName: null,
                static options => options.ForwardDefaultSelector = SelectScheme)
            .AddScheme<AuthenticationSchemeOptions, AccountSessionHandler>(
                AccountSessionDefaults.Scheme,
                configureOptions: null)
            .AddScheme<AuthenticationSchemeOptions, NoResultAuthenticationHandler>(
                AccountSessionDefaults.NoResultScheme,
                configureOptions: null);

        services.AddSingleton<IAuthorizationHandler, PersistedUserHandler>();
        services.AddSingleton<IAuthorizationHandler, InternalAdministratorHandler>();
        services.AddSingleton<IAuthorizationHandler, ProductCapabilityHandler>();

        // Deny-all, not RequireAuthenticatedUser: a policyless endpoint (the fallback) or one
        // with bare authorize metadata (the default) is closed to an authenticated caller too.
        // Every public endpoint declares AllowAnonymous.
        var denyAll = new AuthorizationPolicyBuilder().RequireAssertion(static _ => false).Build();
        services.AddAuthorizationBuilder()
            .SetDefaultPolicy(denyAll)
            .SetFallbackPolicy(denyAll)
            .AddPolicy(AccountsPolicies.AuthenticatedUser, static policy => policy
                .AddAuthenticationSchemes(AccountSessionDefaults.Scheme)
                .RequireAuthenticatedUser()
                .AddRequirements(PersistedUserRequirement.Instance))
            .AddPolicy(AccountsPolicies.InternalAdministrator, static policy => policy
                .RequireAuthenticatedUser()
                .AddRequirements(PersistedUserRequirement.Instance, InternalAdministratorRequirement.Instance))
            .AddPolicy(AccountsPolicies.AnalyticsCapability, static policy => policy
                .RequireAuthenticatedUser()
                .AddRequirements(PersistedUserRequirement.Instance, ProductCapabilityRequirement.Analytics));

        services.AddScoped<ICurrentUserAccessor, CurrentUserAccessor>();

        return services;
    }

    internal static string SelectScheme(HttpContext context)
    {
        if (context.Request.Path.StartsWithSegments(AccountSessionDefaults.AppApiPath, StringComparison.OrdinalIgnoreCase))
        {
            return AccountSessionDefaults.Scheme;
        }

        // An explicitly anonymous /api/v1 endpoint (the boundary 404 fallback) has nothing
        // that could read a bearer principal, so its token is never validated: it answers
        // the same with or without one, and a garbage token costs no token-store lookup.
        // Routing has already selected the endpoint, so its metadata is known here.
        return BearerUserResolution.IsPublicApi(context) && !IsExplicitlyAnonymous(context)
            ? ProviderDefaults.ValidationScheme
            : AccountSessionDefaults.NoResultScheme;
    }

    private static bool IsExplicitlyAnonymous(HttpContext context)
    {
        return context.GetEndpoint()?.Metadata.GetMetadata<IAllowAnonymous>() is not null;
    }
}

/// <summary>The request resolved a persisted user through its session or its bearer token.</summary>
internal sealed class PersistedUserRequirement : IAuthorizationRequirement
{
    public static PersistedUserRequirement Instance { get; } = new();

    private PersistedUserRequirement()
    {
    }
}

internal sealed class PersistedUserHandler : AuthorizationHandler<PersistedUserRequirement>
{
    protected override async Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        PersistedUserRequirement requirement)
    {
        if (context.Resource is HttpContext http && await RequestUserContext.ResolveAsync(http) is not null)
        {
            context.Succeed(requirement);
        }
    }
}

/// <summary>The persisted user is an internal administrator.</summary>
internal sealed class InternalAdministratorRequirement : IAuthorizationRequirement
{
    public static InternalAdministratorRequirement Instance { get; } = new();

    private InternalAdministratorRequirement()
    {
    }
}

/// <summary>
/// The persisted user's product tier grants <see cref="Capability"/>. Only the premium
/// tier grants a capability today: <c>analytics</c>.
/// </summary>
internal sealed class ProductCapabilityRequirement : IAuthorizationRequirement
{
    public static ProductCapabilityRequirement Analytics { get; } = new("analytics", ProductTiers.Premium);

    private ProductCapabilityRequirement(string capability, string requiredTier)
    {
        Capability = capability;
        RequiredTier = requiredTier;
    }

    public string Capability { get; }

    public string RequiredTier { get; }
}

/// <summary>
/// Reads administrator status from the persisted user the request resolved once, so a
/// role claim, a cookie, or a header asserting administrator status changes nothing.
/// </summary>
internal sealed class InternalAdministratorHandler : AuthorizationHandler<InternalAdministratorRequirement>
{
    protected override async Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        InternalAdministratorRequirement requirement)
    {
        if (context.Resource is HttpContext http && await RequestUserContext.ResolveAsync(http) is { IsAdministrator: true })
        {
            context.Succeed(requirement);
        }
    }
}

/// <summary>Reads the product tier from the persisted user the request resolved once.</summary>
internal sealed class ProductCapabilityHandler : AuthorizationHandler<ProductCapabilityRequirement>
{
    protected override async Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        ProductCapabilityRequirement requirement)
    {
        if (context.Resource is HttpContext http &&
            await RequestUserContext.ResolveAsync(http) is { } user &&
            string.Equals(user.ProductTier, requirement.RequiredTier, StringComparison.Ordinal))
        {
            context.Succeed(requirement);
        }
    }
}

/// <summary>
/// The current-user contract, for session and bearer callers alike. It refuses on an
/// endpoint without an Accounts policy, so no endpoint can read a user its own
/// authorization did not require, and it returns only the user that authorization
/// already resolved. Accounts-internal anonymous endpoints, such as session status,
/// read the session directly instead.
/// </summary>
internal sealed class CurrentUserAccessor(IHttpContextAccessor accessor) : ICurrentUserAccessor
{
    public CurrentUser GetRequired()
    {
        var context = accessor.HttpContext
            ?? throw new InvalidOperationException("The current user is available only during a request.");

        var declaresAccountsPolicy = context.GetEndpoint()?.Metadata
            .GetOrderedMetadata<IAuthorizeData>()
            .Any(static data => data.Policy is { } policy && AccountsPolicies.All.Contains(policy)) == true;
        if (!declaresAccountsPolicy)
        {
            throw new InvalidOperationException(
                "The current user is available only on an endpoint that declares an Accounts policy.");
        }

        var user = RequestUserContext.Current(context)
            ?? throw new InvalidOperationException("No persisted user was resolved for this request.");

        return new CurrentUser(
            user.UserId,
            user.IsAdministrator,
            user.ProductTier,
            user.Locale);
    }
}
