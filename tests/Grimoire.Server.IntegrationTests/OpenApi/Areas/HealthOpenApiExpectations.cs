using System.Text.Json;

namespace Grimoire.Server.IntegrationTests.OpenApi.Areas;

/// <summary>The liveness and readiness probes.</summary>
internal sealed class HealthOpenApiExpectations : IAppOpenApiAreaExpectations
{
    public string Area => "health";

    public IReadOnlyList<string> PathPrefixes { get; } = ["/health"];

    public string Tag => "Health";

    public IReadOnlyList<string> Paths { get; } =
    [
        "/health/live",
        "/health/ready",
    ];

    public IReadOnlyList<(string Key, string[] Types)> ProblemTypes { get; } = [];

    public IEnumerable<string> CheckOperation(string path, string method, JsonElement operation) => [];
}
