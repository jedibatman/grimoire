using Grimoire.Server.Features.Accounts.Internal.Persistence;
using Grimoire.Server.Features.Accounts.Internal.Sessions;
using Grimoire.Server.Http;
using Grimoire.Server.Infrastructure.Diagnostics;
using Microsoft.EntityFrameworkCore;

namespace Grimoire.Server.Features.Accounts.Internal.Access;

internal enum PasswordSignInOutcome
{
    SignedIn,
    Invalid,
    RateLimited
}

/// <summary>The outcome of a password sign-in: the session user and next path, or why it failed.</summary>
internal sealed record PasswordSignInResult(
    PasswordSignInOutcome Outcome,
    Guid? UserId = null,
    string? Next = null,
    TimeSpan? RetryAfter = null);

/// <summary>
/// Password sign-in (design Decision 7, OD-6): the JSON compatibility endpoint, with no
/// browser form. Every failure is the same generic outcome. The per-client-IP limit has
/// already run in the rate-limiting middleware; this service reserves the per-(IP,
/// email) slot and applies the per-email delay before verifying, and counts only failed
/// verifications. A success rehashes a bcrypt or outdated hash to V3 and issues the
/// session in one transaction that re-reads the stored hash under the user's row lock
/// and verifies again if it changed, so a concurrent password replacement can neither
/// be overwritten nor be signed past, and a concurrent rehash does not fail a correct
/// password.
/// </summary>
internal sealed class PasswordSessionService(
    IDbContextFactory<AccountsDbContext> contexts,
    AccountPasswordVerifier verifier,
    PasswordFailureLimits limits,
    BrowserSessionIssuer issuer,
    TimeProvider time,
    ILoggerFactory loggers)
{
    public const string FailureLimitPolicy = "identity-password-failures";

    private readonly ILogger _events = loggers.CreateLogger(TargetDiagnosticEvents.IdentityCategory);

    public async Task<PasswordSignInResult> SignInAsync(
        HttpContext context,
        string? email,
        string? password,
        bool remember,
        string? returnUrl,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        var submitted = password ?? string.Empty;
        var (normalized, _) = AccountEmails.Normalize(email);
        if (normalized is null)
        {
            // No account can match, but the work is the same as for an unknown email.
            verifier.Verify(null, submitted);
            TargetDiagnosticEvents.PasswordSignIn(_events, "invalid", null);
            return new PasswordSignInResult(PasswordSignInOutcome.Invalid);
        }

        var client = AccountsModule.ClientAddress(context);
        var (attempt, retryAfter) = limits.Begin(client, normalized);
        if (attempt is null)
        {
            TargetDiagnosticEvents.IdentityRateLimited(_events, FailureLimitPolicy);
            return new PasswordSignInResult(PasswordSignInOutcome.RateLimited, RetryAfter: retryAfter);
        }

        // The attempt holds the pair's slot from here: a failed verification keeps it,
        // and every other ending releases it when the attempt is disposed.
        using (attempt)
        {
            var delay = limits.DelayFor(normalized);
            if (delay > TimeSpan.Zero)
            {
                await Task.Delay(delay, time, cancellationToken);
            }

            await using var db = await contexts.CreateDbContextAsync(cancellationToken);
            var candidate = await db.Users
                .AsNoTracking()
                .SingleOrDefaultAsync(user => user.Email == normalized, cancellationToken);
            var check = verifier.Verify(candidate, submitted);
            if (!check.Verified || candidate is null)
            {
                attempt.Failed();
                TargetDiagnosticEvents.PasswordSignIn(_events, "invalid", null);
                return new PasswordSignInResult(PasswordSignInOutcome.Invalid);
            }

            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            var user = await LockUserAsync(db, candidate.Id, cancellationToken);
            if (user is null)
            {
                // The account was deleted while this request verified.
                TargetDiagnosticEvents.PasswordSignIn(_events, "invalid", null);
                return new PasswordSignInResult(PasswordSignInOutcome.Invalid);
            }

            if (!string.Equals(user.HashedPassword, candidate.HashedPassword, StringComparison.Ordinal))
            {
                // The stored hash changed while this request verified: a concurrent
                // sign-in rehashed it, or a replacement wrote a new one. Verify again
                // against the value now under the lock, so a rehash does not fail a
                // correct password and a replaced password does not sign in.
                check = verifier.Verify(user, submitted);
                if (!check.Verified)
                {
                    attempt.Failed();
                    TargetDiagnosticEvents.PasswordSignIn(_events, "invalid", null);
                    return new PasswordSignInResult(PasswordSignInOutcome.Invalid);
                }
            }

            if (check.Rehash is { } rehash)
            {
                user.HashedPassword = rehash;
            }

            if (AccountLocales.Supported(user.PreferredLocale) is null)
            {
                user.PreferredLocale = AccountLocales.FromRequest(context.Request);
            }

            var issued = await issuer.SignInAsync(
                db,
                user,
                AuthenticationMethods.Password,
                remember,
                AccountSessionContext.Current(context),
                cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            issuer.WriteCookie(context, issued);
            TargetDiagnosticEvents.PasswordSignIn(_events, check.Rehash is null ? "signed_in" : "signed_in_rehashed", user.Id);
            TargetDiagnosticEvents.SessionIssued(_events, user.Id, AuthenticationMethods.Password);
            return new PasswordSignInResult(PasswordSignInOutcome.SignedIn, user.Id, TargetReturnPaths.Sanitize(returnUrl));
        }
    }

    /// <summary>
    /// Takes the user's row lock in the caller's transaction, then reads the row tracked.
    /// Across Accounts the user row is locked before any session lineage lock. The
    /// default strength is <c>FOR NO KEY UPDATE</c>: it serializes every locked mutation
    /// of one user, yet does not conflict with the <c>FOR KEY SHARE</c> lock a session
    /// insert's foreign-key check takes, so a reissue that already holds its lineage
    /// lock can always finish. <paramref name="keyUpdate"/> takes <c>FOR UPDATE</c>
    /// instead, for a caller that changes the unique email column: that update needs the
    /// stronger lock anyway, and taking it first avoids an upgrade mid-transaction. Such
    /// a caller must take no lineage lock afterwards.
    /// </summary>
    internal static async Task<AccountUser?> LockUserAsync(
        AccountsDbContext db,
        Guid userId,
        CancellationToken cancellationToken,
        bool keyUpdate = false)
    {
        if (keyUpdate)
        {
            await db.Database.ExecuteSqlAsync(
                $"SELECT 1 FROM public.users WHERE id = {userId} FOR UPDATE",
                cancellationToken);
        }
        else
        {
            await db.Database.ExecuteSqlAsync(
                $"SELECT 1 FROM public.users WHERE id = {userId} FOR NO KEY UPDATE",
                cancellationToken);
        }

        return await db.Users.SingleOrDefaultAsync(user => user.Id == userId, cancellationToken);
    }

    /// <summary>
    /// Whether the request's session row still exists. A locked mutation checks this
    /// after taking the user lock: a revocation that committed while the request waited
    /// for it (a password replacement, say) has deleted the row, and the request must
    /// then change nothing.
    /// </summary>
    internal static Task<bool> SessionStillExistsAsync(
        AccountsDbContext db,
        SessionPrincipal session,
        CancellationToken cancellationToken)
    {
        return db.BrowserSessions.AnyAsync(row => row.Id == session.SessionId, cancellationToken);
    }
}

internal enum PasswordReplacementOutcome
{
    Replaced,
    Invalid,
    Gone
}

/// <summary>The outcome of a replacement: the field errors that refused it, if any.</summary>
internal sealed record PasswordReplacementResult(
    PasswordReplacementOutcome Outcome,
    IReadOnlyDictionary<string, string[]>? Errors = null);

/// <summary>
/// Password replacement (design Decision 7): the caller has already passed the
/// 20-minute recency check. The new password must meet the baseline rules, and the
/// confirmation, when supplied, must match. In one transaction, under the user's row
/// lock and only while the request's own session still exists, it stores a V3 hash,
/// revokes every credential of the user through <see cref="IAccountRevocation"/>, and
/// signs the browser in again with a fresh authentication time.
/// </summary>
internal sealed class PasswordReplacementService(
    IDbContextFactory<AccountsDbContext> contexts,
    AccountPasswordVerifier verifier,
    IAccountRevocation revocation,
    BrowserSessionIssuer issuer,
    TimeProvider time,
    ILoggerFactory loggers)
{
    public const string PasswordField = "password";
    public const string ConfirmationField = "passwordConfirmation";

    private readonly ILogger _events = loggers.CreateLogger(TargetDiagnosticEvents.IdentityCategory);

    public async Task<PasswordReplacementResult> ReplaceAsync(
        HttpContext context,
        SessionPrincipal session,
        string? password,
        string? confirmation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(session);

        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        if (AccountPasswordRules.Validate(password) is { } passwordError)
        {
            errors[PasswordField] = [passwordError];
        }

        if (confirmation is not null && !string.Equals(confirmation, password, StringComparison.Ordinal))
        {
            errors[ConfirmationField] = [AccountPasswordRules.ConfirmationMessage];
        }

        if (errors.Count > 0)
        {
            return new PasswordReplacementResult(PasswordReplacementOutcome.Invalid, errors);
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var user = await PasswordSessionService.LockUserAsync(db, session.UserId, cancellationToken);
        if (user is null || !await PasswordSessionService.SessionStillExistsAsync(db, session, cancellationToken))
        {
            // The user is gone, or a revocation that committed while this request waited
            // for the lock removed its session: change nothing and answer 401.
            return new PasswordReplacementResult(PasswordReplacementOutcome.Gone);
        }

        var now = time.GetUtcNow();
        user.HashedPassword = verifier.Hash(user, password!);
        user.UpdatedAt = now.UtcDateTime;
        await revocation.RevokeAllAsync(db, user.Id, cancellationToken);

        var issued = await issuer.SignInAsync(
            db,
            user,
            AuthenticationMethods.Password,
            remember: false,
            session,
            cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        issuer.WriteCookie(context, issued);
        TargetDiagnosticEvents.PasswordReplaced(_events, user.Id);
        TargetDiagnosticEvents.SessionIssued(_events, user.Id, AuthenticationMethods.Password);
        return new PasswordReplacementResult(PasswordReplacementOutcome.Replaced);
    }
}
