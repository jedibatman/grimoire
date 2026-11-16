using Grimoire.Server.Features.Accounts.Internal.Persistence;
using Grimoire.Server.Infrastructure.Diagnostics;
using Grimoire.Server.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Grimoire.Server.Features.Accounts.Internal.Sessions;

/// <summary>
/// Hourly in-process cleanup of expired browser sessions and one-time tokens (design
/// Decision 12). It starts only after the readiness gate opens, so it never writes
/// while the gate is closed, and it is single-process cleanup, not a durable job.
/// Task 6.3 adds OpenIddict token and authorization pruning.
/// </summary>
internal sealed class AccountsPruningService(
    ITargetReadinessGate gate,
    IDbContextFactory<AccountsDbContext> contexts,
    TimeProvider time,
    ILoggerFactory loggers) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    private readonly ILogger _events = loggers.CreateLogger(TargetDiagnosticEvents.IdentityCategory);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await gate.WhenOpenAsync(stoppingToken);
            using var timer = new PeriodicTimer(Interval, time);
            do
            {
                await PruneOnceAsync(stoppingToken);
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }

    internal async Task PruneOnceAsync(CancellationToken cancellationToken)
    {
        try
        {
            var now = time.GetUtcNow();
            await using var db = await contexts.CreateDbContextAsync(cancellationToken);
            var sessions = await db.BrowserSessions
                .Where(session => session.ExpiresAt <= now)
                .ExecuteDeleteAsync(cancellationToken);
            var tokens = await db.OneTimeTokens
                .Where(token => token.ExpiresAt <= now)
                .ExecuteDeleteAsync(cancellationToken);
            TargetDiagnosticEvents.SessionsPruned(_events, sessions, tokens);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // A transient database failure skips this run; the next tick retries.
            _ = exception;
        }
    }
}
