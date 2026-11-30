using System.Collections.Immutable;
using System.Globalization;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Capabilities;

namespace Grimoire.GameRules.Engine;

/// <summary>The per-effect rules applied when a stack item resolves.</summary>
public sealed partial record GameState
{
    private const string ControllerRecipient = "controller";
    private const string TargetPlayerRecipient = "target_player";
    private const string AllCreaturesScope = "all_creatures";
    private const string UnenchantedCreaturesScope = "unenchanted_creatures";
    private const string CreaturesOnBattlefieldAmount = "creatures_on_battlefield";
    private const string PowerLifeGain = "power";

    /// <summary>
    /// Applies one effect of a resolving item. Static, attachment, and continuous effects are inert
    /// here because they act while the permanent is on the battlefield; anything the engine does not
    /// model is deferred.
    /// </summary>
    private GameState ApplyStackEffect(StackItem item, CapabilityEffect effect)
    {
        // Every event the effect produces names the item and the effect's kind.
        var cause = EventCause.ForStackItem(item, EffectName(effect));
        return effect switch
        {
            DrawCardsEffect draw => ApplyDrawCards(item, draw, cause),
            ScryEffect { Amount: 1 } => ApplyScry(item, cause),
            ExileGraveyardEffect { Target: TargetPlayer } => ApplyExileGraveyard(item, cause),
            LoseLifeEffect loseLife => ApplyLoseLife(item, loseLife, cause),
            DamageEffect { Target: TargetAny } damage => ApplyDamage(item, damage, cause),
            DynamicDamageEffect { Amount: CreaturesOnBattlefieldAmount, Scope: AllCreaturesScope } => ApplyDynamicDamage(item, cause),
            DestroyEffect { Target: TargetCreature or TargetArtifactEnchantmentOrPlaneswalker } destroy => ApplyDestroy(item, destroy, cause),
            ExileEffect { Target: TargetCreature or TargetNonlandPermanent } exile => ApplyExile(item, exile, cause),
            UntapEffect { Target: TargetArtifact } => ApplyUntap(item, cause),
            DestroyAllCreaturesEffect { Scope: AllCreaturesScope or UnenchantedCreaturesScope } wrath => ApplyDestroyAllCreatures(item, wrath, cause),
            CounterSpellEffect { Target: TargetSpell } => ApplyCounterSpell(item, cause),
            SearchLibraryToBattlefieldEffect search => ApplySearchLibrary(item, search, cause),
            CreatureCharacteristicsEffect characteristics when IsModeledCharacteristics(characteristics) => this,
            CostReductionEffect reduction when IsModeledCostReduction(reduction) => this,
            EntersTappedEffect or NoMaximumHandSizeEffect or IndestructibleEffect or StaticUntapEffect or AttachmentEffect
                or PowerToughnessModifierEffect or KeywordModifierEffect => this,
            _ => Deferred(item, EffectName(effect), DeferredEffectReasons.TargetOrEffectNotModeled, RulesValue.EmptyMap),
        };
    }

    private GameState ApplyDrawCards(StackItem item, DrawCardsEffect effect, EventCause cause)
    {
        var amount = effect.AmountIsX ? item.Payload.XValue : effect.Amount;
        if (amount is not { } count || count < 0)
        {
            return Deferred(item, "draw_cards", DeferredEffectReasons.XValueMissing, RulesValue.EmptyMap);
        }

        var recipient = EffectRecipient(item, effect.Recipient);
        var game = this;
        for (var drawn = 0L; drawn < count && recipient is not null; drawn++)
        {
            game = game.DrawForEffect(recipient, cause);
        }

        return game.Applied(item, recipient, RulesValue.Map([("effect", "draw_cards"), ("amount", count)]), cause);
    }

