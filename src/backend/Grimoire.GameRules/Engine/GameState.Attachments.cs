using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;

namespace Grimoire.GameRules.Engine;

/// <summary>Attachments: attaching, detaching, and the invalid-attachment state-based action.</summary>
public sealed partial record GameState
{
    private const string GraveyardCleanup = "graveyard";

    /// <summary>Attaches a modeled battlefield attachment to a legal battlefield host; the caller supplies the cause.</summary>
    internal RulesResult<GameState> AttachObject(string playerId, string attachmentId, string hostId, EventCause cause)
    {
        if (AttachmentActorError(playerId) is { } actorError)
        {
            return RulesResult.Failure<GameState>(actorError);
        }

        if (string.Equals(attachmentId, hostId, StringComparison.Ordinal))
        {
            return RulesResult.Failure<GameState>(RulesErrorCodes.AttachmentSelfReference);
        }

        if (ControlledAttachment(playerId, attachmentId) is not { } attachment)
        {
            return RulesResult.Failure<GameState>(AttachmentLookupError(playerId, attachmentId));
        }

        if (FindBattlefieldObject(hostId) is not { } host)
        {
            return RulesResult.Failure<GameState>(RulesErrorCodes.AttachmentHostNotFound);
        }

        if (AttachmentHostError(attachment, host) is { } hostError)
        {
            return RulesResult.Failure<GameState>(hostError);
        }

        return RulesResult.Success(UpdateBattlefieldObject(playerId, attachmentId, card => card with { AttachedToId = hostId })
            .AppendEvent(
                GameEventTypes.ObjectAttached,
                playerId,
                attachmentId,
                Zone.Battlefield,
                RulesValue.Map([("card_id", attachment.CardId), ("attached_to_id", hostId)]),
                cause));
    }

    /// <summary>Detaches a modeled battlefield attachment; the caller supplies the cause.</summary>
    internal RulesResult<GameState> DetachObject(string playerId, string attachmentId, EventCause cause)
    {
        if (AttachmentActorError(playerId) is { } actorError)
        {
            return RulesResult.Failure<GameState>(actorError);
        }

        if (ControlledAttachment(playerId, attachmentId) is not { } attachment)
        {
            return RulesResult.Failure<GameState>(AttachmentLookupError(playerId, attachmentId));
        }

        if (attachment.AttachedToId is not { } hostId)
        {
            return RulesResult.Failure<GameState>(RulesErrorCodes.AttachmentNotAttached);
        }

        return RulesResult.Success(UpdateBattlefieldObject(playerId, attachmentId, static card => card with { AttachedToId = null })
            .AppendEvent(
                GameEventTypes.ObjectDetached,
                playerId,
                attachmentId,
                Zone.Battlefield,
                RulesValue.Map([("card_id", attachment.CardId), ("attached_to_id", hostId), ("reason", "manual")]),
                cause));
    }

    /// <summary>
    /// Detaches attachments whose host has left or is no longer legal, moving Auras to the graveyard,
    /// and returns the actions applied as event details.
    /// </summary>
    internal (GameState Game, ImmutableArray<RulesMap> Actions) DetachInvalidAttachments()
    {
        var hosts = SortedKeyed.From(BattlefieldObjects().Select(static card => KeyValuePair.Create(card.Id, card)));
        var game = this;
        var actions = ImmutableArray.CreateBuilder<RulesMap>();
        var buried = ImmutableArray.CreateBuilder<GameObject>();
        foreach (var player in Players.Values)
        {
            var battlefield = ImmutableArray.CreateBuilder<GameObject>();
            var graveyard = ImmutableArray.CreateBuilder<GameObject>();
            var actionsBefore = actions.Count;
            foreach (var card in player.Zones.Battlefield)
            {
                if (InvalidAttachmentReason(card, hosts) is not { } reason)
                {
                    battlefield.Add(card);
                    continue;
                }

                var toGraveyard = string.Equals(card.Characteristics.AttachmentCleanup, GraveyardCleanup, StringComparison.Ordinal);
                if (toGraveyard)
                {
                    graveyard.Add(MoveToZone(card, Zone.Graveyard));
                    buried.Add(card);
                }
                else
                {
                    battlefield.Add(card with { AttachedToId = null });
                }

                actions.Add(RulesValue.Map(
                [
                    ("type", toGraveyard ? "attachment_put_into_graveyard" : "attachment_detached"),
                    ("player_id", card.ControllerId),
                    ("object_id", card.Id),
                    ("card_id", card.CardId),
                    ("attached_to_id", card.AttachedToId),
                    ("destination", toGraveyard ? "graveyard" : "battlefield"),
                    ("reason", reason),
                ]));
            }

            if (actions.Count > actionsBefore)
            {
                game = game.WithPlayer(player with
                {
                    Zones = player.Zones with
                    {
                        Battlefield = battlefield.ToImmutable(),
                        Graveyard = graveyard.ToImmutable().AddRange(player.Zones.Graveyard),
                    },
                });
            }
        }

        game = buried.Aggregate(game, static (current, card) =>
            current.RecordZoneChange(card, Zone.Graveyard, ZoneChangeReason.InvalidAttachment, EventCause.StateBased(null)));
        foreach (var action in actions)
        {
            var entries = action.Entries;
            game = game.AppendEvent(
                GameEventTypes.StateBasedActionApplied,
                ((RulesText)entries["player_id"]).Value,
                ((RulesText)entries["object_id"]).Value,
                entries["destination"] is RulesText { Value: "graveyard" } ? Zone.Graveyard : Zone.Battlefield,
                RulesValue.Map(
                [
                    ("action", entries["type"]),
                    ("card_id", entries["card_id"]),
                    ("attached_to_id", entries["attached_to_id"]),
                    ("reason", entries["reason"]),
                ]),
                EventCause.StateBased(null));
        }

        return (game, actions.ToImmutable());
    }

