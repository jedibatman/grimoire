using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.Database;

namespace Grimoire.Server.Features.Accounts.Internal.Access;

/// <summary>
/// The <c>promote-admin</c> one-shot mode. It runs only after
/// <see cref="OneShotGuard"/> has refused a missing or mismatched marker and
/// opened the write gate. Before writing <c>public.users</c> it verifies, in a read-only
/// transaction, that the marker records the current manifest version and the identity
/// shape matches it exactly, as web readiness does; a refusal writes nothing.
/// </summary>
internal sealed class AdministratorPromotionCommand(
    IAccountAccessService access,
    IReadinessGate gate,
    PlatformConnection platform,
    ILogger<AdministratorPromotionCommand> logger) : IAdministratorPromotionCommand
{
    public async Task<AdministratorPromotionResult> RunAsync(string email, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(email);

        if (platform.Mode != RuntimeMode.PromoteAdmin || !gate.IsOpen)
        {
            throw new InvalidOperationException(
                "promote-admin runs only in its own mode, after the database guard opens the write gate.");
        }

        await IdentityShapeVerification.VerifyAsync(platform, logger, cancellationToken);

        return await access.PromoteAdministratorAsync(email, cancellationToken);
    }
}
