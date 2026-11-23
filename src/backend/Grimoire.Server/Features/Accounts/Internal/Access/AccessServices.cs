using Grimoire.Server.Features.Accounts.Internal.Mail;
using Grimoire.Server.Features.Accounts.Internal.Persistence;
using Grimoire.Server.Features.Accounts.Internal.Sessions;
using Grimoire.Server.Http;
using Grimoire.Server.Infrastructure.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Grimoire.Server.Features.Accounts.Internal.Access;

/// <summary>
/// Unified access (design Decision 6): any valid email gets the same uniform response.
/// A new email creates an unconfirmed passwordless user (OD-2); every email then gets a
/// fresh magic link bound to its current address, unless the silent per-email mail cap
/// suppresses it, in which case nothing is created or sent.
/// </summary>
internal sealed class AccessRequestService(
    IDbContextFactory<AccountsDbContext> contexts,
    IAccountMailer mailer,
    AccessMailCap mailCap,
    IOptionsMonitor<AccountsOptions> options,
    TimeProvider time,
    ILoggerFactory loggers)
{
    private readonly ILogger _events = loggers.CreateLogger(TargetDiagnosticEvents.IdentityCategory);

    /// <returns>The field error that refused the email, or <c>null</c> when accepted.</returns>
    public async Task<string?> RequestAsync(string? email, string? returnUrl, CancellationToken cancellationToken)
    {
        var (normalized, error) = AccountEmails.Normalize(email);
        if (normalized is null)
        {
            return error;
        }

        if (!mailCap.TryAcquire(normalized))
        {
            TargetDiagnosticEvents.AccessRequested(_events, "suppressed", null);
            return null;
        }

        var now = time.GetUtcNow();
        var payload = new MagicLinkPayload(TargetReturnPaths.Sanitize(returnUrl)).ToJson();
        var (encoded, digest) = OneTimeTokens.Create();

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var user = await UpsertUserAsync(db, normalized, now, cancellationToken);

        db.OneTimeTokens.Add(new OneTimeToken
        {
            Id = Guid.CreateVersion7(now),
            TokenDigest = digest,
            Purpose = OneTimeTokens.MagicLinkPurpose,
            UserId = user.Id,
            BoundEmail = user.Email,
            CreatedAt = now,
            ExpiresAt = now + OneTimeTokens.MagicLinkLifetime,
            Payload = payload
        });
        await db.SaveChangesAsync(cancellationToken);

        var url = $"{options.CurrentValue.IssuerOrigin}/users/log-in/{encoded}";
        await mailer.SendAsync(
            AccountMessages.MagicLink(user.Email, user.ConfirmedAt is not null, url, now),
            cancellationToken);
        TargetDiagnosticEvents.AccessRequested(_events, "sent", user.Id);
        return null;
    }

    /// <summary>
    /// One upsert for a known and an unknown email alike, so both do the same database
    /// work (one statement that writes one user row, then the link insert): a new email
    /// inserts the unconfirmed passwordless user, and an existing one takes a no-op
    /// update that changes no column. A concurrent request for the same new email
    /// resolves to the same row instead of failing.
    /// </summary>
    private static async Task<AccountUser> UpsertUserAsync(
        AccountsDbContext db,
        string email,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var id = Guid.NewGuid();
        // Whole UTC seconds, as the identity columns store them; sent as timestamptz and
        // converted to the columns' timestamp without time zone in UTC.
        var timestamp = DateTime.SpecifyKind(UtcSecondTimestamps.ToProvider(now.UtcDateTime), DateTimeKind.Utc);

        return await db.Users
            .FromSql($"""
                INSERT INTO public.users AS existing (id, email, is_admin, product_tier, inserted_at, updated_at)
                VALUES ({id}, {email}, false, 'free', {timestamp} AT TIME ZONE 'UTC', {timestamp} AT TIME ZONE 'UTC')
                ON CONFLICT (email) DO UPDATE SET email = existing.email
                RETURNING existing.id, existing.email, existing.hashed_password, existing.confirmed_at,
                          existing.last_login_at, existing.is_admin, existing.product_tier,
                          existing.preferred_locale, existing.inserted_at, existing.updated_at
                """)
            .AsAsyncEnumerable()
            .SingleAsync(cancellationToken);
    }
}

