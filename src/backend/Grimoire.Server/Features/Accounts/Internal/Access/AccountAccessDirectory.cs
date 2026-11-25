using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Features.Accounts.Internal.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Grimoire.Server.Features.Accounts.Internal.Access;

/// <summary>
/// The read-only account access lookup over <see cref="AccountsDbContext"/>, without
/// tracking. It answers whatever the account's confirmation state and never writes.
/// </summary>
internal sealed class AccountAccessDirectory(IDbContextFactory<AccountsDbContext> contexts) : IAccountAccessDirectory
{
    public async Task<AccountAccessSubject?> FindByEmailAsync(string email, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(email);

        // An address that fails the Accounts email rules cannot belong to a user.
        var (normalized, _) = AccountEmails.Normalize(email);
        if (normalized is null)
        {
            return null;
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);

        // email is citext, so the comparison ignores case as the unique index does.
        return await db.Users
            .AsNoTracking()
            .Where(user => user.Email == normalized)
            .Select(static user => new AccountAccessSubject(user.Id, user.Email, user.IsAdmin, user.ProductTier))
            .SingleOrDefaultAsync(cancellationToken);
    }

    public async Task<AccountAccessSubject?> GetAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);

        return await db.Users
            .AsNoTracking()
            .Where(user => user.Id == userId)
            .Select(static user => new AccountAccessSubject(user.Id, user.Email, user.IsAdmin, user.ProductTier))
            .SingleOrDefaultAsync(cancellationToken);
    }
}
