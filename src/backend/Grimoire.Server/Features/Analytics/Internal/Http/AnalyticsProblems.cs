using System.Text.Json.Serialization;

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
