using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;

namespace Grimoire.GameRules.Engine;

/// <summary>
/// Small queries and updates that more than one subsystem uses: players, zones, battlefield
/// objects, card-type predicates, and target values.
/// </summary>
public sealed partial record GameState
{
    private const string LandType = "Land";

    /// <summary>True while Commander opening hands are being settled.</summary>
    internal bool SetupOpen => Setup.Phase == SetupPhase.Mulligans;

    /// <summary>True while attackers or blockers are being declared.</summary>
    internal bool CombatDeclarationPending => Combat.Phase is CombatPhase.DeclareAttackers or CombatPhase.DeclareBlockers;

    /// <summary>True when the player exists and has lost.</summary>
    internal bool IsLost(string playerId) => Players.TryGetValue(playerId, out var player) && player.HasLost;

    /// <summary>Players who have not lost, in turn order.</summary>
    internal ImmutableArray<string> LivingPlayerIds() =>
        [.. TurnOrder.Where(playerId => Players.TryGetValue(playerId, out var player) && !player.HasLost)];

    /// <summary>The active player if they are still in the game, otherwise the next living player after their seat.</summary>
    internal string? LivingActivePlayerId() => LivingPlayerFrom(ActivePlayerId);

    /// <summary>
    /// The first living player after <paramref name="playerId"/>'s seat in turn order, wrapping
    /// around, so a player who has lost still passes play to the seat after theirs. An unknown or
    /// null player starts from the first seat. The player themself is returned when they are the only
    /// one left alive; null when nobody is.
    /// </summary>
    internal string? NextLivingPlayerAfter(string? playerId)
    {
        var start = TurnOrder.IndexOf(playerId ?? string.Empty, StringComparer.Ordinal);
        for (var offset = 1; offset <= TurnOrder.Length; offset++)
        {
            var candidate = TurnOrder[(start + offset + TurnOrder.Length) % TurnOrder.Length];
            if (Players.TryGetValue(candidate, out var player) && !player.HasLost)
            {
                return candidate;
            }
        }

        return null;
    }

    /// <summary>The player if they are still in the game, otherwise the next living player after their seat.</summary>
    internal string? LivingPlayerFrom(string? playerId) =>
        playerId is not null && Players.TryGetValue(playerId, out var player) && !player.HasLost
            ? playerId
            : NextLivingPlayerAfter(playerId);

    /// <summary>Moves priority and the pass streak away from players who have lost.</summary>
    internal GameState NormalizePriorityAfterStateBasedActions()
    {
        var living = LivingPlayerIds();
        return this with
        {
            PriorityPlayerId = LivingPlayerFrom(PriorityPlayerId),
            PriorityPassPlayerIds = [.. PriorityPassPlayerIds.Where(playerId => living.Contains(playerId, StringComparer.Ordinal))],
        };
    }

    /// <summary>Returns this state with one player replaced.</summary>
    internal GameState WithPlayer(PlayerState player) => this with { Players = Players.SetItem(player.Id, player) };

    /// <summary>Returns this state with every mana pool empty.</summary>
    internal GameState ClearManaPools() =>
        this with { ManaPools = SortedKeyed.From(ManaPools.Keys.Select(static playerId => KeyValuePair.Create(playerId, new ManaPool()))) };

    /// <summary>Every battlefield object, by player identifier, then in battlefield order.</summary>
    internal IEnumerable<GameObject> BattlefieldObjects() => Players.Values.SelectMany(static player => player.Zones.Battlefield);

    /// <summary>The battlefield objects of every player but <paramref name="playerId"/>.</summary>
    internal IEnumerable<GameObject> OpponentBattlefieldObjects(string playerId) =>
        Players.Values
            .Where(player => !string.Equals(player.Id, playerId, StringComparison.Ordinal))
            .SelectMany(static player => player.Zones.Battlefield);

    internal GameObject? FindBattlefieldObject(string objectId) =>
        BattlefieldObjects().FirstOrDefault(card => string.Equals(card.Id, objectId, StringComparison.Ordinal));

