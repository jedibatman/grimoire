using System.Text.Json.Serialization;
using Grimoire.Server.Features.Analytics.Internal.Persistence;
using Grimoire.Server.Http;

namespace Grimoire.Server.Features.Analytics.Internal.Http;

// Feature-owned transport DTOs for /app-api/analytics/** and the analytics console routes.
// Their type names are the OpenAPI schema names the browser contract is generated from.
// Every member is camelCase, and every decimal is a string.

/// <summary>Fixed Problem Details <c>type</c> URNs and members of the analytics routes.</summary>
internal static class AnalyticsProblemTypes
{
    /// <summary>
    /// <c>503</c>: the analytics gate failed (dashboard, events, and usage) or the dashboard's
    /// load capture failed.
    /// </summary>
    public const string Unavailable = "urn:grimoire:problem:analytics-unavailable";

    /// <summary><c>404</c>: no account matches a product-access lookup or update.</summary>
    public const string AccountNotFound = "urn:grimoire:problem:account-not-found";

    /// <summary>The analytics-unavailable member carrying the state token.</summary>
    public const string StateMember = "analyticsState";
}

/// <summary>The <c>analyticsState</c> tokens of an analytics-unavailable answer.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<AnalyticsUnavailableStateToken>))]
internal enum AnalyticsUnavailableStateToken
{
    /// <summary>The analytics tables do not exist.</summary>
    [JsonStringEnumMemberName("absent")]
    Absent,

    /// <summary>The analytics shape or the database marker does not match this build.</summary>
    [JsonStringEnumMemberName("incompatible")]
    Incompatible,

    /// <summary>The dashboard's load capture found the collection unavailable.</summary>
    [JsonStringEnumMemberName("collection-unavailable")]
    CollectionUnavailable,

    /// <summary>The dashboard's load capture failed.</summary>
    [JsonStringEnumMemberName("capture-failed")]
    CaptureFailed
}

/// <summary>
/// Documents the analytics <c>503</c> body in the application document. The runtime body is
/// written by the shared Problem Details service with the same members. The
/// identity-unavailable <c>503</c> carries only the first five, so <c>analyticsState</c> is
/// optional rather than nullable. The events and usage routes answer only
/// <c>absent</c> or <c>incompatible</c>.
/// </summary>
internal sealed record AnalyticsUnavailableProblem(
    string Type,
    string Title,
    int Status,
    string Instance,
    string TraceId)
{
    /// <summary>Present only on the analytics <c>503</c>.</summary>
    public AnalyticsUnavailableStateToken AnalyticsState { get; init; }
}

/// <summary>
/// The analytics routes' shared Problem answers, so the dashboard, events, usage, and
/// product-access routes all answer the same title, type, and members.
/// </summary>
internal static class AnalyticsProblems
{
    /// <summary>The analytics-unavailable title.</summary>
    public const string UnavailableTitle = "Analytics is unavailable.";

    /// <summary>The account-not-found title.</summary>
    public const string AccountNotFoundTitle = "No account matches.";

    /// <summary>The <c>503</c> for a closed analytics gate: <c>absent</c> or <c>incompatible</c>.</summary>
    public static IResult Unavailable(AnalyticsState state) =>
        Unavailable(state switch
        {
            AnalyticsState.Absent => AnalyticsUnavailableStateToken.Absent,
            AnalyticsState.Incompatible => AnalyticsUnavailableStateToken.Incompatible,
            _ => throw new ArgumentOutOfRangeException(nameof(state), state, "An available gate has no unavailable answer.")
        });

    /// <summary>The <c>503</c> with a given state token, including the dashboard's capture failures.</summary>
    public static IResult Unavailable(AnalyticsUnavailableStateToken token) =>
        ProblemResults.Problem(
            StatusCodes.Status503ServiceUnavailable,
            UnavailableTitle,
            AnalyticsProblemTypes.Unavailable,
            ProblemDetailsInstances.AppApi,
            new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                [AnalyticsProblemTypes.StateMember] = Token(token)
            });

    /// <summary>The <c>404</c> for a product-access lookup or update that matches no account.</summary>
    public static IResult AccountNotFound() =>
        ProblemResults.Problem(
            StatusCodes.Status404NotFound,
            AccountNotFoundTitle,
            AnalyticsProblemTypes.AccountNotFound,
            ProblemDetailsInstances.AppApi);

    private static string Token(AnalyticsUnavailableStateToken token) => token switch
    {
        AnalyticsUnavailableStateToken.Absent => "absent",
        AnalyticsUnavailableStateToken.Incompatible => "incompatible",
        AnalyticsUnavailableStateToken.CollectionUnavailable => "collection-unavailable",
        AnalyticsUnavailableStateToken.CaptureFailed => "capture-failed",
        _ => throw new ArgumentOutOfRangeException(nameof(token), token, null)
    };
}
