namespace Grimoire.Server.Features.Accounts.Contracts;

/// <summary>
/// One account's access, as another feature may read it: the internal identifier, the
/// stored (normalized) email, the internal-administrator status, and the product tier, one
/// of <see cref="ProductTiers"/>.
/// </summary>
public sealed record AccountAccessSubject(Guid UserId, string Email, bool IsAdministrator, string ProductTier);

/// <summary>
/// A read-only lookup of an account's access for other features. It never writes, reads
/// without tracking, and is never exposed on a transport by Accounts. Both members answer
/// whatever the account's confirmation state.
/// </summary>
public interface IAccountAccessDirectory
{
    /// <summary>
    /// Normalizes <paramref name="email"/> with the Accounts email rules and returns the
    /// account with that email, or <see langword="null"/> when there is none.
    /// </summary>
    Task<AccountAccessSubject?> FindByEmailAsync(string email, CancellationToken cancellationToken);

    /// <summary>Returns the account with <paramref name="userId"/>, or <see langword="null"/> when there is none.</summary>
    Task<AccountAccessSubject?> GetAsync(Guid userId, CancellationToken cancellationToken);
}

public enum ProductTierGrantOutcome
{
    /// <summary>The user's product tier changed to the requested tier.</summary>
    Granted,

    /// <summary>The user already had the requested tier; nothing was written.</summary>
    Unchanged,

    /// <summary>No user has the email; nothing was written.</summary>
    UserNotFound
}

/// <param name="Outcome">What the grant did.</param>
/// <param name="UserId">The user's internal identifier; <see langword="null"/> when none was found.</param>
public sealed record ProductTierGrantResult(ProductTierGrantOutcome Outcome, Guid? UserId);

/// <summary>
/// The product-tier grant behind a one-shot recovery mode, run after the database guard has
/// passed and opened the write gate. It first verifies, read-only, that the identity marker
/// records the current manifest version and that the identity shape matches it exactly, as
/// <see cref="IAdministratorPromotionCommand"/> does, and otherwise throws
/// <see cref="Infrastructure.Persistence.Database.DatabaseRefusedException"/> before any write. It then finds the account by normalized email in any confirmation
/// state and sets the tier through the <see cref="IAccountAccessService"/> rules. It never
/// creates a user or changes administrator status, and reports by internal identifier only.
/// </summary>
public interface IProductTierGrantCommand
{
    /// <param name="email">The account's email as typed; the command normalizes it with the Accounts email rules.</param>
    /// <param name="productTier">The tier to grant, one of <see cref="ProductTiers"/>.</param>
    /// <param name="cancellationToken">Ends the run.</param>
    /// <exception cref="ArgumentException"><paramref name="productTier"/> is not one of <see cref="ProductTiers"/>; nothing is read or written.</exception>
    Task<ProductTierGrantResult> RunAsync(string email, string productTier, CancellationToken cancellationToken);
}
