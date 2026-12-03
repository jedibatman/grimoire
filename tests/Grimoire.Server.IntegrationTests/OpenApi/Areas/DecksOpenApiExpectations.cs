using System.Text.Json;

namespace Grimoire.Server.IntegrationTests.OpenApi.Areas;

/// <summary>Decks, their entries and commanders, and the deck import.</summary>
internal sealed class DecksOpenApiExpectations : IAppOpenApiAreaExpectations
{
    public string Area => "decks";

    public IReadOnlyList<string> PathPrefixes { get; } = ["/app-api/decks"];

    public string Tag => "Decks";

    public IReadOnlyList<string> Paths { get; } =
    [
        "/app-api/decks",
        "/app-api/decks/{id}",
        "/app-api/decks/{id}/commanders",
        "/app-api/decks/{id}/commanders/{commanderId}",
        "/app-api/decks/{id}/entries",
        "/app-api/decks/{id}/entries/{entryId}",
        "/app-api/decks/{id}/import/apply",
        "/app-api/decks/{id}/import/preview",
        "/app-api/decks/{id}/import/preview-file",
    ];

    public IReadOnlyList<(string Key, string[] Types)> ProblemTypes { get; } =
    [
        ("get /app-api/decks 401", ["urn:grimoire:problem:unauthenticated"]),
        ("get /app-api/decks 503", ["urn:grimoire:problem:decks-unavailable", "urn:grimoire:problem:identity-unavailable"]),
        ("post /app-api/decks 400", ["urn:grimoire:problem:validation", "urn:grimoire:problem:antiforgery"]),
        ("post /app-api/decks 401", ["urn:grimoire:problem:unauthenticated"]),
        ("post /app-api/decks 409", ["urn:grimoire:problem:principal-changed", "urn:grimoire:problem:deck-conflict", "urn:grimoire:problem:deck-import-stale"]),
        ("post /app-api/decks 413", ["urn:grimoire:problem:payload-too-large"]),
        ("post /app-api/decks 422", ["urn:grimoire:problem:deck-import-incomplete"]),
        ("post /app-api/decks 503", ["urn:grimoire:problem:decks-unavailable", "urn:grimoire:problem:identity-unavailable"]),
        ("get /app-api/decks/{id} 401", ["urn:grimoire:problem:unauthenticated"]),
        ("get /app-api/decks/{id} 404", ["urn:grimoire:problem:deck-not-found"]),
        ("get /app-api/decks/{id} 503", ["urn:grimoire:problem:decks-unavailable", "urn:grimoire:problem:identity-unavailable"]),
        ("patch /app-api/decks/{id} 400", ["urn:grimoire:problem:validation", "urn:grimoire:problem:antiforgery"]),
        ("patch /app-api/decks/{id} 401", ["urn:grimoire:problem:unauthenticated"]),
        ("patch /app-api/decks/{id} 404", ["urn:grimoire:problem:deck-not-found"]),
        ("patch /app-api/decks/{id} 409", ["urn:grimoire:problem:principal-changed", "urn:grimoire:problem:deck-conflict"]),
        ("patch /app-api/decks/{id} 413", ["urn:grimoire:problem:payload-too-large"]),
        ("patch /app-api/decks/{id} 503", ["urn:grimoire:problem:decks-unavailable", "urn:grimoire:problem:identity-unavailable"]),
        ("delete /app-api/decks/{id} 400", ["urn:grimoire:problem:antiforgery"]),
        ("delete /app-api/decks/{id} 401", ["urn:grimoire:problem:unauthenticated"]),
        ("delete /app-api/decks/{id} 404", ["urn:grimoire:problem:deck-not-found"]),
        ("delete /app-api/decks/{id} 409", ["urn:grimoire:problem:principal-changed", "urn:grimoire:problem:deck-conflict"]),
        ("delete /app-api/decks/{id} 503", ["urn:grimoire:problem:decks-unavailable", "urn:grimoire:problem:identity-unavailable"]),
        ("post /app-api/decks/{id}/commanders 400", ["urn:grimoire:problem:validation", "urn:grimoire:problem:antiforgery"]),
        ("post /app-api/decks/{id}/commanders 401", ["urn:grimoire:problem:unauthenticated"]),
        ("post /app-api/decks/{id}/commanders 404", ["urn:grimoire:problem:deck-not-found"]),
        ("post /app-api/decks/{id}/commanders 409", ["urn:grimoire:problem:principal-changed", "urn:grimoire:problem:deck-conflict"]),
        ("post /app-api/decks/{id}/commanders 413", ["urn:grimoire:problem:payload-too-large"]),
        ("post /app-api/decks/{id}/commanders 503", ["urn:grimoire:problem:decks-unavailable", "urn:grimoire:problem:identity-unavailable"]),
        ("delete /app-api/decks/{id}/commanders/{commanderId} 400", ["urn:grimoire:problem:antiforgery"]),
        ("delete /app-api/decks/{id}/commanders/{commanderId} 401", ["urn:grimoire:problem:unauthenticated"]),
        ("delete /app-api/decks/{id}/commanders/{commanderId} 404", ["urn:grimoire:problem:deck-not-found", "urn:grimoire:problem:deck-item-not-found"]),
        ("delete /app-api/decks/{id}/commanders/{commanderId} 409", ["urn:grimoire:problem:principal-changed", "urn:grimoire:problem:deck-conflict"]),
        ("delete /app-api/decks/{id}/commanders/{commanderId} 503", ["urn:grimoire:problem:decks-unavailable", "urn:grimoire:problem:identity-unavailable"]),
        ("put /app-api/decks/{id}/entries 400", ["urn:grimoire:problem:validation", "urn:grimoire:problem:antiforgery"]),
        ("put /app-api/decks/{id}/entries 401", ["urn:grimoire:problem:unauthenticated"]),
        ("put /app-api/decks/{id}/entries 404", ["urn:grimoire:problem:deck-not-found"]),
        ("put /app-api/decks/{id}/entries 409", ["urn:grimoire:problem:principal-changed", "urn:grimoire:problem:deck-conflict"]),
        ("put /app-api/decks/{id}/entries 413", ["urn:grimoire:problem:payload-too-large"]),
        ("put /app-api/decks/{id}/entries 503", ["urn:grimoire:problem:decks-unavailable", "urn:grimoire:problem:identity-unavailable"]),
        ("patch /app-api/decks/{id}/entries/{entryId} 400", ["urn:grimoire:problem:validation", "urn:grimoire:problem:antiforgery"]),
        ("patch /app-api/decks/{id}/entries/{entryId} 401", ["urn:grimoire:problem:unauthenticated"]),
        ("patch /app-api/decks/{id}/entries/{entryId} 404", ["urn:grimoire:problem:deck-not-found", "urn:grimoire:problem:deck-item-not-found"]),
        ("patch /app-api/decks/{id}/entries/{entryId} 409", ["urn:grimoire:problem:principal-changed", "urn:grimoire:problem:deck-conflict"]),
        ("patch /app-api/decks/{id}/entries/{entryId} 413", ["urn:grimoire:problem:payload-too-large"]),
        ("patch /app-api/decks/{id}/entries/{entryId} 503", ["urn:grimoire:problem:decks-unavailable", "urn:grimoire:problem:identity-unavailable"]),
        ("delete /app-api/decks/{id}/entries/{entryId} 400", ["urn:grimoire:problem:antiforgery"]),
        ("delete /app-api/decks/{id}/entries/{entryId} 401", ["urn:grimoire:problem:unauthenticated"]),
        ("delete /app-api/decks/{id}/entries/{entryId} 404", ["urn:grimoire:problem:deck-not-found", "urn:grimoire:problem:deck-item-not-found"]),
        ("delete /app-api/decks/{id}/entries/{entryId} 409", ["urn:grimoire:problem:principal-changed", "urn:grimoire:problem:deck-conflict"]),
        ("delete /app-api/decks/{id}/entries/{entryId} 503", ["urn:grimoire:problem:decks-unavailable", "urn:grimoire:problem:identity-unavailable"]),
        ("post /app-api/decks/{id}/import/apply 400", ["urn:grimoire:problem:validation", "urn:grimoire:problem:antiforgery"]),
        ("post /app-api/decks/{id}/import/apply 401", ["urn:grimoire:problem:unauthenticated"]),
        ("post /app-api/decks/{id}/import/apply 404", ["urn:grimoire:problem:deck-not-found"]),
        ("post /app-api/decks/{id}/import/apply 409", ["urn:grimoire:problem:principal-changed", "urn:grimoire:problem:deck-import-stale"]),
        ("post /app-api/decks/{id}/import/apply 413", ["urn:grimoire:problem:payload-too-large"]),
        ("post /app-api/decks/{id}/import/apply 422", ["urn:grimoire:problem:deck-import-incomplete"]),
        ("post /app-api/decks/{id}/import/apply 503", ["urn:grimoire:problem:decks-unavailable", "urn:grimoire:problem:identity-unavailable"]),
        ("post /app-api/decks/{id}/import/preview 400", ["urn:grimoire:problem:validation", "urn:grimoire:problem:antiforgery"]),
        ("post /app-api/decks/{id}/import/preview 401", ["urn:grimoire:problem:unauthenticated"]),
        ("post /app-api/decks/{id}/import/preview 404", ["urn:grimoire:problem:deck-not-found"]),
        ("post /app-api/decks/{id}/import/preview 409", ["urn:grimoire:problem:principal-changed"]),
        ("post /app-api/decks/{id}/import/preview 413", ["urn:grimoire:problem:payload-too-large"]),
        ("post /app-api/decks/{id}/import/preview 503", ["urn:grimoire:problem:decks-unavailable", "urn:grimoire:problem:identity-unavailable"]),
        ("post /app-api/decks/{id}/import/preview-file 400", ["urn:grimoire:problem:validation", "urn:grimoire:problem:antiforgery"]),
        ("post /app-api/decks/{id}/import/preview-file 401", ["urn:grimoire:problem:unauthenticated"]),
        ("post /app-api/decks/{id}/import/preview-file 404", ["urn:grimoire:problem:deck-not-found"]),
        ("post /app-api/decks/{id}/import/preview-file 409", ["urn:grimoire:problem:principal-changed"]),
        ("post /app-api/decks/{id}/import/preview-file 413", ["urn:grimoire:problem:payload-too-large"]),
        ("post /app-api/decks/{id}/import/preview-file 503", ["urn:grimoire:problem:decks-unavailable", "urn:grimoire:problem:identity-unavailable"]),
    ];

    public IEnumerable<string> CheckOperation(string path, string method, JsonElement operation) =>
        [.. AppOpenApiAreaRules.SessionOnly(path, method, operation), .. AppOpenApiAreaRules.Declares(path, method, operation, "503")];
}
