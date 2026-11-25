namespace Grimoire.Server.Features.Playtesting.Internal.Sessions;

/// <summary>A store whose expired sessions the sweeper removes.</summary>
internal interface IPlaytestSessionSweepTarget
{
    /// <summary>Removes every expired session and returns how many it removed.</summary>
    int Sweep();
}

/// <summary>
/// The stores the sweeper visits. The store is registered as an open generic, so each closed
/// store adds itself here when it is first resolved; a store never resolved holds no session.
/// </summary>
internal sealed class PlaytestSessionSweepTargets
{
    private readonly Lock _gate = new();
    private readonly List<IPlaytestSessionSweepTarget> _targets = [];

    public void Add(IPlaytestSessionSweepTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        lock (_gate)
        {
            _targets.Add(target);
        }
    }

    /// <summary>Sweeps every store and returns how many sessions were removed in all.</summary>
    public int SweepAll()
    {
        IPlaytestSessionSweepTarget[] targets;
        lock (_gate)
        {
            targets = [.. _targets];
        }

        return targets.Sum(static target => target.Sweep());
    }
}

/// <summary>
/// Sweeps expired sessions every <see cref="Interval"/> on the store's clock. Lookups already
/// refuse an expired session lazily; the sweep reclaims sessions nobody asks for again.
/// </summary>
internal sealed class PlaytestSessionSweeper(PlaytestSessionSweepTargets targets, TimeProvider time) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            using var timer = new PeriodicTimer(Interval, time);
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    targets.SweepAll();
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    // A failed sweep never stops the host; the next tick sweeps again, and
                    // lookups keep refusing expired sessions meanwhile. No playtesting event
                    // describes a failed sweep, so none is logged.
                    _ = exception;
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }
}
