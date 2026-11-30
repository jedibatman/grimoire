using System.Collections.Immutable;
using System.Globalization;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Engine;
using Grimoire.GameRules.Snapshots;
using Grimoire.GameRules.Tests.Capabilities;
using Grimoire.GameRules.Tests.Support;

namespace Grimoire.GameRules.Tests.Engine.Resolution;

/// <summary>
/// Resolution test support. <see cref="Cast"/> puts a hand card on the stack the way a cast does, without
/// cost payment or cast validation, so a resolution test needs no mana setup.
/// </summary>
internal static class ResolutionTestGames
{
    public static SnapshotBundle CapabilityBundle(params ImmutableArray<CatalogCardSnapshot> snapshots) =>
        TestCards.Bundle() with { Capabilities = CapabilityTestSupport.Build(snapshots) };

    public static CatalogCardSnapshot Spell(string id, string name, string cardType, string manaCost, string oracleText) =>
        CapabilityTestSupport.Card(id, name, cardType, [cardType], oracleText, [manaCost]);

    public static Seat Seat(string playerId, ImmutableArray<SeatCard> library = default, ImmutableArray<SeatCard> battlefield = default, ImmutableArray<SeatCard> commanders = default) => new()
    {
        PlayerId = playerId,
        Library = library.IsDefault ? [] : library,
        Battlefield = battlefield.IsDefault ? [] : battlefield,
        Commanders = commanders.IsDefault ? [] : commanders,
    };

    /// <summary>Four seats; the first player has <paramref name="p1Library"/> and the others the given libraries.</summary>
    public static ImmutableArray<Seat> Seats(ImmutableArray<SeatCard> p1Library, ImmutableArray<SeatCard> p2Library = default) =>
        [Seat("p1", p1Library), Seat("p2", p2Library), Seat("p3"), Seat("p4")];

    public static ImmutableArray<SeatCard> Copies(string cardId, int count) => [.. Enumerable.Repeat(TestCards.Card(cardId), count)];

    /// <summary>A game past setup in the first player's precombat main phase.</summary>
    public static GameState MainPhase(string seed, ImmutableArray<Seat> seats, SnapshotBundle? bundle = null) =>
        Turn.TurnTestGames.AdvanceToPrecombatMain(TestGames.CompleteSetup(TestGames.New(seed, seats, bundle)));

    public static SeatCard Card(string cardId, ObjectCharacteristics characteristics, string? attachedToId = null, string? commanderDesignationId = null, string? name = null) =>
        TestCards.Card(cardId, name, characteristics) with { AttachedToId = attachedToId, CommanderDesignationId = commanderDesignationId };

    public static ObjectCharacteristics Creature(long power, long toughness, params ImmutableArray<string> keywords) => TestCards.Creature(power, toughness, keywords);

    public static ObjectCharacteristics Typed(params ImmutableArray<string> cardTypes) => new() { CardTypes = cardTypes };

    public static ObjectCharacteristics Indestructible(long power, long toughness) =>
        TestCards.Creature(power, toughness) with { Effects = [new IndestructibleEffect()], IsIndestructible = true };

    /// <summary>An Aura-style attachment that goes to the graveyard when it has no legal host.</summary>
    public static ObjectCharacteristics Aura(params ImmutableArray<CapabilityEffect> effects) => new()
    {
        CardTypes = ["Enchantment"],
        Subtypes = ["Aura"],
        IsAttachment = true,
        AttachmentHost = "creature",
        AttachmentCleanup = "graveyard",
        Effects = effects,
    };

    /// <summary>A castable spell with the given effects.</summary>
    public static ObjectCharacteristics SpellWith(string cardType, params ImmutableArray<CapabilityEffect> effects) => new()
    {
        CardTypes = [cardType],
        IsCastable = true,
        Effects = effects,
    };

    /// <summary>An Aura spell that targets a creature, like the old <c>simple_aura</c> fixture.</summary>
    public static ObjectCharacteristics AuraSpell(params ImmutableArray<CapabilityEffect> modifiers) =>
        Aura([new AttachmentEffect("creature"), .. modifiers]) with { IsCastable = true };

    public static GameState WithHand(GameState game, string playerId, params IEnumerable<SeatCard> cards) =>
        TestGames.WithZone(game, playerId, Zone.Hand, cards);

    public static GameState WithBattlefield(GameState game, string playerId, params IEnumerable<SeatCard> cards) =>
        TestGames.WithZone(game, playerId, Zone.Battlefield, cards);

    public static Target PlayerTarget(string playerId) => new() { Id = playerId, Type = TargetType.Player };

    public static Target ObjectTarget(string objectId) => new() { Id = objectId, Type = TargetType.GameObject };

    public static Target StackTarget(string stackItemId) => new() { Id = stackItemId, Type = TargetType.StackItem };

