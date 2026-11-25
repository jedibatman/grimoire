using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Infrastructure.Diagnostics;

namespace Grimoire.Server.Features.Analytics.Internal.Entitlement;

/// <summary>
/// The <c>grant-analytics --email &lt;address&gt;</c> one-shot mode's work, run after the
/// database guard has opened the write gate. It grants the <c>premium</c> tier through
/// <see cref="IProductTierGrantCommand"/>, which verifies the identity shape read-only
/// first, and maps the result to the exit code:
/// <list type="bullet">
/// <item><see cref="SucceededExitCode"/> when the tier was granted, or the user already had
/// it and nothing was written;</item>
/// <item><see cref="UserNotFoundExitCode"/> when no user has the email; nothing changed.</item>
/// </list>
/// A guard or identity-shape refusal, or any other failure, propagates to the process
/// boundary, which reports it and exits <c>1</c> with nothing changed. It never creates a
/// user or changes administrator status, and logs only the internal identifier.
/// </summary>
internal sealed class GrantAnalyticsCommand(
    IProductTierGrantCommand grants,
    TimeProvider time,
    ILogger<GrantAnalyticsCommand> logger)
{
    public const int SucceededExitCode = 0;
    public const int UserNotFoundExitCode = 2;

    public async Task<int> RunAsync(string email, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(email);

        var started = time.GetTimestamp();
        var result = await grants.RunAsync(email, ProductTiers.Premium, cancellationToken);
        var elapsedMs = time.GetElapsedTime(started).TotalMilliseconds;
        switch (result)
        {
            case { Outcome: ProductTierGrantOutcome.Granted, UserId: { } granted }:
                DiagnosticEvents.AnalyticsGrantGranted(logger, granted, elapsedMs);
                return SucceededExitCode;

            case { Outcome: ProductTierGrantOutcome.Unchanged, UserId: { } unchanged }:
                DiagnosticEvents.AnalyticsGrantUnchanged(logger, unchanged, elapsedMs);
                return SucceededExitCode;

            case { Outcome: ProductTierGrantOutcome.UserNotFound }:
                DiagnosticEvents.AnalyticsGrantUserNotFound(logger, elapsedMs);
                return UserNotFoundExitCode;

            default:
                throw new InvalidOperationException("The product-tier grant answered an outcome without its user.");
        }
    }
}
