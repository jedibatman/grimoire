using System.Text.Json;

namespace Grimoire.Server.IntegrationTests.OpenApi.Areas;

/// <summary>The analytics dashboard and product events.</summary>
internal sealed class AnalyticsOpenApiExpectations : IAppOpenApiAreaExpectations
{
    public string Area => "analytics";

    public IReadOnlyList<string> PathPrefixes { get; } = ["/app-api/analytics"];

    public string Tag => "Analytics";

    public IReadOnlyList<string> Paths { get; } =
    [
        "/app-api/analytics/dashboard",
        "/app-api/analytics/events",
    ];

    public IReadOnlyList<(string Key, string[] Types)> ProblemTypes { get; } =
    [
        ("post /app-api/analytics/dashboard 400", ["urn:grimoire:problem:antiforgery"]),
        ("post /app-api/analytics/dashboard 401", ["urn:grimoire:problem:unauthenticated"]),
        ("post /app-api/analytics/dashboard 403", ["urn:grimoire:problem:forbidden"]),
        ("post /app-api/analytics/dashboard 409", ["urn:grimoire:problem:principal-changed"]),
        ("post /app-api/analytics/dashboard 503", ["urn:grimoire:problem:analytics-unavailable", "urn:grimoire:problem:identity-unavailable"]),
        ("post /app-api/analytics/events 400", ["urn:grimoire:problem:validation", "urn:grimoire:problem:antiforgery"]),
        ("post /app-api/analytics/events 401", ["urn:grimoire:problem:unauthenticated"]),
        ("post /app-api/analytics/events 409", ["urn:grimoire:problem:principal-changed"]),
        ("post /app-api/analytics/events 413", ["urn:grimoire:problem:payload-too-large"]),
        ("post /app-api/analytics/events 503", ["urn:grimoire:problem:analytics-unavailable", "urn:grimoire:problem:identity-unavailable"]),
    ];

    public IEnumerable<string> CheckOperation(string path, string method, JsonElement operation) =>
        [.. AppOpenApiAreaRules.SessionOnly(path, method, operation), .. AppOpenApiAreaRules.Declares(path, method, operation, "503")];
}
