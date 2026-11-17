using Grimoire.Server.Features.Accounts.Contracts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Grimoire.Server.IntegrationTests.Accounts;

/// <summary>
/// Test-host-only probe endpoints for the bearer policies (design Decision 13). The
/// application maps no <c>/api/v1</c> operation in this change, so these stand in for one.
/// <para>
/// A startup filter runs outside the application's pipeline, so it cannot map endpoints
/// into the application's route table. Instead it sets the probe endpoint on the request
/// before routing runs: routing then skips matching and keeps it, and the application's
/// own gate, rate limiter, authentication, and authorization middleware decide, exactly
/// as for a mapped endpoint. Every probe answers with the current-user contract's user,
/// so a <c>200</c> also proves the contract resolved for that caller.
/// </para>
/// <para>
/// The architecture tests keep every <c>BearerPolicyProbe</c> type and every
/// <c>/__probe</c> route out of the application assembly.
/// </para>
/// </summary>
internal sealed class BearerPolicyProbes : IStartupFilter
{
    public const string ApiScopePrefix = "/api/v1/__probe/scope/";

    /// <summary><c>ApiScope:catalog:admin</c> plus <c>InternalAdministrator</c>, as catalog import declares.</summary>
    public const string CatalogAdministrator = "/api/v1/__probe/catalog-admin";

    /// <summary><c>InternalAdministrator</c> alone on <c>/api/v1</c>.</summary>
    public const string Administrator = "/api/v1/__probe/administrator";

    /// <summary><c>ProductCapability:analytics</c> on <c>/api/v1</c>.</summary>
    public const string Analytics = "/api/v1/__probe/analytics";

    /// <summary><c>AuthenticatedUser</c> on <c>/api/v1</c>: a session-only policy no bearer satisfies.</summary>
    public const string SessionPolicyOnPublicApi = "/api/v1/__probe/authenticated";

    /// <summary>No policy and no anonymous access: only the fallback policy applies.</summary>
    public const string NoPolicy = "/api/v1/__probe/no-policy";

    /// <summary>
    /// Bare <c>.RequireAuthorization()</c> on <c>/api/v1</c>: an authorize marker naming no
    /// policy, so only the default policy applies.
    /// </summary>
    public const string DefaultPolicy = "/api/v1/__probe/default-policy";

    /// <summary>Explicitly anonymous on <c>/api/v1</c>, like the boundary fallback: a token is never examined.</summary>
    public const string Anonymous = "/api/v1/__probe/anonymous";

    /// <summary>What <see cref="Anonymous"/> answers.</summary>
    public const string AnonymousAnswer = "anonymous";

    public const string AppApiAuthenticated = "/app-api/__probe/authenticated";

    /// <summary>No policy and no anonymous access on <c>/app-api</c>: only the fallback policy applies.</summary>
    public const string AppApiNoPolicy = "/app-api/__probe/no-policy";

    /// <summary>Bare <c>.RequireAuthorization()</c> on <c>/app-api</c>: only the default policy applies.</summary>
    public const string AppApiDefaultPolicy = "/app-api/__probe/default-policy";

    public const string AppApiAdministrator = "/app-api/__probe/administrator";

    /// <summary><c>ApiScope:cards:read</c> on <c>/app-api</c>: a bearer token still must not authorize it.</summary>
    public const string AppApiScope = "/app-api/__probe/scope";

    /// <summary>
    /// What <see cref="NoPolicy"/>, <see cref="AppApiNoPolicy"/>, <see cref="DefaultPolicy"/>,
    /// and <see cref="AppApiDefaultPolicy"/> answer if the fallback or default policy ever let
    /// a request through and the current-user contract refused.
    /// </summary>
    public const string ContractRefused = "current-user contract refused";

    private static readonly Dictionary<string, string[]> Probes = CreateProbes();

    public static string ApiScope(string scope) => ApiScopePrefix + scope;

    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next)
    {
        return app =>
        {
            app.Use(static (context, nextMiddleware) =>
            {
                if (context.Request.Path.Value is { } path && Probes.TryGetValue(path, out var policies))
                {
                    context.SetEndpoint(CreateEndpoint(path, policies));
                }

                return nextMiddleware(context);
            });
            next(app);
        };
    }

    private static Endpoint CreateEndpoint(string path, string[] policies)
    {
        if (path == Anonymous)
        {
            return new Endpoint(
                static context => context.Response.WriteAsync(AnonymousAnswer, context.RequestAborted),
                new EndpointMetadataCollection(new AllowAnonymousAttribute()),
                "bearer policy probe (anonymous)");
        }

        if (path is DefaultPolicy or AppApiDefaultPolicy)
        {
            // Exactly the metadata bare .RequireAuthorization() adds.
            return new Endpoint(
                NoPolicyAsync,
                new EndpointMetadataCollection(new AuthorizeAttribute()),
                "bearer policy probe (default policy)");
        }

        if (policies.Length == 0)
        {
            return new Endpoint(NoPolicyAsync, EndpointMetadataCollection.Empty, "bearer policy probe (no policy)");
        }

        return new Endpoint(
            CurrentUserAsync,
            new EndpointMetadataCollection(policies.Select(static policy => new AuthorizeAttribute(policy))),
            $"bearer policy probe {string.Join(", ", policies)}");
    }

    private static Dictionary<string, string[]> CreateProbes()
    {
        var probes = new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            [CatalogAdministrator] = [AccountsPolicies.ApiScopeCatalogAdmin, AccountsPolicies.InternalAdministrator],
            [Administrator] = [AccountsPolicies.InternalAdministrator],
            [Analytics] = [AccountsPolicies.AnalyticsCapability],
            [SessionPolicyOnPublicApi] = [AccountsPolicies.AuthenticatedUser],
            [NoPolicy] = [],
            [DefaultPolicy] = [],
            [Anonymous] = [],
            [AppApiAuthenticated] = [AccountsPolicies.AuthenticatedUser],
            [AppApiNoPolicy] = [],
            [AppApiDefaultPolicy] = [],
            [AppApiAdministrator] = [AccountsPolicies.InternalAdministrator],
            [AppApiScope] = [AccountsPolicies.ApiScopeCardsRead]
        };
        foreach (var scope in ApiScopes.All)
        {
            probes[ApiScope(scope)] = [AccountsPolicies.ForApiScope(scope)];
        }

        return probes;
    }

    private static Task CurrentUserAsync(HttpContext context)
    {
        var user = context.RequestServices.GetRequiredService<ICurrentUserAccessor>().GetRequired();
        return context.Response.WriteAsJsonAsync(user, context.RequestAborted);
    }

    private static Task NoPolicyAsync(HttpContext context)
    {
        try
        {
            var user = context.RequestServices.GetRequiredService<ICurrentUserAccessor>().GetRequired();
            return context.Response.WriteAsJsonAsync(user, context.RequestAborted);
        }
        catch (InvalidOperationException)
        {
            return context.Response.WriteAsync(ContractRefused, context.RequestAborted);
        }
    }
}
