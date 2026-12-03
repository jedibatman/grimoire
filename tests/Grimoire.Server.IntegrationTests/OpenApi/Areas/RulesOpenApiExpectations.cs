using System.Text.Json;

namespace Grimoire.Server.IntegrationTests.OpenApi.Areas;

/// <summary>The mechanic glossary, which carries the Playtests tag.</summary>
internal sealed class RulesOpenApiExpectations : IAppOpenApiAreaExpectations
{
    public string Area => "rules";

    public IReadOnlyList<string> PathPrefixes { get; } = ["/app-api/rules"];

    public string Tag => "Playtests";

    public IReadOnlyList<string> Paths { get; } =
    [
        "/app-api/rules/mtg/mechanics",
        "/app-api/rules/mtg/mechanics/{id}",
    ];

    public IReadOnlyList<(string Key, string[] Types)> ProblemTypes { get; } =
    [
        ("get /app-api/rules/mtg/mechanics 400", ["urn:grimoire:problem:validation"]),
        ("get /app-api/rules/mtg/mechanics 401", ["urn:grimoire:problem:unauthenticated"]),
        ("get /app-api/rules/mtg/mechanics 503", ["urn:grimoire:problem:identity-unavailable"]),
        ("get /app-api/rules/mtg/mechanics/{id} 401", ["urn:grimoire:problem:unauthenticated"]),
        ("get /app-api/rules/mtg/mechanics/{id} 404", ["urn:grimoire:problem:mechanic-not-found"]),
        ("get /app-api/rules/mtg/mechanics/{id} 503", ["urn:grimoire:problem:identity-unavailable"]),
    ];

    public IEnumerable<string> CheckOperation(string path, string method, JsonElement operation) =>
        [.. AppOpenApiAreaRules.SessionOnly(path, method, operation), .. AppOpenApiAreaRules.Declares(path, method, operation, "503")];
}
