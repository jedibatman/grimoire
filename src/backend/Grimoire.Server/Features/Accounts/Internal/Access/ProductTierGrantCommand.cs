using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.Database;

namespace Grimoire.Server.Features.Accounts.Internal.Access;

/// <summary>
/// The product-tier grant behind the <c>grant-analytics</c> one-shot mode. It runs only in
/// that mode, after <see cref="OneShotGuard"/> has opened the write gate. Before it reads or
/// writes a user it runs the same read-only identity check as
/// <see cref="AdministratorPromotionCommand"/>; a refusal writes nothing.
/// It then finds the account by normalized email in any confirmation state and sets only
/// the tier through <see cref="IAccountAccessService"/>, which never touches administrator
/// status for a tier-only change.
/// </summary>
internal sealed class ProductTierGrantCommand(
    IAccountAccessDirectory directory,
    IAccountAccessService access,
    IReadinessGate gate,
    PlatformConnection platform,
    ILogger<ProductTierGrantCommand> logger) : IProductTierGrantCommand
{
    public async Task<ProductTierGrantResult> RunAsync(
        string email,
        string productTier,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(email);
        if (productTier is not (ProductTiers.Free or ProductTiers.Premium))
        {
            throw new ArgumentException("The product tier is not a known tier.", nameof(productTier));
        }

        if (platform.Mode != RuntimeMode.GrantAnalytics || !gate.IsOpen)
        {
            throw new InvalidOperationException(
                "A product-tier grant runs only in the grant-analytics mode, after the database guard opens the write gate.");
        }

        await IdentityShapeVerification.VerifyAsync(platform, logger, cancellationToken);

        if (await directory.FindByEmailAsync(email, cancellationToken) is not { } subject)
        {
            return new ProductTierGrantResult(ProductTierGrantOutcome.UserNotFound, null);
        }

        var outcome = await access.UpdateAsync(
            subject.UserId,
            new AccountAccessChange(ProductTier: productTier),
            cancellationToken);
        return outcome switch
        {
            AccountAccessOutcome.Updated => new ProductTierGrantResult(ProductTierGrantOutcome.Granted, subject.UserId),
            AccountAccessOutcome.Unchanged => new ProductTierGrantResult(ProductTierGrantOutcome.Unchanged, subject.UserId),

            // Deleted between the lookup and the update: nothing was written.
            AccountAccessOutcome.UserNotFound => new ProductTierGrantResult(ProductTierGrantOutcome.UserNotFound, null),
            _ => throw new InvalidOperationException("A tier-only change has no other access outcome.")
        };
    }
}