/// <summary>The outcome of a magic-link submit.</summary>
internal sealed record MagicLinkSignIn(Guid UserId, string Next);

/// <summary>
/// Magic-link sign-in and new-account confirmation (design Decision 6). The token is
/// consumed only on an explicit submit, and consuming it and applying its effect happen
/// in one transaction: confirming a new account revokes every session and one-time
/// token of that user; signing in consumes only this link. An unconfirmed user with a
/// stored password is refused without consuming anything.
/// </summary>
internal sealed class MagicLinkService(
    IDbContextFactory<AccountsDbContext> contexts,
    BrowserSessionIssuer issuer,
    TimeProvider time,
    ILoggerFactory loggers)
{
    private readonly ILogger _events = loggers.CreateLogger(TargetDiagnosticEvents.IdentityCategory);

    /// <returns>The signed-in user and validated next path, or <c>null</c> for the uniform invalid-link answer.</returns>
    public async Task<MagicLinkSignIn?> ConsumeAsync(
        HttpContext context,
        string? token,
        bool remember,
        CancellationToken cancellationToken)
    {
        var digest = OneTimeTokens.DigestOf(token);
        if (digest is null)
        {
            TargetDiagnosticEvents.MagicLinkConsumed(_events, "invalid", null);
            return null;
        }

        var now = time.GetUtcNow();
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var row = await db.OneTimeTokens.SingleOrDefaultAsync(
            candidate => candidate.TokenDigest == digest &&
                         candidate.Purpose == OneTimeTokens.MagicLinkPurpose &&
                         candidate.ConsumedAt == null &&
                         candidate.ExpiresAt > now,
            cancellationToken);
        // The user row lock before the sign-in takes any lineage lock: the Accounts lock
        // order, which password replacement relies on to avoid a deadlock.
        var user = row is null
            ? null
            : await PasswordSessionService.LockUserAsync(db, row.UserId, cancellationToken);
        if (row is null || user is null ||
            !string.Equals(row.BoundEmail, user.Email, StringComparison.OrdinalIgnoreCase))
        {
            TargetDiagnosticEvents.MagicLinkConsumed(_events, "invalid", null);
            return null;
        }

        if (user.ConfirmedAt is null && user.HashedPassword is not null)
        {
            TargetDiagnosticEvents.MagicLinkConsumed(_events, "refused_mixed_state", user.Id);
            return null;
        }

        // Single use under concurrency: only the request whose update changes the row wins.
        var consumed = await db.OneTimeTokens
            .Where(candidate => candidate.Id == row.Id && candidate.ConsumedAt == null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(candidate => candidate.ConsumedAt, now), cancellationToken);
        if (consumed != 1)
        {
            TargetDiagnosticEvents.MagicLinkConsumed(_events, "invalid", null);
            return null;
        }

        var confirming = user.ConfirmedAt is null;
        if (confirming)
        {
            user.ConfirmedAt = now.UtcDateTime;
            await AccountRevocation.RevokeSessionsAndOneTimeTokensAsync(db, user.Id, cancellationToken);
        }

        if (AccountLocales.Supported(user.PreferredLocale) is null)
        {
            user.PreferredLocale = AccountLocales.FromRequest(context.Request);
        }

        var issued = await issuer.SignInAsync(
            db,
            user,
            AuthenticationMethods.MagicLink,
            remember,
            AccountSessionContext.Current(context),
            cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        issuer.WriteCookie(context, issued);
        TargetDiagnosticEvents.MagicLinkConsumed(_events, confirming ? "confirmed" : "signed_in", user.Id);
        TargetDiagnosticEvents.SessionIssued(_events, user.Id, AuthenticationMethods.MagicLink);

        var next = TargetReturnPaths.Sanitize(MagicLinkPayload.FromJson(row.Payload)?.ReturnUrl);
        return new MagicLinkSignIn(user.Id, next);
    }
}

/// <summary>
/// Session and one-time-token revocation. <see cref="IAccountRevocation"/> builds on it
/// for password replacement and adds the provider's authorizations and OAuth tokens.
/// </summary>
internal static class AccountRevocation
{
    /// <summary>
    /// Deletes every session and one-time token of <paramref name="userId"/> inside the
    /// caller's transaction. It first takes the lineage lock of each of the user's
    /// sessions, in ascending order so two revocations cannot deadlock, and only then
    /// deletes: a reissue that won its lock first has committed its replacement before
    /// the delete (a later statement) runs, and one that comes later finds its prior row
    /// gone and inserts nothing.
    /// </summary>
    public static async Task RevokeSessionsAndOneTimeTokensAsync(
        AccountsDbContext db,
        Guid userId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);

        var lineages = await db.BrowserSessions
            .Where(session => session.UserId == userId)
            .Select(static session => session.LineageId)
            .Distinct()
            .ToListAsync(cancellationToken);
        foreach (var lineage in LockOrder(lineages))
        {
            await LockLineageAsync(db, lineage, cancellationToken);
        }

        await db.BrowserSessions.Where(session => session.UserId == userId).ExecuteDeleteAsync(cancellationToken);
        await db.OneTimeTokens.Where(token => token.UserId == userId).ExecuteDeleteAsync(cancellationToken);
    }

    /// <summary>
    /// Deletes every row of one reissue lineage: the presented row, its predecessor, and
    /// any replacement. It runs inside the caller's transaction after taking the
    /// lineage lock, so a reissue racing with it either commits first (and this delete,
    /// a later statement, sees the replacement) or finds the prior row gone and inserts
    /// nothing.
    /// </summary>
    public static async Task RevokeLineageAsync(
        AccountsDbContext db,
        Guid lineageId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);

        await LockLineageAsync(db, lineageId, cancellationToken);
        await db.BrowserSessions.Where(session => session.LineageId == lineageId).ExecuteDeleteAsync(cancellationToken);
    }

    /// <summary>The fixed order in which several lineage locks are taken: ascending by canonical text.</summary>
    internal static IReadOnlyList<Guid> LockOrder(IEnumerable<Guid> lineages)
    {
        return [.. lineages.Distinct().OrderBy(static lineage => lineage.ToString("D"), StringComparer.Ordinal)];
    }

    /// <summary>
    /// The transaction-scoped advisory lock that serializes a reissue with a lineage
    /// delete. The caller must have an open transaction; the lock ends with it.
    /// </summary>
    public static async Task LockLineageAsync(
        AccountsDbContext db,
        Guid lineageId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);

        if (db.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("The session lineage lock needs an open transaction.");
        }

        var key = lineageId.ToString("D");
        await db.Database.ExecuteSqlAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))",
            cancellationToken);
    }
}

