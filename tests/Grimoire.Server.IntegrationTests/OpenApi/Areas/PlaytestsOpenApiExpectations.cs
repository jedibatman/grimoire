using System.Text.Json;

namespace Grimoire.Server.IntegrationTests.OpenApi.Areas;

/// <summary>Playtest readiness, sessions, and actions.</summary>
internal sealed class PlaytestsOpenApiExpectations : IAppOpenApiAreaExpectations
{
    public string Area => "playtests";

    public IReadOnlyList<string> PathPrefixes { get; } = ["/app-api/playtests"];

    public string Tag => "Playtests";

    public IReadOnlyList<string> Paths { get; } =
    [
        "/app-api/playtests/decks/{deckId}",
        "/app-api/playtests/decks/{deckId}/readiness",
        "/app-api/playtests/decks/{deckId}/sessions",
        "/app-api/playtests/sessions/{sessionId}",
        "/app-api/playtests/sessions/{sessionId}/actions",
        "/app-api/playtests/sessions/{sessionId}/advance",
    ];

    public IReadOnlyList<(string Key, string[] Types)> ProblemTypes { get; } =
    [
        ("get /app-api/playtests/decks/{deckId} 401", ["urn:grimoire:problem:unauthenticated"]),
        ("get /app-api/playtests/decks/{deckId} 404", ["urn:grimoire:problem:deck-not-found"]),
        ("get /app-api/playtests/decks/{deckId} 503", ["urn:grimoire:problem:playtest-unavailable", "urn:grimoire:problem:identity-unavailable", "urn:grimoire:problem:decks-unavailable"]),
        ("post /app-api/playtests/decks/{deckId}/readiness 400", ["urn:grimoire:problem:validation", "urn:grimoire:problem:antiforgery"]),
        ("post /app-api/playtests/decks/{deckId}/readiness 401", ["urn:grimoire:problem:unauthenticated"]),
        ("post /app-api/playtests/decks/{deckId}/readiness 404", ["urn:grimoire:problem:deck-not-found"]),
        ("post /app-api/playtests/decks/{deckId}/readiness 409", ["urn:grimoire:problem:principal-changed"]),
        ("post /app-api/playtests/decks/{deckId}/readiness 413", ["urn:grimoire:problem:payload-too-large"]),
        ("post /app-api/playtests/decks/{deckId}/readiness 503", ["urn:grimoire:problem:playtest-unavailable", "urn:grimoire:problem:identity-unavailable", "urn:grimoire:problem:decks-unavailable", "urn:grimoire:problem:catalog-unavailable"]),
        ("post /app-api/playtests/decks/{deckId}/sessions 400", ["urn:grimoire:problem:validation", "urn:grimoire:problem:antiforgery"]),
        ("post /app-api/playtests/decks/{deckId}/sessions 401", ["urn:grimoire:problem:unauthenticated"]),
        ("post /app-api/playtests/decks/{deckId}/sessions 404", ["urn:grimoire:problem:deck-not-found"]),
        ("post /app-api/playtests/decks/{deckId}/sessions 409", ["urn:grimoire:problem:principal-changed"]),
        ("post /app-api/playtests/decks/{deckId}/sessions 413", ["urn:grimoire:problem:payload-too-large"]),
        ("post /app-api/playtests/decks/{deckId}/sessions 422", ["urn:grimoire:problem:playtest-not-ready"]),
        ("post /app-api/playtests/decks/{deckId}/sessions 503", ["urn:grimoire:problem:playtest-unavailable", "urn:grimoire:problem:identity-unavailable", "urn:grimoire:problem:decks-unavailable", "urn:grimoire:problem:catalog-unavailable", "urn:grimoire:problem:playtest-capacity"]),
        ("get /app-api/playtests/sessions/{sessionId} 401", ["urn:grimoire:problem:unauthenticated"]),
        ("get /app-api/playtests/sessions/{sessionId} 404", ["urn:grimoire:problem:playtest-session-not-found"]),
        ("get /app-api/playtests/sessions/{sessionId} 503", ["urn:grimoire:problem:playtest-unavailable", "urn:grimoire:problem:identity-unavailable"]),
        ("delete /app-api/playtests/sessions/{sessionId} 400", ["urn:grimoire:problem:antiforgery"]),
        ("delete /app-api/playtests/sessions/{sessionId} 401", ["urn:grimoire:problem:unauthenticated"]),
        ("delete /app-api/playtests/sessions/{sessionId} 404", ["urn:grimoire:problem:playtest-session-not-found"]),
        ("delete /app-api/playtests/sessions/{sessionId} 409", ["urn:grimoire:problem:principal-changed"]),
        ("delete /app-api/playtests/sessions/{sessionId} 503", ["urn:grimoire:problem:playtest-unavailable", "urn:grimoire:problem:identity-unavailable"]),
        ("post /app-api/playtests/sessions/{sessionId}/actions 400", ["urn:grimoire:problem:validation", "urn:grimoire:problem:antiforgery"]),
        ("post /app-api/playtests/sessions/{sessionId}/actions 401", ["urn:grimoire:problem:unauthenticated"]),
        ("post /app-api/playtests/sessions/{sessionId}/actions 404", ["urn:grimoire:problem:playtest-session-not-found"]),
        ("post /app-api/playtests/sessions/{sessionId}/actions 409", ["urn:grimoire:problem:principal-changed", "urn:grimoire:problem:playtest-stale", "urn:grimoire:problem:playtest-state-conflict", "urn:grimoire:problem:playtest-command-reused"]),
        ("post /app-api/playtests/sessions/{sessionId}/actions 413", ["urn:grimoire:problem:payload-too-large"]),
        ("post /app-api/playtests/sessions/{sessionId}/actions 422", ["urn:grimoire:problem:playtest-action-rejected"]),
        ("post /app-api/playtests/sessions/{sessionId}/actions 503", ["urn:grimoire:problem:playtest-unavailable", "urn:grimoire:problem:identity-unavailable", "urn:grimoire:problem:decks-unavailable"]),
        ("post /app-api/playtests/sessions/{sessionId}/advance 400", ["urn:grimoire:problem:validation", "urn:grimoire:problem:antiforgery"]),
        ("post /app-api/playtests/sessions/{sessionId}/advance 401", ["urn:grimoire:problem:unauthenticated"]),
        ("post /app-api/playtests/sessions/{sessionId}/advance 404", ["urn:grimoire:problem:playtest-session-not-found"]),
        ("post /app-api/playtests/sessions/{sessionId}/advance 409", ["urn:grimoire:problem:principal-changed", "urn:grimoire:problem:playtest-stale", "urn:grimoire:problem:playtest-state-conflict", "urn:grimoire:problem:playtest-command-reused"]),
        ("post /app-api/playtests/sessions/{sessionId}/advance 413", ["urn:grimoire:problem:payload-too-large"]),
        ("post /app-api/playtests/sessions/{sessionId}/advance 422", ["urn:grimoire:problem:playtest-action-rejected"]),
        ("post /app-api/playtests/sessions/{sessionId}/advance 503", ["urn:grimoire:problem:playtest-unavailable", "urn:grimoire:problem:identity-unavailable", "urn:grimoire:problem:decks-unavailable"]),
    ];

    public IEnumerable<string> CheckOperation(string path, string method, JsonElement operation) =>
        [.. AppOpenApiAreaRules.SessionOnly(path, method, operation), .. AppOpenApiAreaRules.Declares(path, method, operation, "503")];
}
