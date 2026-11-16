using Grimoire.Server.Features.Accounts.Internal.Persistence;
using Grimoire.Server.Features.Accounts.Internal.Provider;
using Grimoire.Server.Infrastructure.Diagnostics;
using Grimoire.Server.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using OpenIddict.Abstractions;

namespace Grimoire.Server.Features.Accounts.Internal.Sessions;

/// <summary>
/// Hourly in-process cleanup (design Decision 12): expired browser sessions and one-time
/// tokens, then OpenIddict tokens and authorizations created before
/// <c>now − max(refresh-token lifetime, 14 days)</c>, so a redeemed refresh token stays
/// stored long enough for its reuse to revoke the authorization. It starts only after the
/// readiness gate opens, so it never writes while the gate is closed, and it is
/// single-process cleanup, not a durable job.
/// </summary>
internal sealed class AccountsPruningService(
    ITargetReadinessGate gate,
    IDbContextFactory<AccountsDbContext> contexts,
    IServiceScopeFactory scopes,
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
        await PruneSessionsAsync(cancellationToken);
        await PruneProviderEntriesAsync(cancellationToken);
    }

    private async Task PruneSessionsAsync(CancellationToken cancellationToken)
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
            // A transient database failure skips this run; the next tick retries. The
            // warning carries a fixed outcome, never the exception or its message.
            _ = exception;
            TargetDiagnosticEvents.SessionsPruneFailed(_events);
        }
    }

    /// <summary>
    /// Tokens first, as OpenIddict requires, so an ad hoc authorization whose tokens are
    /// gone can go in the same run.
    /// </summary>
    private async Task PruneProviderEntriesAsync(CancellationToken cancellationToken)
    {
        try
        {
            var threshold = time.GetUtcNow() - ProviderDefaults.PruneAge;
            await using var scope = scopes.CreateAsyncScope();
            var tokens = await scope.ServiceProvider
                .GetRequiredService<IOpenIddictTokenManager>()
                .PruneAsync(threshold, cancellationToken);
            var authorizations = await scope.ServiceProvider
                .GetRequiredService<IOpenIddictAuthorizationManager>()
                .PruneAsync(threshold, cancellationToken);
            TargetDiagnosticEvents.ProviderEntriesPruned(_events, tokens, authorizations);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _ = exception;
            TargetDiagnosticEvents.ProviderEntriesPruneFailed(_events);
        }
    }
}
