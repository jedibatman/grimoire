namespace Grimoire.Server.Infrastructure.Persistence.Database;

/// <summary>
/// The process-wide <see cref="IReadinessGate"/>. It only ever opens; nothing
/// closes it again. Who opens it depends on the mode: the web readiness monitor, or
/// the one-shot guard once the database guard passes.
/// </summary>
public sealed class ReadinessGate : IReadinessGate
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
/// Runs the database guard for a one-shot mode before its work and opens the
/// gate when the guard passes. A mode that <see cref="DatabaseGuardModes"/>
/// exempts runs no guard and leaves the gate closed for its whole run.
/// </summary>
public sealed class OneShotGuard(
    ReadinessGate gate,
    PlatformConnection platform,
    ILogger<OneShotGuard> logger)
{
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var policy = DatabaseGuardModes.PolicyFor(platform.Mode);
        if (policy is null)
        {
            return;
        }

        if (policy is not (GuardPolicy.MarkedWriter or GuardPolicy.MarkedReader))
        {
            throw new InvalidOperationException("The one-shot guard runs only for one-shot modes that need a marked database.");
        }

        try
        {
            await using var connection = new Npgsql.NpgsqlConnection(platform.ConnectionString);
            await connection.OpenAsync(cancellationToken);
            await DatabaseGuard.EvaluateAsync(
                connection,
                null,
                policy.Value,
                MigrationArguments.None,
                cancellationToken);
        }
        catch (DatabaseRefusedException refusal)
        {
            Diagnostics.DiagnosticEvents.DatabaseRefused(
                logger,
                Diagnostics.DiagnosticEvents.RouteFor(platform.Mode),
                refusal.Reason,
                refusal.ObjectClass);
            throw;
        }

        gate.Open();
    }
}
