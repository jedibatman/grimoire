namespace Grimoire.Server.Infrastructure.Persistence.TargetDatabase;

/// <summary>
/// The process-wide <see cref="ITargetReadinessGate"/>. It only ever opens; nothing
/// closes it again. Who opens it depends on the mode: the web readiness monitor, or
/// the one-shot guard once the target-database guard passes.
/// </summary>
public sealed class TargetReadinessGate : ITargetReadinessGate
{
    private readonly TaskCompletionSource _opened =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    private volatile bool _isOpen;

    public bool IsOpen => _isOpen;

    public Task WhenOpenAsync(CancellationToken cancellationToken)
    {
        return _opened.Task.WaitAsync(cancellationToken);
    }

    internal void Open()
    {
        _isOpen = true;
        _opened.TrySetResult();
    }
}

/// <summary>
/// Runs the target-database guard for a one-shot mode before its work and opens the
/// gate when the guard passes. A mode that <see cref="TargetDatabaseGuardModes"/>
/// exempts runs no guard and leaves the gate closed for its whole run.
/// </summary>
public sealed class TargetOneShotGuard(
    TargetDatabaseGuard guard,
    TargetReadinessGate gate,
    TargetPlatformConnection platform,
    ILogger<TargetOneShotGuard> logger)
{
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var policy = TargetDatabaseGuardModes.PolicyFor(platform.Mode);
        if (policy is null)
        {
            return;
        }

        if (policy is not TargetGuardPolicy.MarkedWriter)
        {
            throw new InvalidOperationException("The one-shot guard runs only for writing one-shot modes.");
        }

        try
        {
            await using var connection = new Npgsql.NpgsqlConnection(platform.ConnectionString);
            await connection.OpenAsync(cancellationToken);
            await guard.EvaluateAsync(
                connection,
                null,
                platform.ConnectionString,
                policy.Value,
                TargetMigrationArguments.None,
                cancellationToken);
        }
        catch (TargetDatabaseRefusedException refusal)
        {
            Diagnostics.TargetDiagnosticEvents.TargetDatabaseRefused(
                logger,
                Diagnostics.TargetDiagnosticEvents.RouteFor(platform.Mode),
                refusal.Reason,
                refusal.ObjectClass);
            throw;
        }

        gate.Open();
    }
}