    /// <summary>
    /// Draws one card for an effect. Drawing from an empty library records the attempt, so the next
    /// state-based-action check makes the player lose.
    /// </summary>
    private GameState DrawForEffect(string playerId, EventCause cause)
    {
        if (!Players.TryGetValue(playerId, out var player) || player.HasLost)
        {
            return this;
        }

        if (player.Zones.Library.IsEmpty)
        {
            return (this with { Turn = Turn with { EmptyLibraryDrawPlayerIds = AppendUnique(Turn.EmptyLibraryDrawPlayerIds, playerId) } })
                .AppendEvent(GameEventTypes.DrawEffectFailed, playerId, null, null, OneEntryMap("reason", "empty_library"), cause);
        }

        var drawn = MoveToZone(player.Zones.Library[0], Zone.Hand);
        var zones = player.Zones with { Library = player.Zones.Library.RemoveAt(0), Hand = player.Zones.Hand.Insert(0, drawn) };
        return WithPlayer(player with { Zones = zones })
            .AppendEvent(GameEventTypes.CardDrawn, playerId, drawn.Id, Zone.Hand, RulesValue.Map([("card_id", drawn.CardId), ("source", "effect")]), cause);
    }

    private GameState ApplyScry(StackItem item, EventCause cause)
    {
        var game = this;
        var bottom = item.Payload.ScryBottom == true;
        string? topCardId = null;
        var moved = false;
        if (Players.TryGetValue(item.ControllerId, out var player) && !player.Zones.Library.IsEmpty)
        {
            var top = player.Zones.Library[0];
            topCardId = top.Id;
            moved = bottom;
            if (bottom)
            {
                game = WithPlayer(player with { Zones = player.Zones with { Library = player.Zones.Library.RemoveAt(0).Add(top) } });
            }
        }

        return game.Applied(
            item,
            item.ControllerId,
            RulesValue.Map([("effect", "scry"), ("amount", 1L), ("moved_to_bottom", moved), ("top_card_id", topCardId)]),
            cause);
    }

    private GameState ApplyExileGraveyard(StackItem item, EventCause cause)
    {
        if (item.Payload.TargetPlayerId is not { } targetPlayerId || !Players.TryGetValue(targetPlayerId, out var player))
        {
            return Deferred(item, "exile_graveyard", DeferredEffectReasons.TargetPlayerMissing, RulesValue.EmptyMap);
        }

        ImmutableArray<GameObject> exiled = [.. player.Zones.Graveyard.Select(static card => MoveToZone(card, Zone.Exile))];
        var zones = player.Zones with { Graveyard = [], Exile = exiled.AddRange(player.Zones.Exile) };
        return WithPlayer(player with { Zones = zones }).Applied(
            item,
            item.ControllerId,
            RulesValue.Map(
            [
                ("effect", "exile_graveyard"),
                ("target_player_id", targetPlayerId),
                ("exiled_count", (long)exiled.Length),
                ("exiled_card_ids", RulesValue.List(exiled.Select(static card => (RulesValue)card.CardId))),
            ]),
            cause);
    }

    private GameState ApplyLoseLife(StackItem item, LoseLifeEffect effect, EventCause cause)
    {
        var recipient = EffectRecipient(item, effect.Recipient);
        var game = this;
        if (effect.Amount > 0 && recipient is not null && Players.TryGetValue(recipient, out var player) && !player.HasLost)
        {
            game = LowerLife(player, effect.Amount, cause)
                .AppendEvent(GameEventTypes.LifeLost, recipient, null, null, OneEntryMap("amount", effect.Amount), cause);
        }

        return game.Applied(item, recipient, RulesValue.Map([("effect", "lose_life"), ("amount", effect.Amount)]), cause);
    }

    /// <summary>Deals damage to the selected player or creature, which the target check confirmed is still legal.</summary>
    private GameState ApplyDamage(StackItem item, DamageEffect effect, EventCause cause)
    {
        var target = SelectedTarget(item)!;
        if (target.Type == TargetType.Player)
        {
            var player = Players[target.Id];
            return LowerLife(player, effect.Amount, cause).Applied(
                item,
                target.Id,
                RulesValue.Map([("effect", "damage"), ("amount", effect.Amount), ("target_id", target.Id), ("target_type", "player")]),
                cause);
        }

        if (FindBattlefieldObject(target.Id) is null)
        {
            return Deferred(item, "damage", DeferredEffectReasons.TargetMissing, RulesValue.EmptyMap);
        }

        return DamageObject(target.Id, effect.Amount, cause).Applied(
            item,
            null,
            RulesValue.Map([("effect", "damage"), ("amount", effect.Amount), ("target_id", target.Id), ("target_type", "object")]),
            cause);
    }

