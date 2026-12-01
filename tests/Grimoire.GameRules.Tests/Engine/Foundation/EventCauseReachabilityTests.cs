using System.Collections.Immutable;
using Grimoire.GameRules.Engine;
using Grimoire.GameRules.Tests.Properties.Determinism;
using Grimoire.GameRules.Tests.Support;

namespace Grimoire.GameRules.Tests.Engine.Foundation;

/// <summary>
/// Every published cause kind is produced by the library and exercised here: the test runs its own
/// scripted scenario and the seeded determinism walks, and fails naming any kind none of them produced.
/// </summary>
public sealed class EventCauseReachabilityTests
{
    [Fact]
    [LibraryContract]
    public void EveryEventCauseKindIsProduced()
    {
        var seen = new SortedSet<EventCauseKind>();

        // A scripted state-based check, so the kind is exercised even if no walk kills a creature.
        var scripted = TestGames.CompleteSetup(TestGames.New("seed-cause-reachability"))
            .CheckStateBasedActions();
        Collect(scripted, seen);

        foreach (var seed in Enumerable.Range(1, DeterminismWalks.SeedCount))
        {
            Collect(DeterminismWalks.Trace(seed).Walk.Final, seen);
        }

        var missing = Enum.GetValues<EventCauseKind>().Where(kind => !seen.Contains(kind)).ToImmutableArray();
        Assert.True(missing.IsEmpty, "EventCauseKind members no scenario produced: " + string.Join(", ", missing));
    }

    private static void Collect(GameState game, SortedSet<EventCauseKind> seen)
    {
        foreach (var cause in game.Events.Select(static gameEvent => gameEvent.Cause))
        {
            seen.Add(cause.Kind);
            if (cause.Origin is { } origin)
            {
                seen.Add(origin.Kind);
            }
        }
    }
}
