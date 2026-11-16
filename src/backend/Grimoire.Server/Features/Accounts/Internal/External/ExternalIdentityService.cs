using System.Text.Json;
using Grimoire.Server.Features.Accounts.Internal.Access;
using Grimoire.Server.Features.Accounts.Internal.Mail;
using Grimoire.Server.Features.Accounts.Internal.Persistence;
using Grimoire.Server.Features.Accounts.Internal.Sessions;
using Grimoire.Server.Http;
using Grimoire.Server.Infrastructure.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Grimoire.Server.Features.Accounts.Internal.External;

/// <summary>
/// Where a completed external ceremony sends the browser: a validated local path after
/// a sign-in, or one of the fixed <see cref="ExternalRedirects"/>.
/// </summary>
internal sealed record ExternalCompletionResult(string Outcome, string Location, Guid? UserId = null);

internal enum ExternalApprovalConsumption
{
    SignedIn,
    Invalid,

    /// <summary>The issuer and subject belong to another user, or the account already links that provider.</summary>
    IdentityUnavailable
}

/// <summary>
/// The silent per-email mail cap for approval mails: the access-request cap's mechanism
/// and limits (design Decision 17), with its own count, so approval mails and magic-link
/// sends never use up each other's allowance.
/// </summary>
internal sealed class ExternalApprovalMailCap(IOptionsMonitor<AccountsOptions> options, TimeProvider time) : IDisposable
{
    private readonly AccessMailCap _cap = new(options, time);

    public bool TryAcquire(string normalizedEmail) => _cap.TryAcquire(normalizedEmail);

    public void Dispose() => _cap.Dispose();
}

internal sealed record ExternalApprovalResult(ExternalApprovalConsumption Outcome, Guid? UserId = null, string? Next = null);

internal enum ExternalUnlinkOutcome
{
    Unlinked,
    NotFound,

    /// <summary>The identity is the unconfirmed account's last sign-in method.</summary>
    LastSignInMethod,

    /// <summary>The request's session was revoked while it waited for the user lock.</summary>
    SessionGone
}

