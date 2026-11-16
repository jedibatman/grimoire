using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Features.Accounts.Internal.Provider;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.Extensions.DependencyInjection.Extensions;
using OpenIddict.Abstractions;

namespace Grimoire.Server.Features.Accounts.Internal.Authorization;

/// <summary>
/// The seven <c>ApiScope:&lt;scope&gt;</c> policies and the <c>/api/v1</c> failure writer
/// (design Decision 13, Task 6.5). <c>AccountsModule</c> calls this after the provider and
/// validation are registered.
/// <list type="bullet">
/// <item>Each scope policy authenticates only the OpenIddict validation scheme, requires
/// the persisted user behind the token's <c>sub</c>, and requires its one scope in the
/// validated token. One scope never implies another.</item>
/// <item>On <c>/api/v1/**</c>, every authorization failure is written as the baseline
/// envelope by <see cref="PublicApiAuthorizationResultHandler"/>; every other path keeps
/// ASP.NET Core's default challenge and forbid.</item>
/// </list>
/// </summary>
internal static class BearerPolicies
{
    public static IServiceCollection AddBearerPolicies(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<IAuthorizationHandler, ApiScopeHandler>();

        // Replace, not TryAdd: the framework's default may already be registered.
        services.RemoveAll<IAuthorizationMiddlewareResultHandler>();
        services.AddSingleton<IAuthorizationMiddlewareResultHandler, PublicApiAuthorizationResultHandler>();

        var authorization = services.AddAuthorizationBuilder();
        foreach (var scope in ApiScopes.All)
        {
            var requirement = new ApiScopeRequirement(scope);
            authorization.AddPolicy(AccountsPolicies.ForApiScope(scope), policy => policy
                .AddAuthenticationSchemes(ProviderDefaults.ValidationScheme)
                .RequireAuthenticatedUser()
                .AddRequirements(PersistedUserRequirement.Instance, requirement));
        }

        return services;
    }
}

/// <summary>The validated bearer token grants <see cref="Scope"/>.</summary>
internal sealed class ApiScopeRequirement(string scope) : IAuthorizationRequirement
{
    public string Scope { get; } = scope;
}

/// <summary>
/// Reads scopes only from the principal the validation scheme produced for this request's
/// resolved bearer user, never from the principal being authorized, so a session or any
/// other identity carrying a <c>scope</c> claim satisfies nothing.
/// </summary>
internal sealed class ApiScopeHandler : AuthorizationHandler<ApiScopeRequirement>
{
    protected override async Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        ApiScopeRequirement requirement)
    {
        if (context.Resource is HttpContext http &&
            await BearerUserResolution.ResolveAsync(http) is { User: not null, Principal: { } principal } &&
            principal.HasScope(requirement.Scope))
        {
            context.Succeed(requirement);
        }
    }
}

/// <summary>
/// Writes every <c>/api/v1/**</c> authorization failure as the baseline envelope:
/// <list type="bullet">
/// <item>no resolved bearer user (no token, an invalid token, or a deleted user): <c>401</c>
/// <c>invalid_token</c>;</item>
/// <item>a missing scope: <c>403</c> <c>insufficient_scope</c> listing the failed
/// requirements' scopes. A scope failure wins over an administrator failure, as in
/// Phoenix, where the scope plug ran first;</item>
/// <item>a non-administrator: the administrator <c>403</c>;</item>
/// <item>anything else, such as a missing product capability: the generic <c>403</c>.</item>
/// </list>
/// Other paths, and every success, go to ASP.NET Core's default handler.
/// </summary>
internal sealed class PublicApiAuthorizationResultHandler : IAuthorizationMiddlewareResultHandler
{
    private readonly AuthorizationMiddlewareResultHandler _default = new();

    public async Task HandleAsync(
        RequestDelegate next,
        HttpContext context,
        AuthorizationPolicy policy,
        PolicyAuthorizationResult authorizeResult)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(authorizeResult);

        if (authorizeResult.Succeeded || !BearerUserResolution.IsPublicApi(context))
        {
            await _default.HandleAsync(next, context, policy, authorizeResult);
            return;
        }

        if (authorizeResult.Challenged || (await BearerUserResolution.ResolveAsync(context)).User is null)
        {
            await PublicApiFailures.WriteInvalidTokenAsync(context);
            return;
        }

        var failed = authorizeResult.AuthorizationFailure?.FailedRequirements.ToArray() ?? [];
        string[] missingScopes =
        [
            .. failed.OfType<ApiScopeRequirement>().Select(static requirement => requirement.Scope).Distinct(StringComparer.Ordinal)
        ];
        if (missingScopes.Length > 0)
        {
            await PublicApiFailures.WriteInsufficientScopeAsync(context, missingScopes);
        }
        else if (failed.OfType<InternalAdministratorRequirement>().Any())
        {
            await PublicApiFailures.WriteAdministratorRequiredAsync(context);
        }
        else
        {
            await PublicApiFailures.WriteForbiddenAsync(context);
        }
    }
}
