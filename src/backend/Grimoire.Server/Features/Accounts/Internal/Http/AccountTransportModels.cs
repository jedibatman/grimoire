using System.Text.Json.Serialization;

namespace Grimoire.Server.Features.Accounts.Internal.Http;

// Feature-owned transport DTOs for /app-api/account. Their type names are the OpenAPI
// schema names the browser contract is generated from.

/// <summary>
/// <c>GET /app-api/account/session</c>. Anonymous: only <c>authenticated</c> (false),
/// <c>isAdministrator</c> (false), <c>hasAnalyticsCapability</c> (false), and
/// <c>providers</c>; the user members are omitted. Signed in: the user ID, the user's own
/// current email (the read-only reauthentication prefill, never a server-side equality
/// check), and when the ten-minute settings window ends. <c>isAdministrator</c> and
/// <c>hasAnalyticsCapability</c> are always present: the persisted user's current
/// internal-administrator status, and whether its persisted product tier grants the
/// analytics capability by the rule the capability policy applies, both read with the
/// session on every request (never a claim). They only route the browser; the server still
/// authorizes every administrator and analytics call. Providers are listed by slug and
/// label only.
/// </summary>
internal sealed record AccountSessionStatus(
    bool Authenticated,
    bool IsAdministrator,
    bool HasAnalyticsCapability,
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

/// <summary>
/// <c>POST /app-api/account/password-sessions</c>: the password compatibility sign-in. Any
/// failure is the one generic <c>invalid-credentials</c> answer. <c>remember</c> defaults
/// to a browser-session cookie; <c>returnUrl</c> is validated and returned as <c>next</c>.
/// </summary>
internal sealed record AccountPasswordSessionRequest(
    string Email,
    string Password,
    bool Remember = false,
    string? ReturnUrl = null);

/// <summary>
/// <c>POST /app-api/account/password</c>: replaces the password after an authentication
/// in the preceding 20 minutes. The confirmation is checked only when supplied.
/// </summary>
internal sealed record AccountPasswordReplacement(string Password, string? PasswordConfirmation = null);

/// <summary>A supported account locale.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<AccountLocale>))]
internal enum AccountLocale
{
    [JsonStringEnumMemberName("en-US")]
    EnUs,

    [JsonStringEnumMemberName("en-GB")]
    EnGb
}

/// <summary>
/// <c>GET /app-api/account/settings</c>: the signed-in account's email, its resolved
/// locale, its linked external identities, and the configured providers it can still
/// link (each by slug and label only).
/// </summary>
internal sealed record AccountSettings(
    string Email,
    AccountLocale Locale,
    IReadOnlyList<AccountLinkedIdentity> Identities,
    IReadOnlyList<AccountExternalProvider> LinkableProviders);

/// <summary>One linked external identity: its ID, provider slug, display label, and the email it reported, if any.</summary>
internal sealed record AccountLinkedIdentity(Guid Id, string Provider, string Label, string? Email);

/// <summary><c>PUT /app-api/account/locale</c>: <c>en-US</c> or <c>en-GB</c>, exactly.</summary>
internal sealed record AccountLocalePreference(string Locale);

/// <summary><c>POST /app-api/account/email-changes</c>: the proposed new email.</summary>
internal sealed record AccountEmailChangeRequest(string Email);

/// <summary><c>POST /app-api/account/email-changes/consume</c>: the token from the mailed link.</summary>
internal sealed record AccountEmailChangeConsumption(string Token);

/// <summary>
/// <c>POST /app-api/account/external-approvals/preview</c> and <c>/consume</c>: the token
/// from the mailed approval link, only ever in the JSON body.
/// </summary>
internal sealed record AccountExternalApprovalToken(string Token);

/// <summary>A valid approval link's provider label, and nothing else about the account or identity.</summary>
internal sealed record AccountExternalApprovalPreview(string Label);

/// <summary>
/// <c>POST /auth/{slug}</c>, a browser form post: the antiforgery token from
/// <c>GET /app-api/account/antiforgery</c>, and an optional local return path that an
/// unacceptable value replaces with <c>/</c>.
/// </summary>
internal sealed record ExternalSignInStartForm(
    [property: JsonPropertyName("__RequestVerificationToken")] string RequestVerificationToken,
    string? ReturnUrl = null);

/// <summary>
/// <c>POST /auth/{slug}/link</c>, a browser form post: the antiforgery token fetched for
/// the signed-in session. The return path is always <c>/users/settings</c>.
/// </summary>
internal sealed record ExternalLinkStartForm(
    [property: JsonPropertyName("__RequestVerificationToken")] string RequestVerificationToken);
