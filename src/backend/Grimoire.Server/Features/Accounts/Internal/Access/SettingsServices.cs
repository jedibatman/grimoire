using Grimoire.Server.Features.Accounts.Internal.Mail;
using Grimoire.Server.Features.Accounts.Internal.Persistence;
using Grimoire.Server.Features.Accounts.Internal.Sessions;
using Grimoire.Server.Infrastructure.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Grimoire.Server.Features.Accounts.Internal.Access;

/// <summary>The settings view of one account: its email, resolved locale, and linked identities.</summary>
internal sealed record AccountSettingsView(
    string Email,
    string Locale,
    IReadOnlyList<LinkedIdentityView> Identities);

/// <summary>One linked external identity, as the settings page lists it.</summary>
internal sealed record LinkedIdentityView(Guid Id, string Provider, string? Email);

internal enum EmailChangeConsumption
{
    Changed,
    Invalid,

    /// <summary>The request's session was revoked while it waited for the user lock.</summary>
    SessionGone
}

/// <summary>An email-change request's outcome: sent, refused with a field error, or rate limited.</summary>
internal sealed record EmailChangeRequestResult(string? Error = null, TimeSpan? RetryAfter = null);

/// <summary>
/// Account settings (design Decisions 6 and 8): the read, the locale preference, and
/// the confirmed email change. The endpoints have already passed the ten-minute recency
/// check. An email-change link is mailed to the proposed address, bound to the prior
/// email, and looked up by digest, purpose, and session user together, so another
/// user's link gets the same invalid-link answer as an unknown one and consumes nothing.
/// Confirming it changes the email once, removes every other pending link of that
/// prior-email context, and keeps the user's browser sessions. Requests are limited per
/// user by <see cref="EmailChangeRequestLimits"/>.
/// </summary>
internal sealed class AccountSettingsService(
    IDbContextFactory<AccountsDbContext> contexts,
    IAccountMailer mailer,
    EmailChangeRequestLimits requestLimits,
    IOptionsMonitor<AccountsOptions> options,
    TimeProvider time,
    ILoggerFactory loggers)
{
    public const string EmailChangeRequestPolicy = "identity-email-change-requests";

    public const string EmailField = "email";
    public const string LocaleField = "locale";

    public const string EmailUnchangedMessage = "did not change";
    public const string EmailTakenMessage = "has already been taken";
    public const string LocaleInvalidMessage = "is invalid";

    private readonly ILogger _events = loggers.CreateLogger(TargetDiagnosticEvents.IdentityCategory);

    /// <returns>The settings, or <c>null</c> when the user no longer exists.</returns>
    public async Task<AccountSettingsView?> ReadAsync(
        HttpRequest request,
        Guid userId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(user => user.Id == userId, cancellationToken);
        if (user is null)
        {
            return null;
        }

        var identities = await db.ExternalIdentities
            .AsNoTracking()
            .Where(identity => identity.UserId == userId)
            .OrderBy(static identity => identity.Provider)
            .ThenBy(static identity => identity.Id)
            .Select(static identity => new LinkedIdentityView(identity.Id, identity.Provider, identity.Email))
            .ToListAsync(cancellationToken);

        // Saved preference, then the request language, then en-US. The target keeps no
        // separate session locale, and sign-in seeds a blank saved preference.
        var locale = AccountLocales.Supported(user.PreferredLocale) ?? AccountLocales.FromRequest(request);
        return new AccountSettingsView(user.Email, locale, identities);
    }

    /// <returns>The field error that refused the locale, or <c>null</c> once it is saved.</returns>
    public async Task<string?> SetLocaleAsync(Guid userId, string? locale, CancellationToken cancellationToken)
    {
        if (!string.Equals(AccountLocales.Supported(locale), locale, StringComparison.Ordinal) || locale is null)
        {
            return LocaleInvalidMessage;
        }

        var timestamp = time.GetUtcNow().UtcDateTime;
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await db.Users
            .Where(user => user.Id == userId)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(user => user.PreferredLocale, locale)
                    .SetProperty(user => user.UpdatedAt, timestamp),
                cancellationToken);
        TargetDiagnosticEvents.LocaleChanged(_events, userId);
        return null;
    }

    /// <returns>Sent (no error), the field error that refused the address, or the rate-limit wait.</returns>
    public async Task<EmailChangeRequestResult> RequestEmailChangeAsync(
        Guid userId,
        string? email,
        CancellationToken cancellationToken)
    {
        // Counted before any check, so refused requests use up the limit as sent ones do.
        if (requestLimits.TryAcquire(userId) is { } retryAfter)
        {
            TargetDiagnosticEvents.IdentityRateLimited(_events, EmailChangeRequestPolicy);
            return new EmailChangeRequestResult(RetryAfter: retryAfter);
        }

        var (normalized, error) = AccountEmails.Normalize(email);
        if (normalized is null)
        {
            return new EmailChangeRequestResult(error);
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(user => user.Id == userId, cancellationToken);
        if (user is null)
        {
            return new EmailChangeRequestResult(AccountEmails.RequiredMessage);
        }

        if (string.Equals(user.Email, normalized, StringComparison.OrdinalIgnoreCase))
        {
            return new EmailChangeRequestResult(EmailUnchangedMessage);
        }

        // The baseline settings form reports a taken address to the signed-in owner.
        if (await db.Users.AnyAsync(other => other.Email == normalized, cancellationToken))
        {
            return new EmailChangeRequestResult(EmailTakenMessage);
        }

        var now = time.GetUtcNow();
        var (encoded, digest) = OneTimeTokens.Create();
        db.OneTimeTokens.Add(new OneTimeToken
        {
            Id = Guid.CreateVersion7(now),
            TokenDigest = digest,
            Purpose = OneTimeTokens.EmailChangePurpose,
            UserId = user.Id,
            BoundEmail = user.Email,
            CreatedAt = now,
            ExpiresAt = now + OneTimeTokens.EmailChangeLifetime,
            Payload = new EmailChangePayload(normalized).ToJson()
        });
        await db.SaveChangesAsync(cancellationToken);

        var url = $"{options.CurrentValue.IssuerOrigin}/users/settings/confirm-email/{encoded}";
        await mailer.SendAsync(AccountMessages.EmailChange(normalized, url, now), cancellationToken);
        TargetDiagnosticEvents.EmailChange(_events, "requested", user.Id);
        return new EmailChangeRequestResult();
    }

    public async Task<EmailChangeConsumption> ConsumeEmailChangeAsync(
        SessionPrincipal session,
        string? token,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);

        var userId = session.UserId;
        var digest = OneTimeTokens.DigestOf(token);
        if (digest is null)
        {
            TargetDiagnosticEvents.EmailChange(_events, "invalid", userId);
            return EmailChangeConsumption.Invalid;
        }

        var now = time.GetUtcNow();
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // Digest, purpose, and session user together: another user's link is unknown here.
        var row = await db.OneTimeTokens.AsNoTracking().SingleOrDefaultAsync(
            candidate => candidate.TokenDigest == digest &&
                         candidate.Purpose == OneTimeTokens.EmailChangePurpose &&
                         candidate.UserId == userId &&
                         candidate.ConsumedAt == null &&
                         candidate.ExpiresAt > now,
            cancellationToken);
        // FOR UPDATE: the email is a unique column, and this transaction takes no lineage lock.
        var user = row is null
            ? null
            : await PasswordSessionService.LockUserAsync(db, userId, cancellationToken, keyUpdate: true);
        if (user is not null && !await PasswordSessionService.SessionStillExistsAsync(db, session, cancellationToken))
        {
            // A revocation committed while this request waited for the lock: change nothing.
            TargetDiagnosticEvents.EmailChange(_events, "session_gone", userId);
            return EmailChangeConsumption.SessionGone;
        }

        var proposed = AccountEmails.Normalize(EmailChangePayload.FromJson(row?.Payload)?.Email).Email;
        if (row is null || user is null || proposed is null ||
            !string.Equals(row.BoundEmail, user.Email, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(proposed, user.Email, StringComparison.OrdinalIgnoreCase))
        {
            TargetDiagnosticEvents.EmailChange(_events, "invalid", userId);
            return EmailChangeConsumption.Invalid;
        }

        // Single use under concurrency: only the request whose delete removes the row wins.
        var claimed = await db.OneTimeTokens
            .Where(candidate => candidate.Id == row.Id && candidate.ConsumedAt == null)
            .ExecuteDeleteAsync(cancellationToken);
        if (claimed != 1)
        {
            TargetDiagnosticEvents.EmailChange(_events, "invalid", userId);
            return EmailChangeConsumption.Invalid;
        }

        var prior = user.Email;
        user.Email = proposed;
        user.UpdatedAt = now.UtcDateTime;
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation
        })
        {
            // The address was taken after the link was sent; the rollback consumes nothing.
            TargetDiagnosticEvents.EmailChange(_events, "invalid", userId);
            return EmailChangeConsumption.Invalid;
        }

        // Every other pending link of the prior-email context goes; sessions stay.
        await db.OneTimeTokens
            .Where(candidate => candidate.UserId == userId &&
                                candidate.Purpose == OneTimeTokens.EmailChangePurpose &&
                                candidate.BoundEmail == prior)
            .ExecuteDeleteAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        TargetDiagnosticEvents.EmailChange(_events, "confirmed", userId);
        return EmailChangeConsumption.Changed;
    }
}

/// <summary>The current session of a settings request, for the endpoints that already required one.</summary>
internal static class AccountSettingsSession
{
    public static SessionPrincipal Required(HttpContext context)
    {
        return AccountSessionContext.Current(context)
            ?? throw new InvalidOperationException("A settings endpoint ran without its required session.");
    }
}
