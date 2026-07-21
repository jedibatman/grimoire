using Grimoire.Server.Infrastructure.Diagnostics;
using Microsoft.EntityFrameworkCore;

namespace Grimoire.Server.Infrastructure.Persistence;

public sealed class PlatformReadinessProbe(
    IDbContextFactory<PlatformDbContext> contextFactory,
    ILogger<PlatformReadinessProbe> logger) : IPlatformReadinessProbe
{
    public async Task<PlatformReadinessResult> CheckAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);

            if (!await context.Database.CanConnectAsync(cancellationToken))
            {
                return new PlatformReadinessResult(
                    false,
                    PlatformReadinessResult.DatabaseUnreachableReason);
            }

            var pendingMigrations = await context.Database
                .GetPendingMigrationsAsync(cancellationToken);

            return pendingMigrations.Any()
                ? new PlatformReadinessResult(
                    false,
                    PlatformReadinessResult.MigrationsOutOfDateReason)
                : PlatformReadinessResult.Ready;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            TargetDiagnosticEvents.PlatformReadinessProbeFailed(
                logger,
                PlatformReadinessResult.ProbeFailedReason);

            return new PlatformReadinessResult(
                false,
                PlatformReadinessResult.ProbeFailedReason);
        }
    }
}
