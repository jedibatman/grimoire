namespace Grimoire.Server.Http;

/// <summary>
/// Fixed RFC 9457 <c>type</c> URNs shared by target API endpoints. The browser maps
/// each to an <c>ApiProblem</c> kind, so a value never changes once published.
/// </summary>
internal static class ProblemTypes
{
    public const string Validation = "urn:grimoire:problem:validation";

    public const string Unauthenticated = "urn:grimoire:problem:unauthenticated";

    /// <summary><c>403</c>: a signed-in caller lacks the endpoint's policy.</summary>
    public const string Forbidden = "urn:grimoire:problem:forbidden";

    /// <summary><c>400</c>: a missing, invalid, or wrong-user antiforgery token.</summary>
    public const string Antiforgery = "urn:grimoire:problem:antiforgery";

    /// <summary><c>409</c>: the expected-user header is missing or names another user.</summary>
    public const string PrincipalChanged = "urn:grimoire:problem:principal-changed";

    /// <summary><c>429</c> with <c>Retry-After</c>: a rate limit refused the request.</summary>
    public const string RateLimited = "urn:grimoire:problem:rate-limited";

    /// <summary><c>503</c>: the identity readiness gate is closed.</summary>
    public const string IdentityUnavailable = TargetIdentityGate.IdentityUnavailableType;

    /// <summary><c>403</c>: the session's authentication is older than the endpoint allows.</summary>
    public const string ReauthenticationRequired = "urn:grimoire:problem:reauthentication-required";

    /// <summary>
    /// <c>400</c>: a link token is malformed, unknown, expired, consumed, or no longer
    /// matches its account. One response for every case, so it reveals nothing.
    /// </summary>
    public const string InvalidLink = "urn:grimoire:problem:invalid-link";

    /// <summary>
    /// <c>401</c> from password sign-in: an unknown email, a wrong password, or an
    /// account with no usable stored password. One response for every case.
    /// </summary>
    public const string InvalidCredentials = "urn:grimoire:problem:invalid-credentials";

    /// <summary><c>413</c>: an account request body is larger than 16 KiB.</summary>
    public const string PayloadTooLarge = "urn:grimoire:problem:payload-too-large";

    /// <summary><c>404</c>: an unlink names no external identity of the signed-in account.</summary>
    public const string ExternalIdentityNotFound = "urn:grimoire:problem:external-identity-not-found";

    /// <summary>
    /// <c>409</c>: an unlink would remove the last sign-in method of an account with no
    /// confirmed email and no other external identity.
    /// </summary>
    public const string LastSignInMethod = "urn:grimoire:problem:last-sign-in-method";

    /// <summary>
    /// <c>409</c>: an approval names an external identity that another account already
    /// links, or a provider this account already links. Nothing is linked or consumed.
    /// </summary>
    public const string ExternalIdentityUnavailable = "urn:grimoire:problem:external-identity-unavailable";
}