    /// <summary>Deals damage equal to the number of creatures on the battlefield to each of them.</summary>
    private GameState ApplyDynamicDamage(StackItem item, EventCause cause)
    {
        ImmutableArray<string> creatureIds =
            [.. BattlefieldObjects().Where(static card => card.Characteristics.IsCreature).Select(static card => card.Id)];
        long amount = creatureIds.Length;
        return creatureIds.Aggregate(this, (game, objectId) => game.DamageObject(objectId, amount, cause)).Applied(
            item,
            null,
            RulesValue.Map(
            [
                ("effect", "dynamic_damage"),
                ("amount", amount),
                ("scope", AllCreaturesScope),
                ("target_count", amount),
            ]),
            cause);
    }

    /// <summary>Destroys the selected permanent; an indestructible one stays and the event says why.</summary>
    private GameState ApplyDestroy(StackItem item, DestroyEffect effect, EventCause cause)
    {
        if (SelectedBattlefieldObject(item) is not { } target)
        {
            return Deferred(item, "destroy", DeferredEffectReasons.TargetMissing, RulesValue.EmptyMap);
        }

        var details = RulesValue.Map(
        [
            ("effect", "destroy"),
            ("target", effect.Target),
            ("target_id", target.Id),
            ("target_type", "object"),
        ]);
        if (IsIndestructible(target))
        {
            return Applied(item, null, RulesValue.Map(details.Entries.SetItem("prevented_by", "indestructible")), cause);
        }

        return MoveFromBattlefield(target, Zone.Graveyard).Applied(item, null, details, cause);
    }

    /// <summary>Exiles the selected permanent; its controller may gain life equal to its power.</summary>
    private GameState ApplyExile(StackItem item, ExileEffect effect, EventCause cause)
    {
        if (SelectedBattlefieldObject(item) is not { } target)
        {
            return Deferred(item, "exile", DeferredEffectReasons.TargetMissing, RulesValue.EmptyMap);
        }

        var lifeGained = string.Equals(effect.TargetControllerGainsLife, PowerLifeGain, StringComparison.Ordinal)
            ? Math.Max(CurrentPower(target), 0)
            : 0;
        return MoveFromBattlefield(target, Zone.Exile)
            .GainLife(target.ControllerId, lifeGained, cause)
            .Applied(
                item,
                null,
                RulesValue.Map(
                [
                    ("effect", "exile"),
                    ("target", effect.Target),
                    ("target_id", target.Id),
                    ("target_type", "object"),
                    ("life_gain_player_id", target.ControllerId),
                    ("life_gained", lifeGained),
                ]),
                cause);
    }

    private GameState ApplyUntap(StackItem item, EventCause cause)
    {
        if (SelectedBattlefieldObject(item) is not { } target)
        {
            return Deferred(item, "untap", DeferredEffectReasons.TargetMissing, RulesValue.EmptyMap);
        }

        return UpdateBattlefieldObject(target.ControllerId, target.Id, static card => card with { Tapped = false }).Applied(
            item,
            null,
            RulesValue.Map(
            [
                ("effect", "untap"),
                ("target", TargetArtifact),
                ("target_id", target.Id),
                ("target_type", "object"),
                ("untapped", target.Tapped),
            ]),
            cause);
    }

    /// <summary>
    /// Destroys every creature in scope that is not indestructible. When a commander is among them
    /// nothing is destroyed and the effect defers, because the command-zone replacement is not modeled.
    /// </summary>
    private GameState ApplyDestroyAllCreatures(StackItem item, DestroyAllCreaturesEffect effect, EventCause cause)
    {
        var enchantedIds = SortedKeyed.SetFrom(
            BattlefieldObjects()
                .Where(static card => card.AttachedToId is not null && HasSubtype(card, "Aura"))
                .Select(static card => card.AttachedToId!));
        bool Destroyable(GameObject card) =>
            card.Characteristics.IsCreature &&
            !IsIndestructible(card) &&
            (effect.Scope == AllCreaturesScope || !enchantedIds.Contains(card.Id));

        if (BattlefieldObjects().FirstOrDefault(card => Destroyable(card) && IsCommander(card)) is { } commander)
        {
            return Deferred(
                item,
                "destroy_all_creatures",
                DeferredEffectReasons.CommanderReplacementRequired,
                OneEntryMap("commander_designation_id", commander.CommanderDesignationId));
        }

        var game = this;
        long destroyedCount = 0;
        foreach (var player in Players.Values)
        {
            ImmutableArray<GameObject> destroyed =
                [.. player.Zones.Battlefield.Where(Destroyable).Select(static card => MoveToZone(card, Zone.Graveyard))];
            destroyedCount += destroyed.Length;
            game = game.WithPlayer(player with
            {
                Zones = player.Zones with
                {
                    Battlefield = [.. player.Zones.Battlefield.Where(card => !Destroyable(card))],
                    Graveyard = destroyed.AddRange(player.Zones.Graveyard),
                },
            });
        }

        var lifeGained = destroyedCount * (effect.ControllerLifeGainPerDestroyed ?? 0);
        return game.GainLife(item.ControllerId, lifeGained, cause).Applied(
            item,
            item.ControllerId,
            RulesValue.Map(
            [
                ("effect", "destroy_all_creatures"),
                ("scope", effect.Scope),
                ("destroyed_count", destroyedCount),
                ("life_gained", lifeGained),
                ("regeneration", effect.Regeneration),
            ]),
            cause);
    }