/// <summary>
/// Reconciliation by validated issuer and subject (design Decision 9), the 15-minute
/// approval link, and unlinking. Every path that issues a session or changes a user's
/// identities takes the user row's <c>FOR NO KEY UPDATE</c> lock before any lineage
/// lock, and a request that acts for a signed-in session confirms after that lock that
/// its session still exists.
/// <list type="bullet">
/// <item>A known issuer and subject signs in its owner and refreshes the stored claims,
/// email, verification flag, and last-used time.</item>
/// <item>Anonymous intent, unknown identity: a verified email that no user owns
/// provisions a confirmed user; a verified email that a user owns mails that user an
/// approval link and creates nothing; a missing or unverified email creates nothing.</item>
/// <item>Link intent, unknown identity: links to the starting user whatever the email
/// says, but only while the browser's session still belongs to that user.</item>
/// <item>An identity owned by another user is never moved or duplicated, and an issuer and
/// subject stored under one provider never sign in or link through another.</item>
/// <item>Approval mails follow the silent per-email cap, counted apart from access
/// requests so upstream sign-ins cannot use up the owner's magic-link sends.</item>
/// </list>
/// Upstream tokens never reach this service.
/// </summary>
internal sealed class ExternalIdentityService(
    IDbContextFactory<AccountsDbContext> contexts,
    BrowserSessionIssuer issuer,
    IAccountMailer mailer,
    ExternalApprovalMailCap mailCap,
    ExternalProviderCatalog providers,
    IOptionsMonitor<AccountsOptions> options,
    TimeProvider time,
    ILoggerFactory loggers)
{
    /// <summary>The longest email an external identity row keeps; a longer one is stored as absent.</summary>
    public const int MaxStoredEmailLength = 320;

    private readonly ILogger _events = loggers.CreateLogger(TargetDiagnosticEvents.IdentityCategory);

    public async Task<ExternalCompletionResult> CompleteAsync(
        HttpContext context,
        ExternalCompletion completion,
        SessionPrincipal? presented,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(completion);

        ExternalCompletionResult result;
        if (completion.Intent == ExternalIntents.Link)
        {
            result = await LinkAsync(completion, presented, cancellationToken);
        }
        else
        {
            // A refused sign-in started from Continue Authorization returns to that mode.
            result = await SignInAsync(context, completion, presented, cancellationToken);
            result = result with { Location = ExternalRedirects.ForSignIn(result.Location, completion.ReturnPath) };
        }

        TargetDiagnosticEvents.ExternalCompleted(_events, completion.Slug, result.Outcome, result.UserId);
        return result;
    }

    private async Task<ExternalCompletionResult> SignInAsync(
        HttpContext context,
        ExternalCompletion completion,
        SessionPrincipal? presented,
        CancellationToken cancellationToken)
    {
        var claims = ExternalClaims.Read(completion.ClaimsJson);
        var now = time.GetUtcNow();
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var stored = await db.ExternalIdentities
            .AsNoTracking()
            .Where(identity => identity.Issuer == completion.Issuer && identity.Subject == completion.Subject)
            .Select(static identity => new { identity.UserId, identity.Provider })
            .SingleOrDefaultAsync(cancellationToken);
        if (stored is not null && !string.Equals(stored.Provider, completion.Slug, StringComparison.Ordinal))
        {
            // Another provider's identity: never signed in or merged through this one.
            return new ExternalCompletionResult("provider_mismatch", ExternalRedirects.SignInFailed);
        }

        var known = stored?.UserId;
        AccountUser? user;
        if (known is { } ownerId)
        {
            user = await PasswordSessionService.LockUserAsync(db, ownerId, cancellationToken);
            var identity = user is null
                ? null
                : await db.ExternalIdentities.SingleOrDefaultAsync(
                    candidate => candidate.Issuer == completion.Issuer &&
                                 candidate.Subject == completion.Subject &&
                                 candidate.Provider == completion.Slug &&
                                 candidate.UserId == ownerId,
                    cancellationToken);
            if (user is null || identity is null)
            {
                // Unlinked or deleted while this request waited: nothing to sign in.
                return new ExternalCompletionResult("identity_gone", ExternalRedirects.SignInFailed);
            }

            Touch(identity, claims, completion.ClaimsJson, now);
        }
        else
        {
            if (claims.Email is null)
            {
                return new ExternalCompletionResult("email_missing", ExternalRedirects.EmailMissing);
            }

            if (!claims.EmailVerified)
            {
                return new ExternalCompletionResult("email_unverified", ExternalRedirects.EmailUnverified);
            }

            var (email, _) = AccountEmails.Normalize(claims.Email);
            if (email is null)
            {
                return new ExternalCompletionResult("email_invalid", ExternalRedirects.SignInFailed);
            }

            var provisioned = await InsertConfirmedUserAsync(db, email, AccountLocales.FromRequest(context.Request), now, cancellationToken);
            if (provisioned is null)
            {
                // The verified email already belongs to a user: never merge; ask that user.
                await transaction.RollbackAsync(cancellationToken);
                return await SendApprovalAsync(completion, email, claims, cancellationToken);
            }

            user = await PasswordSessionService.LockUserAsync(db, provisioned.Value, cancellationToken);
            if (user is null)
            {
                return new ExternalCompletionResult("failed", ExternalRedirects.SignInFailed);
            }

            db.ExternalIdentities.Add(NewIdentity(user.Id, completion.Slug, completion.Issuer, completion.Subject, claims, completion.ClaimsJson, now));
        }

        if (AccountLocales.Supported(user.PreferredLocale) is null)
        {
            user.PreferredLocale = AccountLocales.FromRequest(context.Request);
        }

        var method = AuthenticationMethods.External(completion.Slug);
        var issued = await issuer.SignInAsync(db, user, method, remember: false, presented, cancellationToken);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (IsUniqueViolation(exception))
        {
            // Another request linked the same issuer and subject first.
            return new ExternalCompletionResult("identity_conflict", ExternalRedirects.SignInFailed);
        }

        await transaction.CommitAsync(cancellationToken);

        issuer.WriteCookie(context, issued);
        TargetDiagnosticEvents.SessionIssued(_events, user.Id, method);
        return new ExternalCompletionResult(
            known is null ? "provisioned" : "signed_in",
            TargetReturnPaths.Sanitize(completion.ReturnPath),
            user.Id);
    }

    private async Task<ExternalCompletionResult> LinkAsync(
        ExternalCompletion completion,
        SessionPrincipal? presented,
        CancellationToken cancellationToken)
    {
        // The link is bound to the user who started it and to that user's live session.
        if (completion.LinkingUserId is not { } userId || presented is null || presented.UserId != userId)
        {
            return new ExternalCompletionResult("session_changed", ExternalRedirects.LinkFailed);
        }

        var claims = ExternalClaims.Read(completion.ClaimsJson);
        var now = time.GetUtcNow();
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var user = await PasswordSessionService.LockUserAsync(db, userId, cancellationToken);
        if (user is null || !await PasswordSessionService.SessionStillExistsAsync(db, presented, cancellationToken))
        {
            return new ExternalCompletionResult("session_changed", ExternalRedirects.LinkFailed, userId);
        }

        var existing = await db.ExternalIdentities.SingleOrDefaultAsync(
            identity => identity.Issuer == completion.Issuer && identity.Subject == completion.Subject,
            cancellationToken);
        if (existing is not null && !string.Equals(existing.Provider, completion.Slug, StringComparison.Ordinal))
        {
            // Another provider's identity: never linked or merged through this one.
            return new ExternalCompletionResult("provider_mismatch", ExternalRedirects.LinkFailed, userId);
        }

        if (existing is not null && existing.UserId != userId)
        {
            return new ExternalCompletionResult("owned_elsewhere", ExternalRedirects.IdentityTaken, userId);
        }

        string outcome;
        string location;
        if (existing is not null)
        {
            Touch(existing, claims, completion.ClaimsJson, now);
            (outcome, location) = ("already_linked", ExternalRedirects.AlreadyLinked);
        }
        else if (await db.ExternalIdentities.AnyAsync(
                     identity => identity.UserId == userId && identity.Provider == completion.Slug,
                     cancellationToken))
        {
            // One linked identity per provider per user: unlink the other one first.
            return new ExternalCompletionResult("provider_already_linked", ExternalRedirects.LinkFailed, userId);
        }
        else
        {
            // The external email is stored as reported, never used as proof of ownership.
            db.ExternalIdentities.Add(NewIdentity(userId, completion.Slug, completion.Issuer, completion.Subject, claims, completion.ClaimsJson, now));
            (outcome, location) = ("linked", ExternalRedirects.Linked);
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (IsUniqueViolation(exception))
        {
            return new ExternalCompletionResult("identity_conflict", ExternalRedirects.IdentityTaken, userId);
        }

        await transaction.CommitAsync(cancellationToken);
        return new ExternalCompletionResult(outcome, location, userId);
    }

    private async Task<ExternalCompletionResult> SendApprovalAsync(
        ExternalCompletion completion,
        string email,
        ExternalClaimView claims,
        CancellationToken cancellationToken)
    {
        var label = providers.LabelOf(completion.Slug);
        if (label is null)
        {
            return new ExternalCompletionResult("provider_unconfigured", ExternalRedirects.SignInFailed);
        }

        // The silent per-email cap: a suppressed send creates nothing, and every earlier
        // unexpired approval link stays valid.
        if (!mailCap.TryAcquire(email))
        {
            return new ExternalCompletionResult("approval_suppressed", ExternalRedirects.ApprovalSent);
        }

        var now = time.GetUtcNow();
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var owner = await db.Users.AsNoTracking().SingleOrDefaultAsync(user => user.Email == email, cancellationToken);
        if (owner is null)
        {
            return new ExternalCompletionResult("failed", ExternalRedirects.SignInFailed);
        }

        var payload = new ExternalApprovalPayload(
            completion.Slug,
            completion.Issuer,
            completion.Subject,
            email,
            claims.EmailVerified,
            TargetReturnPaths.Sanitize(completion.ReturnPath)).ToJson();
        if (System.Text.Encoding.UTF8.GetByteCount(payload) > OneTimeToken.MaxPayloadBytes)
        {
            return new ExternalCompletionResult("failed", ExternalRedirects.SignInFailed);
        }

        var (encoded, digest) = OneTimeTokens.Create();
        db.OneTimeTokens.Add(new OneTimeToken
        {
            Id = Guid.CreateVersion7(now),
            TokenDigest = digest,
            Purpose = OneTimeTokens.ExternalApprovalPurpose,
            UserId = owner.Id,
            BoundEmail = owner.Email,
            CreatedAt = now,
            ExpiresAt = now + OneTimeTokens.ExternalApprovalLifetime,
            Payload = payload
        });
        await db.SaveChangesAsync(cancellationToken);

        var url = $"{options.CurrentValue.IssuerOrigin}/users/external-identities/confirm/{encoded}";
        await mailer.SendAsync(AccountMessages.ExternalApproval(owner.Email, label, url, now), cancellationToken);
        return new ExternalCompletionResult("approval_sent", ExternalRedirects.ApprovalSent, owner.Id);
    }

    /// <summary>
    /// The provider label of a valid approval link, or <c>null</c> for one uniform
    /// failure. It applies consumption's validity checks (digest, purpose, unconsumed,
    /// unexpired, the current-email binding, a readable payload, a configured provider)
    /// and consumes nothing.
    /// </summary>
    public async Task<string?> PreviewApprovalAsync(string? token, CancellationToken cancellationToken)
    {
        var digest = OneTimeTokens.DigestOf(token);
        if (digest is null)
        {
            TargetDiagnosticEvents.ExternalApproval(_events, "preview_invalid", null);
            return null;
        }

        var now = time.GetUtcNow();
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var row = await db.OneTimeTokens.AsNoTracking().SingleOrDefaultAsync(
            candidate => candidate.TokenDigest == digest &&
                         candidate.Purpose == OneTimeTokens.ExternalApprovalPurpose &&
                         candidate.ConsumedAt == null &&
                         candidate.ExpiresAt > now,
            cancellationToken);
        var user = row is null
            ? null
            : await db.Users.AsNoTracking().SingleOrDefaultAsync(candidate => candidate.Id == row.UserId, cancellationToken);
        var label = providers.LabelOf(ExternalApprovalPayload.FromJson(row?.Payload)?.Provider);
        if (row is null || user is null || label is null ||
            !string.Equals(row.BoundEmail, user.Email, StringComparison.OrdinalIgnoreCase))
        {
            TargetDiagnosticEvents.ExternalApproval(_events, "preview_invalid", null);
            return null;
        }

        TargetDiagnosticEvents.ExternalApproval(_events, "previewed", user.Id);
        return label;
    }

    /// <summary>
    /// Approves an attachment once, in one transaction: links the identity (or refreshes
    /// the owner's own link), consumes the link, confirms the user if needed (which, like
    /// a new-account magic link, revokes every session and one-time token), and signs the
    /// browser in. An identity owned elsewhere, or a second identity for the same provider,
    /// changes nothing and consumes nothing.
    /// </summary>
    public async Task<ExternalApprovalResult> ConsumeApprovalAsync(
        HttpContext context,
        string? token,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        var digest = OneTimeTokens.DigestOf(token);
        if (digest is null)
        {
            TargetDiagnosticEvents.ExternalApproval(_events, "invalid", null);
            return new ExternalApprovalResult(ExternalApprovalConsumption.Invalid);
        }

        var now = time.GetUtcNow();
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var row = await db.OneTimeTokens.AsNoTracking().SingleOrDefaultAsync(
            candidate => candidate.TokenDigest == digest &&
                         candidate.Purpose == OneTimeTokens.ExternalApprovalPurpose &&
                         candidate.ConsumedAt == null &&
                         candidate.ExpiresAt > now,
            cancellationToken);
        var user = row is null ? null : await PasswordSessionService.LockUserAsync(db, row.UserId, cancellationToken);
        var payload = ExternalApprovalPayload.FromJson(row?.Payload);
        if (row is null || user is null || payload is null || !providers.IsConfigured(payload.Provider) ||
            !string.Equals(row.BoundEmail, user.Email, StringComparison.OrdinalIgnoreCase))
        {
            TargetDiagnosticEvents.ExternalApproval(_events, "invalid", null);
            return new ExternalApprovalResult(ExternalApprovalConsumption.Invalid);
        }

        var existing = await db.ExternalIdentities.SingleOrDefaultAsync(
            identity => identity.Issuer == payload.Issuer && identity.Subject == payload.Subject,
            cancellationToken);
        if (existing is not null && !string.Equals(existing.Provider, payload.Provider, StringComparison.Ordinal))
        {
            TargetDiagnosticEvents.ExternalApproval(_events, "provider_mismatch", user.Id);
            return new ExternalApprovalResult(ExternalApprovalConsumption.IdentityUnavailable, user.Id);
        }

        if (existing is not null && existing.UserId != user.Id)
        {
            TargetDiagnosticEvents.ExternalApproval(_events, "owned_elsewhere", user.Id);
            return new ExternalApprovalResult(ExternalApprovalConsumption.IdentityUnavailable, user.Id);
        }

        if (existing is null && await db.ExternalIdentities.AnyAsync(
                identity => identity.UserId == user.Id && identity.Provider == payload.Provider,
                cancellationToken))
        {
            TargetDiagnosticEvents.ExternalApproval(_events, "provider_already_linked", user.Id);
            return new ExternalApprovalResult(ExternalApprovalConsumption.IdentityUnavailable, user.Id);
        }

        // Single use under concurrency: only the request whose update changes the row wins.
        var consumed = await db.OneTimeTokens
            .Where(candidate => candidate.Id == row.Id && candidate.ConsumedAt == null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(candidate => candidate.ConsumedAt, now), cancellationToken);
        if (consumed != 1)
        {
            TargetDiagnosticEvents.ExternalApproval(_events, "invalid", null);
            return new ExternalApprovalResult(ExternalApprovalConsumption.Invalid);
        }

        // The approval keeps only what the baseline retains: no returned claims map.
        var approved = new ExternalClaimView(NormalizeStoredEmail(payload.Email), payload.EmailVerified);
        if (existing is not null)
        {
            Touch(existing, approved, claimsJson: null, now);
        }
        else
        {
            db.ExternalIdentities.Add(NewIdentity(user.Id, payload.Provider, payload.Issuer, payload.Subject, approved, "{}", now));
        }

        if (user.ConfirmedAt is null)
        {
            user.ConfirmedAt = now.UtcDateTime;
            await AccountRevocation.RevokeSessionsAndOneTimeTokensAsync(db, user.Id, cancellationToken);
        }

        if (AccountLocales.Supported(user.PreferredLocale) is null)
        {
            user.PreferredLocale = AccountLocales.FromRequest(context.Request);
        }

        var method = AuthenticationMethods.External(payload.Provider);
        var issued = await issuer.SignInAsync(
            db,
            user,
            method,
            remember: false,
            AccountSessionContext.Current(context),
            cancellationToken);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (IsUniqueViolation(exception))
        {
            // Linked elsewhere after the check; the rollback consumes nothing.
            TargetDiagnosticEvents.ExternalApproval(_events, "identity_conflict", user.Id);
            return new ExternalApprovalResult(ExternalApprovalConsumption.IdentityUnavailable, user.Id);
        }

        await transaction.CommitAsync(cancellationToken);

        issuer.WriteCookie(context, issued);
        TargetDiagnosticEvents.ExternalApproval(_events, "approved", user.Id);
        TargetDiagnosticEvents.SessionIssued(_events, user.Id, method);
        return new ExternalApprovalResult(
            ExternalApprovalConsumption.SignedIn,
            user.Id,
            TargetReturnPaths.Sanitize(payload.ReturnUrl));
    }

    /// <summary>
    /// Removes one of the session user's own identities, unless it would leave an
    /// account without a confirmed email and without another external identity (the
    /// baseline definition: a stored password does not count).
    /// </summary>
    public async Task<ExternalUnlinkOutcome> UnlinkAsync(
        SessionPrincipal session,
        Guid identityId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // The user lock serializes two unlinks of the same account's last two identities.
        var user = await PasswordSessionService.LockUserAsync(db, session.UserId, cancellationToken);
        if (user is null || !await PasswordSessionService.SessionStillExistsAsync(db, session, cancellationToken))
        {
            TargetDiagnosticEvents.ExternalUnlinked(_events, "session_gone", session.UserId);
            return ExternalUnlinkOutcome.SessionGone;
        }

        var identity = await db.ExternalIdentities.SingleOrDefaultAsync(
            candidate => candidate.Id == identityId && candidate.UserId == user.Id,
            cancellationToken);
        if (identity is null)
        {
            TargetDiagnosticEvents.ExternalUnlinked(_events, "not_found", user.Id);
            return ExternalUnlinkOutcome.NotFound;
        }

        var others = await db.ExternalIdentities.CountAsync(
            candidate => candidate.UserId == user.Id && candidate.Id != identity.Id,
            cancellationToken);
        if (user.ConfirmedAt is null && others == 0)
        {
            TargetDiagnosticEvents.ExternalUnlinked(_events, "last_sign_in_method", user.Id);
            return ExternalUnlinkOutcome.LastSignInMethod;
        }

        db.ExternalIdentities.Remove(identity);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        TargetDiagnosticEvents.ExternalUnlinked(_events, "unlinked", user.Id);
        return ExternalUnlinkOutcome.Unlinked;
    }

    /// <summary>
    /// Inserts a confirmed passwordless user for a verified email, or returns
    /// <c>null</c> when a user already owns that email (including one created
    /// concurrently): the conflict inserts nothing and changes no existing row.
    /// </summary>
    private static async Task<Guid?> InsertConfirmedUserAsync(
        AccountsDbContext db,
        string email,
        string locale,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var id = Guid.NewGuid();
        var timestamp = DateTime.SpecifyKind(UtcSecondTimestamps.ToProvider(now.UtcDateTime), DateTimeKind.Utc);
        var inserted = await db.Database
            .SqlQuery<Guid>($"""
                INSERT INTO public.users (id, email, confirmed_at, is_admin, product_tier, preferred_locale, inserted_at, updated_at)
                VALUES ({id}, {email}, {timestamp} AT TIME ZONE 'UTC', false, 'free', {locale},
                        {timestamp} AT TIME ZONE 'UTC', {timestamp} AT TIME ZONE 'UTC')
                ON CONFLICT (email) DO NOTHING
                RETURNING id AS "Value"
                """)
            .AsAsyncEnumerable()
            .ToListAsync(cancellationToken);
        return inserted.Count == 1 ? inserted[0] : null;
    }

    private static ExternalIdentity NewIdentity(
        Guid userId,
        string provider,
        string issuerValue,
        string subject,
        ExternalClaimView claims,
        string claimsJson,
        DateTimeOffset now)
    {
        return new ExternalIdentity
        {
            Id = Guid.NewGuid(),
            Provider = provider,
            Issuer = issuerValue,
            Subject = subject,
            Email = claims.Email,
            EmailVerified = claims.EmailVerified,
            Claims = claimsJson,
            LastUsedAt = now.UtcDateTime,
            UserId = userId,
            InsertedAt = now.UtcDateTime,
            UpdatedAt = now.UtcDateTime
        };
    }

    /// <summary>Refreshes the observed email, verification flag, claims (when given), and last-used time.</summary>
    private static void Touch(ExternalIdentity identity, ExternalClaimView claims, string? claimsJson, DateTimeOffset now)
    {
        identity.Email = claims.Email;
        identity.EmailVerified = claims.EmailVerified;
        if (claimsJson is not null)
        {
            identity.Claims = claimsJson;
        }

        identity.LastUsedAt = now.UtcDateTime;
        identity.UpdatedAt = now.UtcDateTime;
    }

    private static string? NormalizeStoredEmail(string? value)
    {
        var normalized = value?.Trim().ToLowerInvariant();
        return string.IsNullOrEmpty(normalized) || normalized.Length > MaxStoredEmailLength ? null : normalized;
    }

    private static bool IsUniqueViolation(DbUpdateException exception)
    {
        return exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };
    }

    /// <summary>The email facts an identity row stores, read from a claims map.</summary>
    internal sealed record ExternalClaimView(string? Email, bool EmailVerified);

    internal static class ExternalClaims
    {
        public static ExternalClaimView Read(string claimsJson)
        {
            using var document = JsonDocument.Parse(claimsJson);
            var root = document.RootElement;
            var email = root.TryGetProperty("email", out var value) && value.ValueKind == JsonValueKind.String
                ? NormalizeStoredEmail(value.GetString())
                : null;
            var verified = root.TryGetProperty("email_verified", out var flag) && IsTruthy(flag);
            return new ExternalClaimView(email, verified);
        }

        /// <summary>The Phoenix truthy set: <c>true</c>, <c>"true"</c>, <c>"TRUE"</c>, <c>1</c>, and <c>"1"</c>.</summary>
        public static bool IsTruthy(JsonElement value)
        {
            return value.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.String => value.GetString() is "true" or "TRUE" or "1",
                JsonValueKind.Number => value.GetRawText() == "1",
                _ => false
            };
        }
    }
}
