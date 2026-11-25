using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Features.Analytics.Internal.Usage;
using Grimoire.Server.Http;

namespace Grimoire.Server.Features.Analytics.Internal.Http.Usage;

/// <summary>
/// <c>GET /app-api/admin/analytics/usage</c>, the console's usage section:
/// <list type="bullet">
/// <item><b>Pipeline.</b> Session only, through <see cref="AccountsPolicies.InternalAdministrator"/>,
/// which reads administrator status from the persisted user on every request, so a bearer
/// token gets <c>401</c> and a non-administrator <c>403</c>. The route is safe, so the request
/// protection the group attaches never runs. The handler then consults the analytics gate
/// (<c>503</c> <c>analytics-unavailable</c> with <c>analyticsState</c> <c>absent</c> or
/// <c>incompatible</c>) and answers <c>200</c>, each source with its own status.</item>
/// <item><b>Redaction.</b> No row carries a user identity or a metadata value.</item>
/// </list>
/// The route is literal, so it outranks the <c>/app-api/{**path}</c> fallback.
/// </summary>
internal static class AnalyticsUsageEndpoints
{
    public const string Prefix = "/app-api/admin/analytics";
    public const string UsagePath = Prefix + "/usage";

    private const string ProblemContentType = "application/problem+json";

    /// <summary>Maps the route; the analytics module calls this from its endpoint mapping.</summary>
    public static void Map(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var group = endpoints
            .MapGroup(Prefix)
            .RequireAuthorization(AccountsPolicies.InternalAdministrator)
            .RequireAppApiRequestProtection()
            .WithTags(OpenApiDocuments.AdminTag);

        group
            .MapGet("/usage", LoadAsync)
            .WithName("LoadAdminAnalyticsUsage")
            .WithSummary("Load product-event and snapshot usage for the operator console")
            .Produces<AnalyticsUsageResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized, ProblemContentType)
            .ProducesProblem(StatusCodes.Status403Forbidden, ProblemContentType)
            .Produces<AnalyticsUnavailableProblem>(StatusCodes.Status503ServiceUnavailable, ProblemContentType)
            .WithProblemTypes(StatusCodes.Status401Unauthorized, ProblemTypes.Unauthenticated)
            .WithProblemTypes(StatusCodes.Status403Forbidden, ProblemTypes.Forbidden)
            .WithProblemTypes(
                StatusCodes.Status503ServiceUnavailable,
                AnalyticsProblemTypes.Unavailable,
                ProblemTypes.IdentityUnavailable);
    }

    private static async Task<IResult> LoadAsync(AnalyticsUsageService usage, CancellationToken cancellationToken)
    {
        var result = await usage.LoadAsync(cancellationToken);
        return result.Usage is { } response
            ? TypedResults.Ok(response)
            : AnalyticsProblems.Unavailable(result.State);
    }
}
