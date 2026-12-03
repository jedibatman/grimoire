using System.Text.Json;

namespace Grimoire.Server.IntegrationTests.OpenApi.Areas;

/// <summary>The external sign-in and link navigations.</summary>
internal sealed class SignInOpenApiExpectations : IAppOpenApiAreaExpectations
{
    public string Area => "sign-in";

    public IReadOnlyList<string> PathPrefixes { get; } = ["/auth"];

    public string Tag => "ExternalSignIn";

    public IReadOnlyList<string> Paths { get; } =
    [
        "/auth/{slug}",
        "/auth/{slug}/complete",
        "/auth/{slug}/link",
    ];

    public IReadOnlyList<(string Key, string[] Types)> ProblemTypes { get; } = [];

    public IEnumerable<string> CheckOperation(string path, string method, JsonElement operation) =>
        AppOpenApiAreaRules.Statuses(path, method, operation, ["302", "303"]);
}
