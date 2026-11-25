using System.Collections.Immutable;
using System.Reflection;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Engine;
using Grimoire.Server.Features.Playtesting.Internal.Adapter;
using Grimoire.Server.Features.Playtesting.Internal.Game;

namespace Grimoire.Server.IntegrationTests.Playtesting.Game;

/// <summary>
/// Drives a session to a known position: the AI advances one step at a time, and a passive
/// human keeps its hand, draws, declares no attackers or blockers, and otherwise passes
/// priority, filling a required input with its first published option.
/// </summary>
internal static class PlaytestDriver
{
    private static readonly ImmutableArray<string> PassiveOrder = ["keep_hand", "draw", "declare_attackers", "declare_blockers", "pass_priority"];

    /// <summary>A started session over <paramref name="table"/>.</summary>
    public static PlaytestSessionState Start(IPlaytestSession session, PlaytestTable table)
    {
        var started = session.Start(table);
        Assert.True(started.IsSuccess, started.Error?.Code);
        return started.Value;
    }

    /// <summary>
    /// Plays until <paramref name="reached"/> holds before the next action, within
    /// <paramref name="actionLimit"/> applied actions. At a human choice, <paramref name="human"/>
    /// may name an action and its input; otherwise the passive human acts.
    /// </summary>
    public static PlaytestSessionState Until(
        IPlaytestSession session,
        PlaytestSessionState start,
        Func<PlaytestSessionState, bool> reached,
        int actionLimit = 200,
        Func<PlaytestPlayerView, (string ActionId, RulesMap Input)?>? human = null)
    {
        var state = start;
        while (!reached(state))
        {
            Assert.True(state.ActionLog.Count < actionLimit, "The position was not reached within the action limit.");
            var advance = session.AdvanceAi(state, 1);
            Assert.Null(advance.Failure);
            if (advance.Steps > 0)
            {
                state = advance.State;
                continue;
            }

            Assert.Equal(PlaytestStopReasons.HumanChoice, advance.StopReason);
            if (human?.Invoke(session.View(advance.State)) is { } chosen)
            {
                var applied = session.ApplyHumanAction(advance.State, chosen.ActionId, chosen.Input);
                Assert.True(applied.IsSuccess, $"{chosen.ActionId}: {applied.Error?.Code}");
                state = applied.Value;
                continue;
            }

            state = Human(session, advance.State);
        }

        return state;
    }

    /// <summary>Applies the passive human's next action.</summary>
    public static PlaytestSessionState Human(IPlaytestSession session, PlaytestSessionState state)
    {
        var actions = session.View(state).LegalActions;
        var action = PassiveOrder
            .Select(type => actions.FirstOrDefault(action => action.Type == type))
            .FirstOrDefault(static action => action is not null) ?? actions[0];
        var input = RulesValue.Map(action.Inputs
            .Where(static input => input.Required && !input.Options.IsDefaultOrEmpty)
            .Select(static input => KeyValuePair.Create(input.Key, input.Options[0].Value)));
        if (action.Type is "declare_attackers" or "declare_blockers")
        {
            input = RulesValue.Map([(action.Type == "declare_attackers" ? "attackers" : "blockers", RulesValue.List([]))]);
        }

        var applied = session.ApplyHumanAction(state, action.Id, input);
        Assert.True(applied.IsSuccess, $"{action.Id}: {applied.Error?.Code}");
        return applied.Value;
    }

    /// <summary><c>p1</c>'s first legal action of <paramref name="type"/> about a card named <paramref name="objectName"/>, if any.</summary>
    public static PlaytestActionView? HumanAction(IPlaytestSession session, PlaytestSessionState state, string type, string? objectName = null) =>
        session.View(state).LegalActions.FirstOrDefault(action =>
            action.Type == type && (objectName is null || action.ObjectName == objectName));

    /// <summary>A decision context for <c>p1</c> built from its own read model, so the policy can decide for the human seat.</summary>
    public static PlaytestAiDecisionContext HumanContext(IPlaytestSession session, PlaytestSessionState state, params ImmutableArray<PlaytestActionView> actions)
    {
        var view = session.View(state);
        return new PlaytestAiDecisionContext(
            "p1",
            state.SessionFingerprint,
            state.Table.Seed,
            RulesValue.EmptyMap,
            view.Table,
            actions.IsDefaultOrEmpty ? view.LegalActions : actions,
            view.ActionLog);
    }

    /// <summary>The human's first land play of <paramref name="land"/> from a library of it and <paramref name="other"/>; the opponents hold one distinct card each.</summary>
    public static (PlaytestSessionState State, PlaytestActionView Play) HumanLandPlay(IPlaytestSession session, string seed, string land, string other)
    {
        var table = PlaytestGameFixtures.CustomTable(
            seed,
            [(land, 20), (other, 20)],
            PlaytestDriver.Library("archive-courier"),
            PlaytestDriver.Library("skyline-gull"),
            PlaytestDriver.Library("ember-imp"));
        var name = PlaytestGameFixtures.Card(land).Name;
        var state = PlaytestDriver.Until(session, PlaytestDriver.Start(session, table), state => PlaytestDriver.HumanAction(session, state, "play_land", name) is not null);
        return (state, PlaytestDriver.HumanAction(session, state, "play_land", name)!);
    }

    /// <summary>The human's permanent named <paramref name="name"/>.</summary>
    public static GameObject Battlefield(IPlaytestSession session, PlaytestSessionState state, string name) =>
        session.View(state).Table.Players["p1"].Zones.Battlefield.Single(permanent => permanent.Card.Name == name).Card;

    /// <summary>A library of <paramref name="count"/> copies of one card.</summary>
    public static ImmutableArray<(string Card, int Count)> Library(string card, int count = 40) => [(card, count)];
}