    /// <summary>Counters the selected spell: it leaves the stack for its owner's graveyard.</summary>
    private GameState ApplyCounterSpell(StackItem item, EventCause cause)
    {
        if (SelectedTarget(item) is not { } selected || FindStackSpell(selected.Id) is not { } target)
        {
            return Deferred(item, "counter_spell", DeferredEffectReasons.TargetMissing, RulesValue.EmptyMap);
        }

        // A countered commander would need the command-zone replacement the engine does not model, so
        // only this effect defers; the spell stays on the stack and the item's other effects still apply.
        if (CommanderReplacement(target.Card?.CommanderDesignationId ?? target.Payload.CommanderDesignationId, target.Id) is { } replacement)
        {
            return Deferred(item, "counter_spell", replacement.Reason, replacement.Details);
        }

        var game = this with { Stack = [.. Stack.Where(candidate => !string.Equals(candidate.Id, target.Id, StringComparison.Ordinal))] };
        if (target.Card is { } card && target.OwnerId is { } ownerId && game.Players.TryGetValue(ownerId, out var owner))
        {
            game = game.WithPlayer(owner with
            {
                Zones = owner.Zones with { Graveyard = owner.Zones.Graveyard.Insert(0, MoveToZone(card, Zone.Graveyard)) },
            });
        }

        return game.Applied(item, item.ControllerId, RulesValue.Map([("effect", "counter_spell"), ("target_id", target.Id)]), cause);
    }

    /// <summary>
    /// Puts the library card chosen at cast time onto the battlefield, tapped or untapped as the
    /// effect says, then shuffles the rest of the library. With no card chosen the search finds
    /// nothing and the library is still shuffled (rule 701.19b).
    /// </summary>
    private GameState ApplySearchLibrary(StackItem item, SearchLibraryToBattlefieldEffect effect, EventCause cause)
    {
        const string SearchEffect = "search_library_to_battlefield";
        if (!Players.TryGetValue(item.ControllerId, out var player))
        {
            return Deferred(item, SearchEffect, DeferredEffectReasons.PlayerMissing, RulesValue.EmptyMap);
        }

        if (item.Payload.SelectedLibraryCardId is not { } selectedId)
        {
            var shuffled = player.Zones with { Library = ShuffleLibrary(player.Zones.Library, SeededRank.SearchScope(item.Id), player.Id) };
            return WithPlayer(player with { Zones = shuffled }).Applied(
                item,
                player.Id,
                RulesValue.Map([("effect", SearchEffect), ("selected_object_id", RulesValue.Null), ("selected_card_id", RulesValue.Null), ("tapped", RulesValue.Null)]),
                cause);
        }

        if (!TryTakeObject(player.Zones.Library, selectedId, out var selected, out var library))
        {
            return Deferred(item, SearchEffect, DeferredEffectReasons.LibraryCardNotFound, RulesValue.EmptyMap);
        }

        if (!SearchSelectorMatches(selected, effect.Selector))
        {
            return Deferred(item, SearchEffect, DeferredEffectReasons.InvalidLibraryCard, RulesValue.EmptyMap);
        }

        // The found card enters through the shared path, so its own enters-tapped rules apply; the
        // effect may tap it too.
        var entered = EnterBattlefield(selected, player);
        if (effect.EntersTapped)
        {
            entered = entered with { Tapped = true };
        }

        var zones = player.Zones with
        {
            Library = ShuffleLibrary(library, SeededRank.SearchScope(item.Id), player.Id),
            Battlefield = player.Zones.Battlefield.Insert(0, entered),
        };
        var placed = WithPlayer(player with { Zones = zones });

        // The untap condition counts the lands on the battlefield after the found land has entered.
        if (entered.Tapped && effect.UntapIf is { } condition && placed.ControlsMinimumLands(player.Id, condition.MinLands))
        {
            entered = entered with { Tapped = false };
            placed = placed.UpdateBattlefieldObject(player.Id, entered.Id, static card => card with { Tapped = false });
        }

        return placed.Applied(
            item,
            player.Id,
            RulesValue.Map(
            [
                ("effect", SearchEffect),
                ("selected_object_id", entered.Id),
                ("selected_card_id", entered.CardId),
                ("tapped", entered.Tapped),
            ]),
            cause);
    }

