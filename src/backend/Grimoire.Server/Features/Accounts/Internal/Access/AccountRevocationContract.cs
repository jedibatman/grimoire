using Grimoire.Server.Features.Accounts.Internal.Persistence;
using Microsoft.EntityFrameworkCore;
using OpenIddict.EntityFrameworkCore.Models;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Grimoire.Server.Features.Accounts.Internal.Access;

/// <summary>
/// The Accounts revocation contract (design Decisions 7 and 12): revokes every credential
/// a user holds, inside the caller's transaction, so the revocation commits or rolls back
/// with the change that requires it. Password replacement (Task 4.2) calls it. It deletes
/// the user's browser sessions and one-time tokens through the lineage-locked
/// <see cref="AccountRevocation.RevokeSessionsAndOneTimeTokensAsync"/>, then marks every
/// OpenIddict authorization and token whose subject is the user as revoked. Bearer
/// validation checks each token's stored entry and authorization, so the user's access
/// and refresh tokens stop working as soon as the transaction commits.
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

        // The provider's subject is the internal user ID (design Decision 12). These run on
        // the caller's context, so they join its transaction; OpenIddict's own
        // RevokeBySubjectAsync would run on another context outside it. A new concurrency
        // token makes an in-flight OpenIddict update of the same row (a code redemption or
        // refresh racing this revocation) fail instead of overwriting the revoked status.
        var subject = userId.ToString("D");
        var concurrencyToken = Guid.NewGuid().ToString();
        await db.Set<OpenIddictEntityFrameworkCoreAuthorization>()
            .Where(authorization => authorization.Subject == subject && authorization.Status != Statuses.Revoked)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(authorization => authorization.Status, Statuses.Revoked)
                    .SetProperty(authorization => authorization.ConcurrencyToken, concurrencyToken),
                cancellationToken);
        await db.Set<OpenIddictEntityFrameworkCoreToken>()
            .Where(token => token.Subject == subject && token.Status != Statuses.Revoked)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(token => token.Status, Statuses.Revoked)
                    .SetProperty(token => token.ConcurrencyToken, concurrencyToken),
                cancellationToken);
    }
}
