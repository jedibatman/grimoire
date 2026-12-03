using System.Text.Json;

namespace Grimoire.Server.IntegrationTests.OpenApi.Areas;

/// <summary>The browser catalog reads, rules support included.</summary>
internal sealed class CatalogOpenApiExpectations : IAppOpenApiAreaExpectations
{
    private static readonly string[] RulesSupportUnavailableTypes =
    [
        "urn:grimoire:problem:catalog-unavailable",
        "urn:grimoire:problem:rules-support-unavailable",
        "urn:grimoire:problem:identity-unavailable",
    ];

    public string Area => "catalog";

    public IReadOnlyList<string> PathPrefixes { get; } = ["/app-api/catalog"];

    public string Tag => "Catalog";

    public IReadOnlyList<string> Paths { get; } =
    [
        "/app-api/catalog/mtg/cards",
        "/app-api/catalog/mtg/cards/{id}",
        "/app-api/catalog/mtg/cards/{id}/prints",
        "/app-api/catalog/mtg/cards/{id}/rules-support",
        "/app-api/catalog/mtg/filter-options",
        "/app-api/catalog/mtg/prints/{id}",
        "/app-api/catalog/mtg/rules-support/formats",
        "/app-api/catalog/mtg/rules-support/formats/{format}",
        "/app-api/catalog/mtg/rules-support/formats/{format}/cards",
    ];

    public IReadOnlyList<(string Key, string[] Types)> ProblemTypes { get; } =
    [
        ("get /app-api/catalog/mtg/cards 400", ["urn:grimoire:problem:validation"]),
        ("get /app-api/catalog/mtg/cards 401", ["urn:grimoire:problem:unauthenticated"]),
        ("get /app-api/catalog/mtg/cards 503", ["urn:grimoire:problem:catalog-unavailable", "urn:grimoire:problem:identity-unavailable"]),
        ("get /app-api/catalog/mtg/cards/{id} 400", ["urn:grimoire:problem:validation"]),
        ("get /app-api/catalog/mtg/cards/{id} 401", ["urn:grimoire:problem:unauthenticated"]),
        ("get /app-api/catalog/mtg/cards/{id} 404", ["urn:grimoire:problem:catalog-card-not-found"]),
        ("get /app-api/catalog/mtg/cards/{id} 503", ["urn:grimoire:problem:catalog-unavailable", "urn:grimoire:problem:identity-unavailable"]),
        ("get /app-api/catalog/mtg/cards/{id}/prints 400", ["urn:grimoire:problem:validation"]),
        ("get /app-api/catalog/mtg/cards/{id}/prints 401", ["urn:grimoire:problem:unauthenticated"]),
        ("get /app-api/catalog/mtg/cards/{id}/prints 404", ["urn:grimoire:problem:catalog-card-not-found"]),
        ("get /app-api/catalog/mtg/cards/{id}/prints 503", ["urn:grimoire:problem:catalog-unavailable", "urn:grimoire:problem:identity-unavailable"]),
        ("get /app-api/catalog/mtg/filter-options 401", ["urn:grimoire:problem:unauthenticated"]),
        ("get /app-api/catalog/mtg/filter-options 503", ["urn:grimoire:problem:catalog-unavailable", "urn:grimoire:problem:identity-unavailable"]),
        ("get /app-api/catalog/mtg/prints/{id} 400", ["urn:grimoire:problem:validation"]),
        ("get /app-api/catalog/mtg/prints/{id} 401", ["urn:grimoire:problem:unauthenticated"]),
        ("get /app-api/catalog/mtg/prints/{id} 404", ["urn:grimoire:problem:catalog-print-not-found"]),
        ("get /app-api/catalog/mtg/prints/{id} 503", ["urn:grimoire:problem:catalog-unavailable", "urn:grimoire:problem:identity-unavailable"]),
        ("get /app-api/catalog/mtg/cards/{id}/rules-support 400", ["urn:grimoire:problem:validation"]),
        ("get /app-api/catalog/mtg/cards/{id}/rules-support 401", ["urn:grimoire:problem:unauthenticated"]),
        ("get /app-api/catalog/mtg/cards/{id}/rules-support 404", ["urn:grimoire:problem:catalog-card-not-found"]),
        ("get /app-api/catalog/mtg/cards/{id}/rules-support 503", RulesSupportUnavailableTypes),
        ("get /app-api/catalog/mtg/rules-support/formats 401", ["urn:grimoire:problem:unauthenticated"]),
        ("get /app-api/catalog/mtg/rules-support/formats 503", RulesSupportUnavailableTypes),
        ("get /app-api/catalog/mtg/rules-support/formats/{format} 401", ["urn:grimoire:problem:unauthenticated"]),
        ("get /app-api/catalog/mtg/rules-support/formats/{format} 404", ["urn:grimoire:problem:catalog-format-not-found"]),
        ("get /app-api/catalog/mtg/rules-support/formats/{format} 503", RulesSupportUnavailableTypes),
        ("get /app-api/catalog/mtg/rules-support/formats/{format}/cards 400", ["urn:grimoire:problem:validation"]),
        ("get /app-api/catalog/mtg/rules-support/formats/{format}/cards 401", ["urn:grimoire:problem:unauthenticated"]),
        ("get /app-api/catalog/mtg/rules-support/formats/{format}/cards 404", ["urn:grimoire:problem:catalog-format-not-found"]),
        ("get /app-api/catalog/mtg/rules-support/formats/{format}/cards 503", RulesSupportUnavailableTypes),
    ];

    public IEnumerable<string> CheckOperation(string path, string method, JsonElement operation) =>
        AppOpenApiAreaRules.SessionOnly(path, method, operation);
}