/// <summary>
/// Hand-built action inputs for policy unit tests. The rules library publishes inputs only
/// through legal actions, so these set the same public properties by reflection to cover
/// option shapes a fixture position cannot reach cheaply.
/// </summary>
internal static class PolicyShapes
{
    public static ActionInput Input(string key, string kind, bool required, params ImmutableArray<ActionInputOption> options) =>
        Build<ActionInput>(
            (nameof(ActionInput.Key), key),
            (nameof(ActionInput.Kind), kind),
            (nameof(ActionInput.Required), required),
            (nameof(ActionInput.Options), options));

    public static ActionInputOption Option(string id, RulesValue value, RulesMap? details = null) =>
        Build<ActionInputOption>(
            (nameof(ActionInputOption.Id), id),
            (nameof(ActionInputOption.Value), value),
            (nameof(ActionInputOption.Details), details ?? RulesValue.EmptyMap));

    public static PlaytestActionView Action(string id, string type, string playerId = "p2", RulesMap? args = null, params ImmutableArray<ActionInput> inputs) =>
        new(
            id,
            playerId,
            type,
            args ?? RulesValue.EmptyMap,
            inputs.IsDefault ? [] : [.. inputs.Select(static input => input.Key)],
            inputs.IsDefault ? [] : inputs,
            [],
            null);

    /// <summary>A creature permanent as a seat's view shows it.</summary>
    public static PermanentView Creature(
        string id,
        string controllerId,
        long power,
        long toughness,
        long damage = 0,
        bool tapped = false,
        ImmutableArray<string> keywords = default,
        bool indestructible = false,
        string? commanderDesignationId = null) =>
        Build<PermanentView>(
            (nameof(PermanentView.Card), Build<GameObject>(
                (nameof(GameObject.Id), id),
                (nameof(GameObject.OwnerId), controllerId),
                (nameof(GameObject.ControllerId), controllerId),
                (nameof(GameObject.Zone), Zone.Battlefield),
                (nameof(GameObject.Damage), damage),
                (nameof(GameObject.Tapped), tapped),
                (nameof(GameObject.CommanderDesignationId), commanderDesignationId!),
                (nameof(GameObject.Characteristics), Build<ObjectCharacteristics>(
                    (nameof(ObjectCharacteristics.CardTypes), ImmutableArray.Create("Creature")),
                    (nameof(ObjectCharacteristics.IsCreature), true),
                    (nameof(ObjectCharacteristics.IsIndestructible), indestructible))))),
            (nameof(PermanentView.Power), (long?)power),
            (nameof(PermanentView.Toughness), (long?)toughness),
            (nameof(PermanentView.Keywords), keywords.IsDefault ? [] : keywords));

    /// <summary>
    /// <paramref name="table"/> with the given life totals and battlefields, the attackers in
    /// combat (attacker to defending player), and the commander damage each player has taken.
    /// </summary>
    public static GameView Table(
        GameView table,
        IReadOnlyDictionary<string, long> life,
        IEnumerable<PermanentView> battlefield,
        IEnumerable<(string AttackerId, string DefenderId)>? attackers = null,
        IEnumerable<(string PlayerId, string DesignationId, long Damage)>? commanderDamage = null)
    {
        var permanents = battlefield.ToImmutableArray();
        var players = table.Players.ToImmutableSortedDictionary(
            static entry => entry.Key,
            entry => With(entry.Value,
                (nameof(PlayerView.Life), life.TryGetValue(entry.Key, out var total) ? total : entry.Value.Life),
                (nameof(PlayerView.Zones), With(entry.Value.Zones,
                    (nameof(PlayerZonesView.Battlefield), permanents.Where(permanent => permanent.Card.ControllerId == entry.Key).ToImmutableArray())))),
            StringComparer.Ordinal);
        var attacks = (attackers ?? []).ToImmutableArray();
        var combat = With(table.Combat,
            (nameof(CombatState.Attackers), attacks.ToImmutableSortedDictionary(static attack => attack.AttackerId, static attack => attack.DefenderId, StringComparer.Ordinal)),
            (nameof(CombatState.AttackOrder), attacks.Select(static attack => attack.AttackerId).ToImmutableArray()));
        var damage = (commanderDamage ?? [])
            .GroupBy(static entry => entry.PlayerId, StringComparer.Ordinal)
            .ToImmutableSortedDictionary(
                static group => group.Key,
                static group => group.ToImmutableSortedDictionary(static entry => entry.DesignationId, static entry => entry.Damage, StringComparer.Ordinal),
                StringComparer.Ordinal);
        return With(table,
            (nameof(GameView.Players), players),
            (nameof(GameView.Combat), combat),
            (nameof(GameView.Commander), With(table.Commander, (nameof(CommanderState.Damage), damage))));
    }

    /// <summary>A copy of a record with some properties replaced.</summary>
    private static T With<T>(T value, params (string Name, object Value)[] properties)
        where T : class
    {
        var copy = (T)typeof(T).GetMethod("<Clone>$")!.Invoke(value, null)!;
        foreach (var (name, replacement) in properties)
        {
            typeof(T).GetProperty(name, BindingFlags.Public | BindingFlags.Instance)!.SetValue(copy, replacement);
        }

        return copy;
    }

    private static T Build<T>(params (string Name, object Value)[] properties)
        where T : class
    {
        var built = (T)Activator.CreateInstance(typeof(T), nonPublic: true)!;
        foreach (var (name, value) in properties)
        {
            typeof(T).GetProperty(name, BindingFlags.Public | BindingFlags.Instance)!.SetValue(built, value);
        }

        return built;
    }
}