/// <summary>
/// Logout (design Decision 5): deletes the presented session's whole reissue lineage
/// and clears the cookie. Other browsers of the same user keep their sessions.
/// </summary>
internal sealed class SessionEndService(
    IDbContextFactory<AccountsDbContext> contexts,
    BrowserSessionIssuer issuer,
    ILoggerFactory loggers)
{
    private readonly ILogger _events = loggers.CreateLogger(TargetDiagnosticEvents.IdentityCategory);

    public async Task EndAsync(HttpContext context, CancellationToken cancellationToken)
    {
        var key = issuer.ReadKey(context);
        if (key is not null)
        {
            // The presented row is found even when it has expired, so its lineage still goes.
            var digest = BrowserSessionIssuer.Digest(key);
            await using var db = await contexts.CreateDbContextAsync(cancellationToken);
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            var lineage = await db.BrowserSessions
                .Where(session => session.KeyDigest == digest)
                .Select(static session => (Guid?)session.LineageId)
                .SingleOrDefaultAsync(cancellationToken);
            if (lineage is { } lineageId)
            {
                await AccountRevocation.RevokeLineageAsync(db, lineageId, cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);
        }

        BrowserSessionIssuer.ClearCookie(context);
        TargetDiagnosticEvents.SessionEnded(_events, AccountSessionContext.Current(context)?.UserId);
    }
}
