namespace Grimoire.Server.Features.Accounts.Contracts;

/// <summary>The persisted product tiers of <c>public.users.product_tier</c>.</summary>
public static class ProductTiers
{
    public const string Free = "free";

    /// <summary>The tier that grants the analytics capability.</summary>
    public const string Premium = "premium";
}

/// <summary>
/// One access update: a <c>null</c> member leaves that attribute unchanged.
/// </summary>
/// <param name="IsAdministrator">The new internal-administrator status.</param>
/// <param name="ProductTier">The new product tier, one of <see cref="ProductTiers"/>.</param>
public sealed record AccountAccessChange(bool? IsAdministrator = null, string? ProductTier = null);

public enum AccountAccessOutcome
{
    /// <summary>The user's access changed.</summary>
    Updated,

    /// <summary>The user already had the requested access; nothing was written.</summary>
    Unchanged,

    /// <summary>No user has the given identifier; nothing was written.</summary>
    UserNotFound,

    /// <summary>The update would leave no internal administrator; nothing was written.</summary>
    FinalAdministrator,

    /// <summary>The requested product tier is not a known tier; nothing was written.</summary>
    UnknownProductTier
}

public enum AdministratorPromotionOutcome
{
    Promoted,
    AlreadyAdministrator,

    /// <summary>No confirmed user has the email; nothing was written.</summary>
    UserNotFound
}

/// <param name="UserId">The promoted user's internal identifier; <c>null</c> when none was found.</param>
public sealed record AdministratorPromotionResult(AdministratorPromotionOutcome Outcome, Guid? UserId)
{
    public bool Succeeded => Outcome != AdministratorPromotionOutcome.UserNotFound;
}

/// <summary>
/// The Accounts access service (design Decisions 13 and 17): internal-administrator
/// status and product tier. Every update that could remove an administrator holds a
/// transaction-scoped advisory lock while it counts the remaining administrators, so
/// concurrent updates can never together remove the final one.
/// </summary>
public interface IAccountAccessService
{
    Task<AccountAccessOutcome> UpdateAsync(
        Guid userId,
        AccountAccessChange change,
        CancellationToken cancellationToken);

    /// <summary>
    /// Grants internal-administrator status to the existing confirmed user with
    /// <paramref name="email"/>. It never creates a user or changes the product tier.
    /// </summary>
    Task<AdministratorPromotionResult> PromoteAdministratorAsync(
        string email,
        CancellationToken cancellationToken);
}

/// <summary>
/// The <c>promote-admin</c> one-shot mode's work, run after the target-database guard
/// has passed and opened the write gate: it verifies the adopted identity shape
/// read-only, promotes the user, and records the outcome by internal identifier only.
/// </summary>
public interface IAdministratorPromotionCommand
{
    Task<AdministratorPromotionResult> RunAsync(string email, CancellationToken cancellationToken);
}