    /// <summary>Replaces one object on a player's battlefield.</summary>
    internal GameState UpdateBattlefieldObject(string playerId, string objectId, Func<GameObject, GameObject> update)
    {
        var player = Players[playerId];
        var battlefield = player.Zones.Battlefield
            .Select(card => string.Equals(card.Id, objectId, StringComparison.Ordinal) ? update(card) : card);
        return WithPlayer(player with { Zones = player.Zones with { Battlefield = [.. battlefield] } });
    }

    /// <summary>
    /// The object entering its controller's battlefield, tapped when its entry condition says so
    /// and summoning sick when it is a creature.
    /// </summary>
    internal GameObject EnterBattlefield(GameObject card, PlayerState controller)
    {
        var entered = ApplyEntersTapped(MoveToZone(card, Zone.Battlefield), controller);
        return entered.Characteristics.IsCreature ? entered with { SummoningSick = true } : entered;
    }

    /// <summary>The object in a new zone, detached from anything it was attached to.</summary>
    internal static GameObject MoveToZone(GameObject card, Zone zone) => card with { Zone = zone, AttachedToId = null, DamageCause = null };

    /// <summary>Removes the object with <paramref name="objectId"/>, keeping the others in order.</summary>
    internal static bool TryTakeObject(
        ImmutableArray<GameObject> objects,
        string objectId,
        out GameObject taken,
        out ImmutableArray<GameObject> rest)
    {
        for (var index = 0; index < objects.Length; index++)
        {
            if (string.Equals(objects[index].Id, objectId, StringComparison.Ordinal))
            {
                (taken, rest) = (objects[index], objects.RemoveAt(index));
                return true;
            }
        }

        (taken, rest) = (new GameObject(), objects);
        return false;
    }

    internal static bool HasCardType(GameObject card, string cardType) =>
        card.Characteristics.CardTypes.Contains(cardType, StringComparer.Ordinal);

    internal static bool HasSubtype(GameObject card, string subtype) =>
        card.Characteristics.Subtypes.Contains(subtype, StringComparer.Ordinal);

    internal static bool IsLand(GameObject card) => card.Characteristics.IsLand || HasCardType(card, LandType);

    internal static bool IsBasicLand(GameObject card) => HasCardType(card, LandType) && card.Characteristics.IsBasicLand;

    internal static bool IsArtifact(GameObject card) => HasCardType(card, "Artifact");

    /// <summary>A permanent card type other than land: not an instant, a sorcery, or a land.</summary>
    internal static bool IsNonlandPermanentCard(GameObject card)
    {
        var types = card.Characteristics.CardTypes;
        return !types.IsEmpty && !types.Any(static type => type is "Instant" or "Sorcery" or LandType);
    }

    internal static bool IsCommander(GameObject card) => card.CommanderDesignationId is not null;

    /// <summary>A chosen target as an action argument or event detail: <c>{id, type}</c>.</summary>
    internal static RulesMap TargetValue(Target target) =>
        RulesValue.Map([("id", target.Id), ("type", CanonicalNames.Of(target.Type))]);

    /// <summary>Reads a caller target <c>{id, type}</c>; false when the shape, identifier, or type is not valid.</summary>
    internal static bool TryReadTarget(RulesValue value, out Target target)
    {
        target = new Target();
        if (value is not RulesMap map ||
            !map.Entries.TryGetValue("id", out var id) || id is not RulesText { Value: var targetId } ||
            !map.Entries.TryGetValue("type", out var type) || type is not RulesText { Value: var typeName })
        {
            return false;
        }

        TargetType? targetType = typeName switch
        {
            "player" => TargetType.Player,
            "object" => TargetType.GameObject,
            "stack_item" => TargetType.StackItem,
            _ => null,
        };
        if (targetType is not { } resolved)
        {
            return false;
        }

        target = new Target { Id = targetId, Type = resolved };
        return true;
    }
}
