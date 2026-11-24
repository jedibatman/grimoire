namespace Grimoire.Server.Features.Analytics.Internal.Http.Admin;

/// <summary>
/// <c>POST /app-api/admin/product-access/lookup</c>. The email is trimmed and lowercased; it
/// must be present, match <c>^[^@,;\s]+@[^@,;\s]+$</c>, and be at most 160 characters,
/// otherwise the answer is <c>400</c> validation under <c>email</c>. It travels in the body
/// so it never appears in a URL, and no answer echoes it back on a miss.
/// </summary>
internal sealed record AnalyticsProductAccessLookupRequest(string? Email);

/// <summary>
/// <c>PATCH /app-api/admin/product-access/users/{userId}</c>. Both members are required; a
/// missing one is <c>400</c> validation under its own key.
/// </summary>
/// <param name="ProductTier"><c>free</c> or <c>premium</c>.</param>
/// <param name="IsAdministrator">The new internal-administrator status.</param>
internal sealed record AnalyticsProductAccessUpdateRequest(string? ProductTier, bool? IsAdministrator);

/// <summary>
/// A looked-up account's access. <c>capabilities</c> is <c>["analytics"]</c> for
/// <c>premium</c> and empty for <c>free</c>.
/// </summary>
internal sealed record AnalyticsProductAccessSubject(
    Guid UserId,
    string Email,
    string ProductTier,
    IReadOnlyList<string> Capabilities,
    bool IsAdministrator);

/// <summary>
/// A <c>200</c> update (applied or unchanged): the account's access afterwards, and whether
/// the actor removed their own internal-administrator status, after which the console closes.
/// </summary>
internal sealed record AnalyticsProductAccessUpdateResponse(
    Guid UserId,
    string Email,
    string ProductTier,
    IReadOnlyList<string> Capabilities,
    bool IsAdministrator,
    bool ActorAdministratorRemoved);
