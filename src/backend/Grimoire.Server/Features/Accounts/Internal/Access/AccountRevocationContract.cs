using Grimoire.Server.Features.Accounts.Internal.Persistence;

namespace Grimoire.Server.Features.Accounts.Internal.Access;

/// <summary>
/// The Accounts revocation contract (design Decision 7): revokes every credential a
/// user holds, inside the caller's transaction, so the revocation commits or rolls back
/// with the change that requires it. Password replacement (Task 4.2) calls it. Today it
/// deletes the user's browser sessions and one-time tokens through the lineage-locked
/// <see cref="AccountRevocation.RevokeSessionsAndOneTimeTokensAsync"/>; Task 6.3 extends
/// the implementation to the user's OpenIddict authorizations and tokens, so no caller
/// changes when it does.
/// </summary>
internal interface IAccountRevocation
{
    /// <summary>Revokes every credential of <paramref name="userId"/>. The caller must hold an open transaction.</summary>
    Task RevokeAllAsync(AccountsDbContext db, Guid userId, CancellationToken cancellationToken);
}

internal sealed class AccountCredentialRevocation : IAccountRevocation
{
    public async Task RevokeAllAsync(AccountsDbContext db, Guid userId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);

        if (db.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("Credential revocation needs the caller's open transaction.");
        }

        await AccountRevocation.RevokeSessionsAndOneTimeTokensAsync(db, userId, cancellationToken);
    }
}
