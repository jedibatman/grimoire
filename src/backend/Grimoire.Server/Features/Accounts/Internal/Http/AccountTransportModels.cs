using System.Text.Json.Serialization;

namespace Grimoire.Server.Features.Accounts.Internal.Http;

// Feature-owned transport DTOs for /app-api/account. Their type names are the OpenAPI
// schema names the browser contract is generated from.

/// <summary>
/// <c>GET /app-api/account/session</c>. Anonymous: only <c>authenticated</c> (false) and
/// <c>providers</c>; the user members are omitted. Signed in: the user ID, the user's own current email (the
/// read-only reauthentication prefill, never a server-side equality check), and when
/// the ten-minute settings window ends. Providers are listed by slug and label only.
/// </summary>
internal sealed record AccountSessionStatus(
    bool Authenticated,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? UserId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Email,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? RecentAuthenticationExpiresAt,
    IReadOnlyList<AccountExternalProvider> Providers);

/// <summary>A configured upstream provider: its slug and display label, nothing else.</summary>
internal sealed record AccountExternalProvider(string Slug, string Label);

/// <summary>
/// <c>GET /app-api/account/antiforgery</c>: a request token bound to the current user.
/// Send it as <see cref="HeaderName"/> on unsafe JSON requests, or as
/// <see cref="FormFieldName"/> on a form post.
/// </summary>
internal sealed record AccountAntiforgeryToken(string Token, string HeaderName, string FormFieldName);

/// <summary>
/// <c>POST /app-api/account/access-requests</c>. <c>returnUrl</c> is optional; an
/// unacceptable one is replaced with <c>/</c>, never refused.
/// </summary>
internal sealed record AccountAccessRequest(string Email, string? ReturnUrl = null);

/// <summary>
/// <c>POST /app-api/account/magic-links/consume</c>. <c>remember</c> defaults to false: a
/// browser-session cookie with no <c>Expires</c>.
/// </summary>
internal sealed record AccountMagicLinkConsumption(string Token, bool Remember = false);

/// <summary>A successful sign-in: the new session user and the validated local path to go to next.</summary>
internal sealed record AccountSignIn(Guid UserId, string Next);
