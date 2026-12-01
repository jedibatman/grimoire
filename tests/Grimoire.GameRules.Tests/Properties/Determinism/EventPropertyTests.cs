using Grimoire.GameRules.Engine;
using Grimoire.GameRules.Tests.Support;

namespace Grimoire.GameRules.Tests.Properties.Determinism;

/// <summary>
/// Properties every event of every determinism walk holds: anything that happens in a game is an
/// event (rule 700.1); every event names its type from the closed <see cref="GameEventTypes"/> set;
/// every event carries a well-formed cause; and every step's zone, damage, and life changes have events.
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

    [Theory]
    [MemberData(nameof(Seeds))]
    [Rule("700.1")]
    public void EveryWalkEventCarriesAWellFormedCause(int seed)
    {
        var final = DeterminismWalks.Trace(seed).Walk.Final;

        foreach (var gameEvent in final.Events)
        {
            var cause = gameEvent.Cause;
            var at = $"seed {seed} event {gameEvent.Index} ({gameEvent.Type})";
            Assert.True(Enum.IsDefined(cause.Kind), at);
            Assert.True(cause.Origin is null || cause.Kind == EventCauseKind.StateBasedAction, $"{at}: only a state-based action carries an origin");
            Assert.True(cause.Origin?.Origin is null, $"{at}: an origin carries an origin");
            Assert.True(WellFormed(gameEvent.Type, cause), $"{at}: a {cause.Kind} cause is missing a field its kind carries");
            Assert.True(cause.Origin is null || WellFormed(null, cause.Origin), $"{at}: its {cause.Origin?.Kind} origin is missing a field its kind carries");
        }

        // Recorded origins name what was public and never carry an origin of their own.
        Assert.All(final.Players.Values, static player => Assert.Null(player.LifeLossCause?.Origin));
        Assert.All(final.Players.Values.SelectMany(static player => player.Zones.Battlefield), static card => Assert.Null(card.DamageCause?.Origin));
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    [Rule("700.1")]
    public void EveryWalkStepRecordsEventsForItsStateDifference(int seed)
    {
        var trace = DeterminismWalks.Trace(seed);

        for (var step = 0; step < trace.Walk.Log.Length; step++)
        {
            StateDifference.AssertCovered(trace.States[step], trace.States[step + 1], DeterminismWalks.Describe(seed, trace.Walk.Log[step]));
        }
    }

    /// <summary>
    /// True when the cause carries the fields its kind must: a stack item names its item; a mana
    /// ability its source, card, and ability index; a cost its object and card; and a combat cause on
    /// a damage or life event, or an origin, the object and card that dealt the damage.
    /// </summary>
    private static bool WellFormed(string? eventType, EventCause cause) =>
        cause.Kind switch
        {
            EventCauseKind.StackItem => cause.StackItemId is not null,
            EventCauseKind.ManaAbility => cause is { SourceObjectId: not null, SourceCardId: not null, AbilityIndex: not null },
            EventCauseKind.Cost => cause is { SourceObjectId: not null, SourceCardId: not null },
            EventCauseKind.Combat when eventType is null or GameEventTypes.DamageDealt or GameEventTypes.LifeLost or GameEventTypes.LifeGained =>
                cause is { SourceObjectId: not null, SourceCardId: not null },
            _ => true,
        };
}
