using System.Text.Json;

namespace Grimoire.Server.IntegrationTests.OpenApi.Areas;

/// <summary>The collection cards, the collection import, the owned count lookup, and exact add undo.</summary>
internal sealed class CollectionOpenApiExpectations : IAppOpenApiAreaExpectations
{
    public string Area => "collection";

    public IReadOnlyList<string> PathPrefixes { get; } = ["/app-api/collection"];

    public string Tag => "Collection";

    public IReadOnlyList<string> Paths { get; } =
    [
        "/app-api/collection/cards",
        "/app-api/collection/cards/{id}",
        "/app-api/collection/import/apply",
        "/app-api/collection/import/preview",
        "/app-api/collection/owned-counts",
        "/app-api/collection/undo-add",
    ];

    public IReadOnlyList<(string Key, string[] Types)> ProblemTypes { get; } =
    [
        ("get /app-api/collection/cards 400", ["urn:grimoire:problem:validation"]),
        ("get /app-api/collection/cards 401", ["urn:grimoire:problem:unauthenticated"]),
        ("get /app-api/collection/cards 503", ["urn:grimoire:problem:collection-unavailable", "urn:grimoire:problem:identity-unavailable"]),
        ("post /app-api/collection/cards 400", ["urn:grimoire:problem:validation", "urn:grimoire:problem:antiforgery"]),
        ("post /app-api/collection/cards 401", ["urn:grimoire:problem:unauthenticated"]),
        ("post /app-api/collection/cards 404", ["urn:grimoire:problem:collection-card-not-found"]),
        ("post /app-api/collection/cards 409", ["urn:grimoire:problem:collection-conflict", "urn:grimoire:problem:principal-changed"]),
        ("post /app-api/collection/cards 503", ["urn:grimoire:problem:collection-unavailable", "urn:grimoire:problem:identity-unavailable"]),
        ("get /app-api/collection/cards/{id} 401", ["urn:grimoire:problem:unauthenticated"]),
        ("get /app-api/collection/cards/{id} 404", ["urn:grimoire:problem:collection-card-not-found"]),
        ("get /app-api/collection/cards/{id} 503", ["urn:grimoire:problem:collection-unavailable", "urn:grimoire:problem:identity-unavailable"]),
        ("patch /app-api/collection/cards/{id} 400", ["urn:grimoire:problem:validation", "urn:grimoire:problem:antiforgery"]),
        ("patch /app-api/collection/cards/{id} 401", ["urn:grimoire:problem:unauthenticated"]),
        ("patch /app-api/collection/cards/{id} 404", ["urn:grimoire:problem:collection-card-not-found"]),
        ("patch /app-api/collection/cards/{id} 409", ["urn:grimoire:problem:collection-conflict", "urn:grimoire:problem:principal-changed"]),
        ("patch /app-api/collection/cards/{id} 503", ["urn:grimoire:problem:collection-unavailable", "urn:grimoire:problem:identity-unavailable"]),
        ("delete /app-api/collection/cards/{id} 400", ["urn:grimoire:problem:antiforgery"]),
        ("delete /app-api/collection/cards/{id} 401", ["urn:grimoire:problem:unauthenticated"]),
        ("delete /app-api/collection/cards/{id} 404", ["urn:grimoire:problem:collection-card-not-found"]),
        ("delete /app-api/collection/cards/{id} 409", ["urn:grimoire:problem:collection-conflict", "urn:grimoire:problem:principal-changed"]),
        ("delete /app-api/collection/cards/{id} 503", ["urn:grimoire:problem:collection-unavailable", "urn:grimoire:problem:identity-unavailable"]),
        ("post /app-api/collection/import/preview 400", ["urn:grimoire:problem:validation", "urn:grimoire:problem:antiforgery"]),
        ("post /app-api/collection/import/preview 401", ["urn:grimoire:problem:unauthenticated"]),
        ("post /app-api/collection/import/preview 409", ["urn:grimoire:problem:principal-changed"]),
        ("post /app-api/collection/import/preview 413", ["urn:grimoire:problem:payload-too-large"]),
        ("post /app-api/collection/import/preview 503", ["urn:grimoire:problem:collection-unavailable", "urn:grimoire:problem:identity-unavailable"]),
        ("post /app-api/collection/import/apply 400", ["urn:grimoire:problem:validation", "urn:grimoire:problem:antiforgery"]),
        ("post /app-api/collection/import/apply 401", ["urn:grimoire:problem:unauthenticated"]),
        ("post /app-api/collection/import/apply 409", ["urn:grimoire:problem:collection-import-stale", "urn:grimoire:problem:collection-conflict", "urn:grimoire:problem:principal-changed"]),
        ("post /app-api/collection/import/apply 413", ["urn:grimoire:problem:payload-too-large"]),
        ("post /app-api/collection/import/apply 422", ["urn:grimoire:problem:collection-import-incomplete"]),
        ("post /app-api/collection/import/apply 503", ["urn:grimoire:problem:collection-unavailable", "urn:grimoire:problem:identity-unavailable"]),
        ("get /app-api/collection/owned-counts 400", ["urn:grimoire:problem:validation"]),
        ("get /app-api/collection/owned-counts 401", ["urn:grimoire:problem:unauthenticated"]),
        ("get /app-api/collection/owned-counts 503", ["urn:grimoire:problem:collection-unavailable", "urn:grimoire:problem:identity-unavailable"]),
        ("post /app-api/collection/undo-add 400", ["urn:grimoire:problem:validation", "urn:grimoire:problem:antiforgery"]),
        ("post /app-api/collection/undo-add 401", ["urn:grimoire:problem:unauthenticated"]),
        ("post /app-api/collection/undo-add 409", ["urn:grimoire:problem:collection-conflict", "urn:grimoire:problem:principal-changed"]),
        ("post /app-api/collection/undo-add 413", ["urn:grimoire:problem:payload-too-large"]),
        ("post /app-api/collection/undo-add 503", ["urn:grimoire:problem:collection-unavailable", "urn:grimoire:problem:identity-unavailable"]),
    ];

