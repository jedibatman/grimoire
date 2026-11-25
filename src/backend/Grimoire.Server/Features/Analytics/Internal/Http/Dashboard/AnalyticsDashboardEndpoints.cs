using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Features.Analytics.Internal.Dashboard;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Http;

namespace Grimoire.Server.Features.Analytics.Internal.Http.Dashboard;

/// <summary>
/// <c>POST /app-api/analytics/dashboard</c>, the signed-in owner's dashboard:
/// <list type="bullet">
/// <item><b>Pipeline.</b> Session only, through <see cref="AccountsPolicies.AnalyticsCapability"/>,
/// which reads the persisted product tier on every request, so a bearer token gets
/// <c>401</c>, a caller without the capability (a free-tier administrator included)
/// <c>403</c>, and a tier change applies on the next request. The method is unsafe, so the
/// expected-user (<c>409</c> <c>principal-changed</c>) and antiforgery (<c>400</c>) filters
/// run before the handler. It is a <c>POST</c> because a load may capture a snapshot.</item>
/// <item><b>Owner.</b> The current user only. The route takes no body, query, or route
/// value, and ignores any it is sent.</item>
/// <item><b>Gate.</b> The handler consults the analytics gate before any analytics read and
/// answers <c>503</c> <c>analytics-unavailable</c> with <c>analyticsState</c>
/// <c>absent</c> or <c>incompatible</c> while it is closed, and with
/// <c>collection-unavailable</c> or <c>capture-failed</c> when the load capture fails.</item>
/// </list>
/// The route is literal, so it outranks the <c>/app-api/{**path}</c> fallback.
/// </summary>
internal static class AnalyticsDashboardEndpoints
{
    public const string Path = "/app-api/analytics/dashboard";

    private const string ProblemContentType = "application/problem+json";

    /// <summary>Maps the route; the analytics module calls this from its endpoint mapping.</summary>
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        return endpoints
            .MapPost(Path, LoadAsync)
            .RequireAuthorization(AccountsPolicies.AnalyticsCapability)
            .RequireAppApiRequestProtection()
            .WithTags(OpenApiDocuments.AnalyticsTag)
            .WithName("LoadAnalyticsDashboard")
            .WithSummary("Load the signed-in user's analytics dashboard, first capturing the current UTC date's snapshot when the latest snapshot is not dated that date")
            .Produces<AnalyticsDashboardResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest, ProblemContentType)
            .ProducesProblem(StatusCodes.Status401Unauthorized, ProblemContentType)
            .ProducesProblem(StatusCodes.Status403Forbidden, ProblemContentType)
            .ProducesProblem(StatusCodes.Status409Conflict, ProblemContentType)
            .Produces<AnalyticsUnavailableProblem>(StatusCodes.Status503ServiceUnavailable, ProblemContentType)
            .WithProblemTypes(StatusCodes.Status400BadRequest, ProblemTypes.Antiforgery)
            .WithProblemTypes(StatusCodes.Status401Unauthorized, ProblemTypes.Unauthenticated)
            .WithProblemTypes(StatusCodes.Status403Forbidden, ProblemTypes.Forbidden)
            .WithProblemTypes(StatusCodes.Status409Conflict, ProblemTypes.PrincipalChanged)
            .WithProblemTypes(
                StatusCodes.Status503ServiceUnavailable,
                AnalyticsProblemTypes.Unavailable,
                ProblemTypes.IdentityUnavailable);
    }

    private static async Task<IResult> LoadAsync(
        HttpContext context,
        AnalyticsDashboardService dashboard,
        ICurrentUserAccessor currentUser,
        IDisplayLocaleResolver locales,
        CancellationToken cancellationToken)
    {
        var user = currentUser.GetRequired();
        var displayLocale = locales.Resolve(
            user.Locale,
            context.Request.Headers.AcceptLanguage is { Count: > 0 } acceptLanguage ? acceptLanguage.ToString() : null);

        var load = await dashboard.LoadAsync(user.UserId, displayLocale, cancellationToken);
        return load switch
        {
            { Response: { } response } => TypedResults.Ok(response),
            { Unavailable: { } token } => AnalyticsProblems.Unavailable(token),
            _ => throw new InvalidOperationException("A dashboard load has a response or an unavailable state.")
        };
    }
}
