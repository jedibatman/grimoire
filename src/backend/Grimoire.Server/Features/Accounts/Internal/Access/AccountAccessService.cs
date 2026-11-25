using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Features.Accounts.Internal.Persistence;
using Grimoire.Server.Infrastructure.Diagnostics;
using Microsoft.EntityFrameworkCore;

namespace Grimoire.Server.Features.Accounts.Internal.Access;

/// <summary>
/// Internal-administrator status and product tier. Every
/// update runs in one transaction that first takes the administrators advisory lock, so
/// the final-administrator count and the write it guards are serialized: of two
/// concurrent demotions of the last two administrators, the second counts after the
/// first commits and is refused.
/// </summary>
internal sealed class AccountAccessService(
    IDbContextFactory<AccountsDbContext> contexts,
    TimeProvider time,
    ILoggerFactory loggers) : IAccountAccessService
{
    /// <summary>The advisory-lock key text every access update hashes and locks first.</summary>
    internal const string AdministratorsLockKey = "grimoire.accounts.administrators";

    private readonly ILogger _events = loggers.CreateLogger(DiagnosticEvents.IdentityCategory);

    public async Task<AccountAccessOutcome> UpdateAsync(
        Guid userId,
        AccountAccessChange change,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(change);

        var outcome = await ApplyAsync(userId, change, cancellationToken);
        DiagnosticEvents.AccountAccessUpdated(_events, OutcomeToken(outcome), userId);
        return outcome;
    }

    public async Task<AdministratorPromotionResult> PromoteAdministratorAsync(
        string email,
        CancellationToken cancellationToken)
    {
        var result = await PromoteAsync(email, cancellationToken);
        DiagnosticEvents.AdministratorPromoted(_events, OutcomeToken(result.Outcome), result.UserId);
        return result;
    }

    /// <summary>
    /// The transaction-scoped lock that serializes every access update. The caller must
    /// have an open transaction; the lock ends with it.
    /// </summary>
    internal static async Task LockAdministratorsAsync(AccountsDbContext db, CancellationToken cancellationToken)
    {
        if (db.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("The administrators lock needs an open transaction.");
        }

        await db.Database.ExecuteSqlAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({AdministratorsLockKey}, 0))",
            cancellationToken);
    }

    private async Task<AccountAccessOutcome> ApplyAsync(
        Guid userId,
        AccountAccessChange change,
        CancellationToken cancellationToken)
    {
        if (change.ProductTier is { } requestedTier &&
            requestedTier is not (ProductTiers.Free or ProductTiers.Premium))
        {
            return AccountAccessOutcome.UnknownProductTier;
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LockAdministratorsAsync(db, cancellationToken);

        var user = await db.Users.SingleOrDefaultAsync(user => user.Id == userId, cancellationToken);
        if (user is null)
        {
            return AccountAccessOutcome.UserNotFound;
        }

        // Counted only after the lock is held, in a statement whose snapshot follows any
        // update that held the lock before this one and has committed.
        if (change.IsAdministrator == false && user.IsAdmin &&
            !await db.Users.AnyAsync(other => other.IsAdmin && other.Id != userId, cancellationToken))
        {
            return AccountAccessOutcome.FinalAdministrator;
        }

        var changed = false;
        if (change.IsAdministrator is { } isAdministrator && isAdministrator != user.IsAdmin)
        {
            user.IsAdmin = isAdministrator;
            changed = true;
        }

        if (change.ProductTier is { } tier && !string.Equals(tier, user.ProductTier, StringComparison.Ordinal))
        {
            user.ProductTier = tier;
            changed = true;
        }

        if (!changed)
        {
            return AccountAccessOutcome.Unchanged;
        }

        user.UpdatedAt = time.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return AccountAccessOutcome.Updated;
    }

    private async Task<AdministratorPromotionResult> PromoteAsync(string email, CancellationToken cancellationToken)
    {
        // An address that fails the baseline email rules cannot belong to a user.
        var (normalized, _) = AccountEmails.Normalize(email);
        if (normalized is null)
        {
            return new AdministratorPromotionResult(AdministratorPromotionOutcome.UserNotFound, null);
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LockAdministratorsAsync(db, cancellationToken);

        // email is citext, so the comparison ignores case as the unique index does.
        var user = await db.Users.SingleOrDefaultAsync(
            user => user.Email == normalized && user.ConfirmedAt != null,
            cancellationToken);
        if (user is null)
        {
            return new AdministratorPromotionResult(AdministratorPromotionOutcome.UserNotFound, null);
        }

        if (user.IsAdmin)
        {
            return new AdministratorPromotionResult(AdministratorPromotionOutcome.AlreadyAdministrator, user.Id);
        }

        user.IsAdmin = true;
        user.UpdatedAt = time.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new AdministratorPromotionResult(AdministratorPromotionOutcome.Promoted, user.Id);
    }

    private static string OutcomeToken(AccountAccessOutcome outcome)
    {
        return outcome switch
        {
            AccountAccessOutcome.Updated => "updated",
            AccountAccessOutcome.Unchanged => "unchanged",
            AccountAccessOutcome.UserNotFound => "user_not_found",
            AccountAccessOutcome.FinalAdministrator => "final_administrator",
            AccountAccessOutcome.UnknownProductTier => "unknown_product_tier",
            _ => "unknown"
        };
    }

    private static string OutcomeToken(AdministratorPromotionOutcome outcome)
    {
        return outcome switch
        {
            AdministratorPromotionOutcome.Promoted => "promoted",
            AdministratorPromotionOutcome.AlreadyAdministrator => "already_administrator",
            AdministratorPromotionOutcome.UserNotFound => "user_not_found",
            _ => "unknown"
        };
    }
}

/// <summary>
/// The access service, the access directory, the <c>promote-admin</c> command, and the
/// product-tier grant behind <c>grant-analytics</c>, registered in every mode.
/// </summary>
internal static class AccountsAccessRegistration
{
    public static IServiceCollection AddAccountsAccess(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<IAccountAccessService, AccountAccessService>();
        services.AddSingleton<IAdministratorPromotionCommand, AdministratorPromotionCommand>();
        services.AddSingleton<IAccountAccessDirectory, AccountAccessDirectory>();
        services.AddSingleton<IProductTierGrantCommand, ProductTierGrantCommand>();
        return services;
    }
}