    public IEnumerable<string> CheckOperation(string path, string method, JsonElement operation) =>
        [
            .. AppOpenApiAreaRules.SessionOnly(path, method, operation),
            .. AppOpenApiAreaRules.Declares(path, method, operation, "503"),
            .. (path, method) switch
            {
                ("/app-api/collection/cards", "get") =>
                    QueryParameters(path, method, operation, [("sort", false), ("q", false)]).Concat(Answers(path, method, operation, "CollectionBrowserListResponse")),
                ("/app-api/collection/owned-counts", "get") =>
                    QueryParameters(path, method, operation, [("oracle_card_ids", true)]).Concat(Answers(path, method, operation, "CollectionOwnedCountsResponse")),
                ("/app-api/collection/cards", "post") =>
                    Answers(path, method, operation, "CollectionBrowserCreateResponse", "201"),
                ("/app-api/collection/undo-add", "post") =>
                    Takes(path, method, operation, "CollectionUndoAddRequest").Concat(Answers(path, method, operation, "CollectionUndoAddResponse")),
                _ => []
            },
        ];

    /// <summary>The operation's parameters are exactly these string query parameters, in order, each required or not.</summary>
    private static IEnumerable<string> QueryParameters(string path, string method, JsonElement operation, (string Name, bool Required)[] expected)
    {
        var declared = operation.TryGetProperty("parameters", out var parameters)
            ? parameters.EnumerateArray()
                .Select(static parameter => (
                    Name: parameter.GetProperty("name").GetString()!,
                    In: parameter.GetProperty("in").GetString(),
                    Required: parameter.TryGetProperty("required", out var required) && required.GetBoolean(),
                    Type: parameter.GetProperty("schema").GetProperty("type").GetString()))
                .ToArray()
            : [];
        if (!declared.Select(static parameter => (parameter.Name, parameter.Required)).SequenceEqual(expected) ||
            declared.Any(static parameter => parameter is not { In: "query", Type: "string" }))
        {
            yield return $"{method} {path} declares the parameters [{string.Join(", ", declared.Select(static parameter => $"{parameter.In} {parameter.Name} {parameter.Type} required={parameter.Required}"))}].";
        }
    }

    /// <summary>The success JSON body, <c>200</c> unless <paramref name="status"/> says otherwise, is <paramref name="schema"/>.</summary>
    private static IEnumerable<string> Answers(string path, string method, JsonElement operation, string schema, string status = "200")
    {
        var reference = operation.GetProperty("responses").GetProperty(status).GetProperty("content").GetProperty("application/json")
            .GetProperty("schema").GetProperty("$ref").GetString();
        if (reference != $"#/components/schemas/{schema}")
        {
            yield return $"{method} {path} answers {reference}, not {schema}.";
        }
    }

    /// <summary>The required JSON request body is <paramref name="schema"/>.</summary>
    private static IEnumerable<string> Takes(string path, string method, JsonElement operation, string schema)
    {
        var body = operation.GetProperty("requestBody");
        var reference = body.GetProperty("content").GetProperty("application/json").GetProperty("schema").GetProperty("$ref").GetString();
        if (reference != $"#/components/schemas/{schema}" || !body.TryGetProperty("required", out var required) || !required.GetBoolean())
        {
            yield return $"{method} {path} takes {reference}, not a required {schema}.";
        }
    }
}