    /// <summary>
    /// The selected object target, looked up again for each effect: an earlier effect of the same
    /// item may already have moved it. Null when it is gone.
    /// </summary>
    private GameObject? SelectedBattlefieldObject(StackItem item) =>
        SelectedTarget(item) is { } selected ? FindBattlefieldObject(selected.Id) : null;

    /// <summary>The player an effect's recipient names: the controller, or the selected player target.</summary>
    private static string? EffectRecipient(StackItem item, string recipient) =>
        string.Equals(recipient, TargetPlayerRecipient, StringComparison.Ordinal)
            ? SelectedTargetId(item, TargetType.Player)
            : item.ControllerId;

    /// <summary>Marks damage on a battlefield object and, when the amount is positive, records its cause.</summary>
    private GameState DamageObject(string objectId, long amount, EventCause cause) =>
        FindBattlefieldObject(objectId) is { } card
            ? UpdateBattlefieldObject(card.ControllerId, objectId, damaged => damaged with
            {
                Damage = damaged.Damage + amount,
                DamageCause = amount > 0 ? cause : damaged.DamageCause,
            })
            : this;

    /// <summary>Lowers a player's life total and, when the amount is positive, records the loss's cause.</summary>
    private GameState LowerLife(PlayerState player, long amount, EventCause cause) =>
        WithPlayer(player with { Life = player.Life - amount, LifeLossCause = amount > 0 ? cause : player.LifeLossCause });

    /// <summary>Moves a battlefield object to the front of its owner's graveyard or exile.</summary>
    private GameState MoveFromBattlefield(GameObject card, Zone destination)
    {
        var holder = Players.Values.First(player => player.Zones.Battlefield.Any(candidate => candidate.Id == card.Id));
        var game = WithPlayer(holder with
        {
            Zones = holder.Zones with { Battlefield = [.. holder.Zones.Battlefield.Where(candidate => candidate.Id != card.Id)] },
        });
        var ownerId = game.Players.ContainsKey(card.OwnerId) ? card.OwnerId : holder.Id;
        var owner = game.Players[ownerId];
        var moved = MoveToZone(card, destination);
        var zones = destination == Zone.Exile
            ? owner.Zones with { Exile = owner.Zones.Exile.Insert(0, moved) }
            : owner.Zones with { Graveyard = owner.Zones.Graveyard.Insert(0, moved) };
        return game.WithPlayer(owner with { Zones = zones });
    }

    private GameState GainLife(string playerId, long amount, EventCause cause)
    {
        if (amount <= 0 || !Players.TryGetValue(playerId, out var player) || player.HasLost)
        {
            return this;
        }

        return WithPlayer(player with { Life = player.Life + amount })
            .AppendEvent(GameEventTypes.LifeGained, playerId, null, null, OneEntryMap("amount", amount), cause);
    }

    private static bool IsModeledCharacteristics(CreatureCharacteristicsEffect effect) =>
        long.TryParse(effect.Power, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _) &&
        long.TryParse(effect.Toughness, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _);

    private static bool IsModeledCostReduction(CostReductionEffect effect) =>
        effect.Scope is "controller_artifact_spells" or "controller_aura_spells" && effect.Generic > 0;
}
