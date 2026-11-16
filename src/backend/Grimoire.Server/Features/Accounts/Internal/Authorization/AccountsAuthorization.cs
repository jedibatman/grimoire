using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Features.Accounts.Internal.Sessions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;

namespace Grimoire.Server.Features.Accounts.Internal.Authorization;

/// <summary>
/// Scheme separation and the server-side policies (design Decision 13):
/// <list type="bullet">
/// <item>the default scheme is a policy scheme that forwards <c>/app-api/**</c> to the
/// Accounts session scheme and every other path to a scheme that never authenticates.
/// <c>/api/v1/**</c> forwards there too until the provider's bearer validation lands
/// (Task 6.1), so a cookie never authorizes it;</item>
/// <item>the fallback policy requires an authenticated user, so an endpoint that
/// declares neither an Accounts policy nor anonymous access is denied;</item>
/// <item><see cref="AccountsPolicies.AuthenticatedUser"/> accepts only the session
/// scheme and requires the persisted user the session resolved.</item>
/// </list>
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
        services.AddAuthorizationBuilder()
            .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build())
            .AddPolicy(AccountsPolicies.AuthenticatedUser, static policy => policy
                .AddAuthenticationSchemes(AccountSessionDefaults.Scheme)
                .RequireAuthenticatedUser()
                .AddRequirements(PersistedUserRequirement.Instance));

        services.AddScoped<ICurrentUserAccessor, CurrentUserAccessor>();

        return services;
    }

    internal static string SelectScheme(HttpContext context)
    {
        return context.Request.Path.StartsWithSegments(AccountSessionDefaults.AppApiPath, StringComparison.OrdinalIgnoreCase)
            ? AccountSessionDefaults.Scheme
            : AccountSessionDefaults.NoResultScheme;
    }
}

/// <summary>The request resolved a persisted user through its session.</summary>
internal sealed class PersistedUserRequirement : IAuthorizationRequirement
{
    public static PersistedUserRequirement Instance { get; } = new();

    private PersistedUserRequirement()
    {
    }
}

internal sealed class PersistedUserHandler : AuthorizationHandler<PersistedUserRequirement>
{
    protected override Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        PersistedUserRequirement requirement)
    {
        if (context.Resource is HttpContext http && AccountSessionContext.Current(http) is not null)
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }
}

/// <summary>
/// The current-user contract. It refuses on an endpoint without an Accounts policy, so
/// no endpoint can read a user its own authorization did not require. Accounts-internal
/// anonymous endpoints, such as session status, read the session directly instead.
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

        var session = AccountSessionContext.Current(context)
            ?? throw new InvalidOperationException("No persisted user was resolved for this request.");

        return new CurrentUser(
            session.UserId,
            session.IsAdministrator,
            session.ProductTier,
            session.Locale);
    }
}
