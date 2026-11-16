using Grimoire.Server.Features.Accounts.Internal.Access;
using Grimoire.Server.Features.Accounts.Internal.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Grimoire.Server.Features.Accounts.Internal.Sessions;

/// <summary>
/// A valid session row joined with its persisted user, read once per request. The
/// user's attributes come from <c>public.users</c>, never from the cookie.
/// </summary>
internal sealed record SessionPrincipal(
    Guid SessionId,
    Guid UserId,
    string Email,
    bool IsAdministrator,
    string ProductTier,
    string? Locale,
    DateTimeOffset CreatedAt,
    DateTimeOffset AuthenticatedAt,
    string AuthenticationMethod,
    DateTimeOffset ExpiresAt,
    bool Remember,
    DateTimeOffset? ReissuedAt,
    Guid LineageId);

/// <summary>The session reads and the reissue the authentication handler needs.</summary>
internal interface IBrowserSessionStore
{
    /// <summary>The unexpired session whose key digest is <paramref name="keyDigest"/>, with its user.</summary>
    Task<SessionPrincipal?> FindAsync(byte[] keyDigest, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>
    /// The single-winner reissue (design Decision 5): marks <paramref name="prior"/>
    /// reissued only if no other request already did, and inserts
    /// <paramref name="replacement"/> in the same transaction, under the lineage lock a
    /// sign-in or logout takes before deleting the lineage. Returns <c>false</c> when
    /// another request won; the prior row then stays valid and nothing is inserted.
    /// </summary>
    Task<bool> TryReissueAsync(
        SessionPrincipal prior,
        BrowserSession replacement,
        DateTimeOffset now,
        CancellationToken cancellationToken);
}

internal sealed class BrowserSessionStore(IDbContextFactory<AccountsDbContext> contexts) : IBrowserSessionStore
{
    public async Task<SessionPrincipal?> FindAsync(
        byte[] keyDigest,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);

        return await (
                from session in db.BrowserSessions.AsNoTracking()
                join user in db.Users.AsNoTracking() on session.UserId equals user.Id
                where session.KeyDigest == keyDigest && session.ExpiresAt > now
                select new SessionPrincipal(
                    session.Id,
                    user.Id,
                    user.Email,
                    user.IsAdmin,
                    user.ProductTier,
                    user.PreferredLocale,
                    session.CreatedAt,
                    session.AuthenticatedAt,
                    session.AuthenticationMethod,
                    session.ExpiresAt,
                    session.Remember,
                    session.ReissuedAt,
                    session.LineageId))
            .SingleOrDefaultAsync(cancellationToken);
    }

    public async Task<bool> TryReissueAsync(
        SessionPrincipal prior,
        BrowserSession replacement,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(prior);
        ArgumentNullException.ThrowIfNull(replacement);

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await AccountRevocation.LockLineageAsync(db, prior.LineageId, cancellationToken);

        var claimed = await db.BrowserSessions
            .Where(session => session.Id == prior.SessionId && session.ReissuedAt == null)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(session => session.ReissuedAt, now),
                cancellationToken);
        if (claimed != 1)
        {
            return false;
        }

        db.BrowserSessions.Add(replacement);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }
}
