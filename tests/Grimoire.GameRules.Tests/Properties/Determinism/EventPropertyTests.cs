using Grimoire.GameRules.Engine;

namespace Grimoire.GameRules.Tests.Properties.Determinism;

/// <summary>
/// Properties every event of every determinism walk holds: anything that happens in a game is an
/// event (rule 700.1), and every event names its type from the closed <see cref="GameEventTypes"/> set.
/// </summary>
public sealed class EventPropertyTests
{
    public static TheoryData<int> Seeds => DeterminismWalks.Seeds;

    [Theory]
    [MemberData(nameof(Seeds))]
    [Rule("700.1")]
    public void EveryWalkEventHasATypeFromTheClosedCatalog(int seed)
    {
        var events = DeterminismWalks.Trace(seed).Walk.Final.Events;

        Assert.NotEmpty(events);
        var outside = events.Where(static gameEvent => !GameEventTypes.All.Contains(gameEvent.Type)).Select(static gameEvent => $"{gameEvent.Index}:{gameEvent.Type}");
        Assert.True(!outside.Any(), $"seed {seed} events outside the catalog: {string.Join(", ", outside)}");
    }
}