    /// <summary>
    /// Why an attachment cannot stay on its host: an Aura with no host, an unmodeled attachment state,
    /// a self-reference, a host that left the battlefield, or a host it can no longer enchant or equip.
    /// </summary>
    private static string? InvalidAttachmentReason(GameObject card, ImmutableSortedDictionary<string, GameObject> hosts)
    {
        if (card.AttachedToId is not { } hostId)
        {
            return string.Equals(card.Characteristics.AttachmentCleanup, GraveyardCleanup, StringComparison.Ordinal)
                ? "unattached_aura"
                : null;
        }

        if (!card.Characteristics.IsAttachment)
        {
            return "unmodeled_attachment_state";
        }

        if (string.Equals(hostId, card.Id, StringComparison.Ordinal))
        {
            return RulesErrorCodes.AttachmentSelfReference;
        }

        return hosts.TryGetValue(hostId, out var host) ? AttachmentHostError(card, host) : "missing_attachment_host";
    }

    /// <summary>
    /// Why <paramref name="host"/> cannot carry <paramref name="attachment"/>: a creature-only
    /// attachment needs a creature, a permanent attachment needs a permanent, and any other host kind
    /// is unsupported. Null when the host is legal.
    /// </summary>
    private static string? AttachmentHostError(GameObject attachment, GameObject host) =>
        attachment.Characteristics.AttachmentHost?.ToLowerInvariant() switch
        {
            "creature" => host.Characteristics.IsCreature ? null : RulesErrorCodes.IllegalAttachmentHost,
            "permanent" => IsBattlefieldPermanent(host) ? null : RulesErrorCodes.IllegalAttachmentHost,
            _ => RulesErrorCodes.UnsupportedAttachmentHost,
        };

    private static bool IsBattlefieldPermanent(GameObject card)
    {
        var types = card.Characteristics.CardTypes;
        return (!types.IsEmpty && !types.Any(static type => type is "Instant" or "Sorcery")) ||
               card.Characteristics.IsCreature ||
               card.Characteristics.IsLand;
    }

    private string? AttachmentActorError(string playerId) =>
        !Players.ContainsKey(playerId) ? RulesErrorCodes.UnknownPlayer
        : IsLost(playerId) ? RulesErrorCodes.PlayerLost
        : null;

    /// <summary>The player's battlefield object with the identifier, when it is a modeled attachment.</summary>
    private GameObject? ControlledAttachment(string playerId, string attachmentId) =>
        Players[playerId].Zones.Battlefield.FirstOrDefault(card => string.Equals(card.Id, attachmentId, StringComparison.Ordinal)) is { } card &&
        card.Characteristics.IsAttachment
            ? card
            : null;

    private string AttachmentLookupError(string playerId, string attachmentId) =>
        Players[playerId].Zones.Battlefield.Any(card => string.Equals(card.Id, attachmentId, StringComparison.Ordinal))
            ? RulesErrorCodes.ObjectNotAttachment
            : RulesErrorCodes.ObjectNotOnBattlefield;
}
