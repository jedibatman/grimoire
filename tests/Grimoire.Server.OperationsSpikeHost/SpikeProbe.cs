using System.Collections.Concurrent;

namespace Grimoire.Server.OperationsSpikeHost;

/// <summary>One thing a spike job observed, in the process that ran it.</summary>
/// <param name="Kind">A fixed token, such as <c>executed</c>, <c>claimed</c>, or <c>shutdown_rethrown</c>.</param>
/// <param name="TriggerName">The firing trigger's name.</param>
/// <param name="InstanceId">The scheduler instance that ran the fire.</param>
/// <param name="Recovering">Whether Quartz marked the fire as recovering.</param>
/// <param name="ScheduledFireTimeUtc">The fire's scheduled time.</param>
/// <param name="FireTimeUtc">When Quartz says the fire happened.</param>
/// <param name="ObservedAtUtc">The wall clock read inside <c>Execute</c>, when the job actually ran.</param>
/// <param name="FireInstanceId">The fire's instance id.</param>
/// <param name="RecoveringTriggerName">For a recovering fire, the name of the trigger whose firing it recovers.</param>
public sealed record SpikeEvent(
    string Kind,
    string TriggerName,
    string InstanceId,
    bool Recovering,
    DateTimeOffset? ScheduledFireTimeUtc,
    DateTimeOffset FireTimeUtc,
    DateTimeOffset ObservedAtUtc,
    string FireInstanceId,
    string? RecoveringTriggerName);

/// <summary>
/// The in-process record a test reads to see what its schedulers' jobs did. Each
/// scheduler's container gets the test's instance, so several schedulers share one.
/// </summary>
public sealed class SpikeProbe
{
    private readonly ConcurrentQueue<SpikeEvent> _events = new();

    public IReadOnlyList<SpikeEvent> Events => [.. _events];

    public void Record(SpikeEvent spikeEvent) => _events.Enqueue(spikeEvent);

    /// <summary>Polls until <paramref name="condition"/> holds over the events, or fails after <paramref name="timeout"/>.</summary>
    public async Task<IReadOnlyList<SpikeEvent>> WaitForAsync(
        Func<IReadOnlyList<SpikeEvent>, bool> condition,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(condition);

        var deadline = DateTimeOffset.UtcNow + timeout;
        while (true)
        {
            var events = Events;
            if (condition(events))
            {
                return events;
            }

            if (DateTimeOffset.UtcNow > deadline)
            {
                throw new TimeoutException(
                    $"The spike probe condition did not hold within {timeout}. Events: " +
                    string.Join("; ", events.Select(static item => $"{item.Kind}:{item.TriggerName}@{item.InstanceId}")));
            }

            await Task.Delay(TimeSpan.FromMilliseconds(50), cancellationToken);
        }
    }
}

/// <summary>Where the spike runner reads and writes its test job rows.</summary>
public sealed record SpikeRunnerSettings(string ConnectionString);
