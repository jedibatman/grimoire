using System.Text.Json;

namespace Grimoire.Server.IntegrationTests.OpenApi.Areas;

/// <summary>The signed-in account: session, settings, sign-in methods, and external identity approvals.</summary>
internal sealed class AccountOpenApiExpectations : IAppOpenApiAreaExpectations
{
    public string Area => "account";

    public IReadOnlyList<string> PathPrefixes { get; } = ["/app-api/account"];

    public string Tag => "Account";

    public IReadOnlyList<string> Paths { get; } =
    [
        "/app-api/account/access-requests",
        "/app-api/account/antiforgery",
        "/app-api/account/email-changes",
        "/app-api/account/email-changes/consume",
        "/app-api/account/external-approvals/consume",
        "/app-api/account/external-approvals/preview",
        "/app-api/account/external-identities/{id}",
        "/app-api/account/locale",
        "/app-api/account/magic-links/consume",
        "/app-api/account/password",
        "/app-api/account/password-sessions",
        "/app-api/account/session",
        "/app-api/account/settings",
    ];

    public IReadOnlyList<(string Key, string[] Types)> ProblemTypes { get; } =
    [
        ("get /app-api/account/session 503", ["urn:grimoire:problem:identity-unavailable"]),
        ("delete /app-api/account/session 400", ["urn:grimoire:problem:antiforgery"]),
        ("delete /app-api/account/session 503", ["urn:grimoire:problem:identity-unavailable"]),
        ("get /app-api/account/antiforgery 503", ["urn:grimoire:problem:identity-unavailable"]),
        ("post /app-api/account/access-requests 400", ["urn:grimoire:problem:validation", "urn:grimoire:problem:antiforgery"]),
        ("post /app-api/account/access-requests 413", ["urn:grimoire:problem:payload-too-large"]),
        ("post /app-api/account/access-requests 429", ["urn:grimoire:problem:rate-limited"]),
        ("post /app-api/account/access-requests 503", ["urn:grimoire:problem:identity-unavailable"]),
        ("post /app-api/account/magic-links/consume 400", ["urn:grimoire:problem:invalid-link", "urn:grimoire:problem:antiforgery"]),
        ("post /app-api/account/magic-links/consume 413", ["urn:grimoire:problem:payload-too-large"]),
        ("post /app-api/account/magic-links/consume 503", ["urn:grimoire:problem:identity-unavailable"]),
        ("post /app-api/account/password-sessions 400", ["urn:grimoire:problem:antiforgery"]),
        ("post /app-api/account/password-sessions 401", ["urn:grimoire:problem:invalid-credentials"]),
        ("post /app-api/account/password-sessions 413", ["urn:grimoire:problem:payload-too-large"]),
        ("post /app-api/account/password-sessions 429", ["urn:grimoire:problem:rate-limited"]),
        ("post /app-api/account/password-sessions 503", ["urn:grimoire:problem:identity-unavailable"]),
        ("get /app-api/account/settings 401", ["urn:grimoire:problem:unauthenticated"]),
        ("get /app-api/account/settings 403", ["urn:grimoire:problem:reauthentication-required"]),
        ("get /app-api/account/settings 503", ["urn:grimoire:problem:identity-unavailable"]),
        ("post /app-api/account/email-changes/consume 400", ["urn:grimoire:problem:invalid-link", "urn:grimoire:problem:antiforgery"]),
        ("post /app-api/account/email-changes/consume 401", ["urn:grimoire:problem:unauthenticated"]),
        ("post /app-api/account/email-changes/consume 403", ["urn:grimoire:problem:reauthentication-required"]),
        ("post /app-api/account/email-changes/consume 413", ["urn:grimoire:problem:payload-too-large"]),
        ("post /app-api/account/email-changes/consume 503", ["urn:grimoire:problem:identity-unavailable"]),
        ("post /app-api/account/password 400", ["urn:grimoire:problem:validation", "urn:grimoire:problem:antiforgery"]),
        ("post /app-api/account/password 401", ["urn:grimoire:problem:unauthenticated"]),
        ("post /app-api/account/password 403", ["urn:grimoire:problem:reauthentication-required"]),
        ("post /app-api/account/password 409", ["urn:grimoire:problem:principal-changed"]),
        ("post /app-api/account/password 413", ["urn:grimoire:problem:payload-too-large"]),
        ("post /app-api/account/password 503", ["urn:grimoire:problem:identity-unavailable"]),
        ("put /app-api/account/locale 400", ["urn:grimoire:problem:validation", "urn:grimoire:problem:antiforgery"]),
        ("put /app-api/account/locale 401", ["urn:grimoire:problem:unauthenticated"]),
        ("put /app-api/account/locale 403", ["urn:grimoire:problem:reauthentication-required"]),
        ("put /app-api/account/locale 409", ["urn:grimoire:problem:principal-changed"]),
        ("put /app-api/account/locale 413", ["urn:grimoire:problem:payload-too-large"]),
        ("put /app-api/account/locale 503", ["urn:grimoire:problem:identity-unavailable"]),
        ("post /app-api/account/email-changes 400", ["urn:grimoire:problem:validation", "urn:grimoire:problem:antiforgery"]),
        ("post /app-api/account/email-changes 401", ["urn:grimoire:problem:unauthenticated"]),
        ("post /app-api/account/email-changes 403", ["urn:grimoire:problem:reauthentication-required"]),
        ("post /app-api/account/email-changes 409", ["urn:grimoire:problem:principal-changed"]),
        ("post /app-api/account/email-changes 413", ["urn:grimoire:problem:payload-too-large"]),
        ("post /app-api/account/email-changes 429", ["urn:grimoire:problem:rate-limited"]),
        ("post /app-api/account/email-changes 503", ["urn:grimoire:problem:identity-unavailable"]),
        ("post /app-api/account/external-approvals/preview 400", ["urn:grimoire:problem:invalid-link", "urn:grimoire:problem:antiforgery"]),
        ("post /app-api/account/external-approvals/preview 413", ["urn:grimoire:problem:payload-too-large"]),
        ("post /app-api/account/external-approvals/preview 429", ["urn:grimoire:problem:rate-limited"]),
        ("post /app-api/account/external-approvals/preview 503", ["urn:grimoire:problem:identity-unavailable"]),
        ("post /app-api/account/external-approvals/consume 400", ["urn:grimoire:problem:invalid-link", "urn:grimoire:problem:antiforgery"]),
        ("post /app-api/account/external-approvals/consume 409", ["urn:grimoire:problem:external-identity-unavailable"]),
        ("post /app-api/account/external-approvals/consume 413", ["urn:grimoire:problem:payload-too-large"]),
        ("post /app-api/account/external-approvals/consume 503", ["urn:grimoire:problem:identity-unavailable"]),
        ("delete /app-api/account/external-identities/{id} 400", ["urn:grimoire:problem:antiforgery"]),
        ("delete /app-api/account/external-identities/{id} 401", ["urn:grimoire:problem:unauthenticated"]),
        ("delete /app-api/account/external-identities/{id} 403", ["urn:grimoire:problem:reauthentication-required"]),
        ("delete /app-api/account/external-identities/{id} 404", ["urn:grimoire:problem:external-identity-not-found"]),
        ("delete /app-api/account/external-identities/{id} 409", ["urn:grimoire:problem:principal-changed", "urn:grimoire:problem:last-sign-in-method"]),
        ("delete /app-api/account/external-identities/{id} 503", ["urn:grimoire:problem:identity-unavailable"]),
    ];

    public IEnumerable<string> CheckOperation(string path, string method, JsonElement operation) =>
        AppOpenApiAreaRules.Declares(path, method, operation, "503");
}
