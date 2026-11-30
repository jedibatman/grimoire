using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Capabilities;

namespace Grimoire.GameRules.Engine;

/// <summary>Triggered abilities.</summary>
public sealed partial record GameState
{
    private const string EntersBattlefieldEvent = "enters_battlefield";
    private const string SelfSource = "self";

    /// <summary>
    /// Puts the self enters-the-battlefield triggers of an object that just entered on the stack, so
    /// the first trigger ends on top. Only triggers the engine can resolve are modeled: drawing a fixed
    /// number of cards, scry 1, and exiling a target player's graveyard. Each stack event carries
    /// <paramref name="cause"/>, the cause of the transition that made the object enter.
    /// </summary>
    internal GameState PutEntersBattlefieldTriggersOnStack(GameObject entered, EventCause cause)
    {
        ImmutableArray<TriggeredAbility> triggers = [.. entered.Characteristics.Abilities.OfType<TriggeredAbility>().Where(IsModeledSelfEntersTrigger)];
        var game = this;
        for (var index = triggers.Length - 1; index >= 0; index--)
        {
            game = game.PutTriggerOnStack(entered, triggers[index], index, cause);
        }

        return game;
    }

    private static bool IsModeledSelfEntersTrigger(TriggeredAbility ability) =>
        string.Equals(ability.Event, EntersBattlefieldEvent, StringComparison.Ordinal) &&
        string.Equals(ability.Source, SelfSource, StringComparison.Ordinal) &&
        ability.Effect switch
        {
            DrawCardsEffect { AmountIsX: false, Recipient: ControllerRecipient, Target: null } draw => draw.Amount > 0,
            ScryEffect { Amount: 1 } => true,
            ExileGraveyardEffect { Target: TargetPlayer } => true,
            _ => false,
        };

    private GameState PutTriggerOnStack(GameObject source, TriggeredAbility ability, int index, EventCause cause)
    {
        var item = new StackItem
        {
            Id = string.Concat(
                "trigger:",
                Events.Count.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ":",
                source.Id,
                ":",
                index.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            Type = StackItemType.TriggeredAbility,
            ControllerId = source.ControllerId,
            OwnerId = source.OwnerId,
            Card = source,
            SourceObjectId = source.Id,
            Payload = new StackPayload
            {
                CardId = source.CardId,
                Ability = ability,
                AbilityIndex = index,
                Effects = [ability.Effect],
                Targets = [],
                Trigger = new TriggerCondition { Event = EntersBattlefieldEvent, Source = SelfSource },
            },
        };

        return (this with { Stack = Stack.Insert(0, item) }).AppendEvent(
            GameEventTypes.TriggeredAbilityPutOnStack,
            item.ControllerId,
            item.SourceObjectId,
            null,
            RulesValue.Map([("card_id", source.CardId), ("event", EntersBattlefieldEvent), ("stack_item_id", item.Id)]),
            cause);
    }
}
