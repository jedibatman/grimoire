using Grimoire.Server.Infrastructure.Persistence.TargetDatabase;

namespace Grimoire.Server.Infrastructure.Persistence;

/// <summary>
/// Platform readiness is the readiness gate: ready once it is open. While it is closed,
/// each probe runs a gate pass on demand, so a web process that started before
/// <c>migrate</c> opens its gate on the next readiness request after migration, without
/// a restart. Every pending reason other than an unreachable database reports the
/// platform as reachable but out of date.
/// </summary>
public sealed class PlatformReadinessProbe(TargetReadinessMonitor monitor) : IPlatformReadinessProbe
{
    public async Task<PlatformReadinessResult> CheckAsync(CancellationToken cancellationToken)
    {
        var snapshot = await monitor.CheckNowAsync(cancellationToken);

        return snapshot.State switch
        {
            TargetReadinessState.Open => PlatformReadinessResult.Ready,
            TargetReadinessState.Refused => new PlatformReadinessResult(
                false,
                PlatformReadinessResult.DatabaseRefusedReason),
            _ => new PlatformReadinessResult(
                false,
                snapshot.Reason switch
                {
                    PlatformReadinessResult.DatabaseUnreachableReason or
                    PlatformReadinessResult.ProbeFailedReason => snapshot.Reason,
                    _ => PlatformReadinessResult.MigrationsOutOfDateReason
                })
        };
    }
}
