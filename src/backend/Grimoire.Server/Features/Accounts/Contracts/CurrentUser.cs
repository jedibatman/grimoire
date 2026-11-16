namespace Grimoire.Server.Features.Accounts.Contracts;

/// <summary>
/// The caller's persisted user, resolved once per request (design Decision 13).
/// Administrator status and product tier come from the database, never from a claim.
/// </summary>
public sealed record CurrentUser(
    Guid UserId,
    bool IsAdministrator,
    string ProductTier,
    string? Locale);

/// <summary>
/// The only way another feature reads the caller. It resolves only on an endpoint that
/// declares an <see cref="AccountsPolicies"/> policy, and throws anywhere else, so an
/// endpoint cannot read a user its own authorization never required.
/// </summary>
public interface ICurrentUserAccessor
{
    /// <exception cref="InvalidOperationException">
    /// The current endpoint declares no Accounts policy, or no persisted user was
    /// resolved for the request.
    /// </exception>
    CurrentUser GetRequired();
}