    /// <summary>
    /// Moves a card from the player's hand or command zone onto the stack as a spell with the given
    /// choices, mirroring a cast without paying its cost.
    /// </summary>
    public static GameState Cast(
        GameState game,
        string playerId,
        string objectId,
        Target? target = null,
        long? xValue = null,
        string? selectedLibraryCardId = null,
        Zone sourceZone = Zone.Hand)
    {
        var player = game.Players[playerId];
        var source = sourceZone == Zone.Command ? player.Zones.Command : player.Zones.Hand;
        Assert.True(GameState.TryTakeObject(source, objectId, out var card, out var rest), objectId);
        var item = new StackItem
        {
            Id = "stack:" + game.Events.Count.ToString(CultureInfo.InvariantCulture) + ":" + card.Id,
            Type = StackItemType.Spell,
            ControllerId = playerId,
            OwnerId = card.OwnerId,
            Card = GameState.MoveToZone(card, Zone.Stack),
            SourceObjectId = card.Id,
            Payload = new StackPayload
            {
                CardId = card.CardId,
                SourceZone = sourceZone,
                CommanderDesignationId = card.CommanderDesignationId,
                Targets = target is null ? [] : [target],
                SelectedLibraryCardId = selectedLibraryCardId,
                XValue = xValue,
                Capability = card.Characteristics.Capability,
                Effects = card.Characteristics.Effects,
                Abilities = card.Characteristics.Abilities,
            },
        };
        var zones = sourceZone == Zone.Command ? player.Zones with { Command = rest } : player.Zones with { Hand = rest };
        game = game.WithPlayer(player with { Zones = zones }) with
        {
            Stack = game.Stack.Insert(0, item),
            PriorityPassPlayerIds = [],
        };
        return game.AppendEvent(GameEventTypes.SpellCast, playerId, card.Id, Zone.Stack, GameState.OneEntryMap("stack_item_id", item.Id), EventCause.PlayerAction(playerId, card));
    }

    /// <summary>Casts the first hand card and resolves it with one priority round.</summary>
    public static GameState CastAndResolve(GameState game, string objectId, Target? target = null, long? xValue = null) =>
        TestGames.PassPriorityRound(Cast(game, "p1", objectId, target, xValue));

    /// <summary>The legal targets of the player's hand object, as the cast family will offer them.</summary>
    public static ImmutableArray<Target> TargetOptions(GameState game, string playerId, string handObjectId)
    {
        var card = game.Players[playerId].Zones.Hand.Single(card => card.Id == handObjectId);
        return GameState.TargetRequirementOf(card) is { } requirement ? game.TargetOptions(playerId, requirement) : [];
    }

    public static ImmutableArray<string> TargetIds(GameState game, string playerId, string handObjectId) =>
        [.. TargetOptions(game, playerId, handObjectId).Select(static target => target.Id)];

    public static ImmutableArray<GameEvent> Events(GameState game, string type) => [.. game.Events.Where(gameEvent => gameEvent.Type == type)];

    public static RulesValue Detail(GameEvent gameEvent, string key) =>
        gameEvent.Details.Entries.TryGetValue(key, out var value) ? value : RulesValue.Null;

    public static bool HasEvent(GameState game, string type, params ImmutableArray<(string Key, RulesValue Value)> details) =>
        game.Events.Any(gameEvent => gameEvent.Type == type && details.All(detail => Detail(gameEvent, detail.Key) == detail.Value));

    /// <summary>The effect events of one kind: applied or deferred.</summary>
    public static ImmutableArray<GameEvent> EffectEvents(GameState game, string type, string effect) =>
        [.. Events(game, type).Where(gameEvent => Detail(gameEvent, "effect") == (RulesValue)effect)];

    public static ImmutableArray<GameEvent> Applied(GameState game, string effect) => EffectEvents(game, GameEventTypes.CapabilityEffectApplied, effect);

    /// <summary>The deferred effect events of one kind, each with a reason from the closed deferral set.</summary>
    public static ImmutableArray<GameEvent> Deferred(GameState game, string effect)
    {
        var deferred = EffectEvents(game, GameEventTypes.CapabilityEffectDeferred, effect);
        Assert.All(deferred, static gameEvent => Assert.Contains(Assert.IsType<RulesText>(Detail(gameEvent, "reason")).Value, DeferredEffectReasons.All));
        return deferred;
    }

    /// <summary>Every state-based action that detached an attachment or put it into a graveyard.</summary>
    public static ImmutableArray<GameEvent> AttachmentActions(GameState game) =>
    [
        .. Events(game, GameEventTypes.StateBasedActionApplied)
            .Where(static gameEvent => Detail(gameEvent, "action") is RulesText { Value: "attachment_detached" or "attachment_put_into_graveyard" }),
    ];

    public static ImmutableArray<string> CardIds(ImmutableArray<GameObject> objects) => [.. objects.Select(static card => card.CardId)];

    public static ImmutableArray<string> SortedCardIds(ImmutableArray<GameObject> objects) =>
        [.. objects.Select(static card => card.CardId).Order(StringComparer.Ordinal)];

    public static GameObject Battlefield(GameState game, string playerId, string objectId) =>
        game.Players[playerId].Zones.Battlefield.Single(card => card.Id == objectId);

    public static GameState EditBattlefield(GameState game, string playerId, string objectId, Func<GameObject, GameObject> edit) =>
        Turn.TurnTestGames.EditZone(game, playerId, Zone.Battlefield, card => card.Id == objectId ? edit(card) : card);

    public static RulesMap Row(string firstKey, string first, string secondKey, string second) =>
        RulesValue.Map([(firstKey, first), (secondKey, second)]);

    public static RulesValue Attacks(params ImmutableArray<(string Attacker, string Defender)> rows) =>
        RulesValue.List(rows.Select(static row => (RulesValue)Row("attacker_id", row.Attacker, "defending_player_id", row.Defender)));

    public static RulesValue Blocks(params ImmutableArray<(string Blocker, string Attacker)> rows) =>
        RulesValue.List(rows.Select(static row => (RulesValue)Row("blocker_id", row.Blocker, "attacker_id", row.Attacker)));
}
