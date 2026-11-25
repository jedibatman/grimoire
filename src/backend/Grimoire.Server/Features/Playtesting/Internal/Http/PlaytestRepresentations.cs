using System.Text.Json;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Engine;
using Grimoire.Server.Features.Decks.Contracts;
using Grimoire.Server.Features.Playtesting.Internal.Adapter;
using Grimoire.Server.Features.Playtesting.Internal.Game;
using Grimoire.Server.Features.Playtesting.Internal.Readiness;

namespace Grimoire.Server.Features.Playtesting.Internal.Http;

// Every playtest response is built here, and a session's only from PlaytestPlayerView, the
// p1 projection the session port returns, and the seat assignments the owner chose. No type
// below can carry a game, the omniscient or public projection, or another seat's view; open
// argument and metadata maps travel as the JSON of their rules values.

/// <summary>The setup of the playtester page: the route's deck, whether it is supported, and the opponent candidates.</summary>
internal sealed record PlaytestSetupResponse(
    PlaytestDeckSummaryResponse Deck,
    bool Supported,
    IReadOnlyList<PlaytestDeckSummaryResponse> OpponentCandidates)
{
    public static PlaytestSetupResponse From(PlaytestSetup setup) =>
        new(
            PlaytestDeckSummaryResponse.From(setup.Deck),
            setup.Supported,
            [.. setup.OpponentCandidates.Select(PlaytestDeckSummaryResponse.From)]);
}

/// <summary>One of the owner's decks.</summary>
internal sealed record PlaytestDeckSummaryResponse(Guid Id, string Name, string Format, DateTimeOffset InsertedAt, DateTimeOffset UpdatedAt)
{
    public static PlaytestDeckSummaryResponse From(DeckSummary deck) =>
        new(deck.Id, deck.Name, deck.Format, deck.InsertedAt, deck.UpdatedAt);
}

/// <summary>The grouped readiness report: table blockers, then each seat's, with the facts it was evaluated from.</summary>
internal sealed record PlaytestReadinessResponse(
    bool Ready,
    IReadOnlyList<PlaytestBlockerResponse> Blockers,
    IReadOnlyList<PlaytestDeckReadinessResponse> Decks,
    PlaytestReadinessFactsResponse Facts)
{
    public static PlaytestReadinessResponse From(PlaytestReadinessReport report) =>
        new(
            report.Ready,
            [.. report.Blockers.Select(PlaytestBlockerResponse.From)],
            [.. report.DeckResults.Select(PlaytestDeckReadinessResponse.From)],
            PlaytestReadinessFactsResponse.From(report.Facts));
}

/// <summary>One blocker; <see cref="Details"/> is an open map whose keys stay as readiness gave them.</summary>
internal sealed record PlaytestBlockerResponse(
    string Scope,
    Guid? DeckId,
    string? DeckName,
    string Code,
    string Message,
    int Count,
    JsonElement Details)
{
    public static PlaytestBlockerResponse From(PlaytestReadinessBlocker blocker) =>
        new(blocker.Scope, blocker.DeckId, blocker.DeckName, blocker.Code, blocker.Message, blocker.Count, PlaytestWire.Json(blocker.Details));
}

/// <summary>One seat's readiness.</summary>
internal sealed record PlaytestDeckReadinessResponse(
    Guid DeckId,
    string DeckName,
    string Format,
    string PlayerId,
    string Controller,
    bool Ready,
    string ValidationStatus,
    IReadOnlyList<PlaytestBlockerResponse> Blockers)
{
    public static PlaytestDeckReadinessResponse From(PlaytestDeckReadiness deck) =>
        new(
            deck.DeckId,
            deck.DeckName,
            deck.Format,
            deck.PlayerId,
            PlaytestWire.Controller(deck.Controller),
            deck.Ready,
            deck.ValidationStatus switch
            {
                DeckCommanderValidationStatus.Valid => "valid",
                DeckCommanderValidationStatus.Invalid => "invalid",
                _ => throw new ArgumentOutOfRangeException(nameof(deck), deck.ValidationStatus, null),
            },
            [.. deck.Blockers.Select(PlaytestBlockerResponse.From)]);
}

/// <summary>The inputs a readiness report was evaluated from.</summary>
internal sealed record PlaytestReadinessFactsResponse(
    string SessionFingerprint,
    string SnapshotDigest,
    string? RulesetStatus,
    string? RulesetVersion,
    Guid? BanlistSnapshotId,
    string? BanlistStatus,
    int BanlistUnresolvedEntryCount,
    bool CatalogReady,
    string CapabilityBundleVersion,
    int UnsupportedCardCount)
{
    public static PlaytestReadinessFactsResponse From(PlaytestReadinessFacts facts) =>
        new(
            facts.SessionFingerprint,
            facts.SnapshotDigest,
            facts.RulesetStatus,
            facts.RulesetVersion,
            facts.BanlistSnapshotId,
            facts.BanlistStatus,
            facts.BanlistUnresolvedEntryCount,
            facts.CatalogReady,
            facts.CapabilityBundleVersion,
            facts.UnsupportedCardCount);
}

/// <summary>The <c>p1</c> read model of a session.</summary>
/// <param name="SessionId">The opaque handle; a lookup key, never a credential.</param>
/// <param name="Status"><c>waiting</c> or <c>finished</c>.</param>
/// <param name="SessionFingerprint">The session fingerprint.</param>
/// <param name="StateHash">The public state hash the next command echoes as <c>expectedStateHash</c>.</param>
/// <param name="StopReason">The last AI stop reason, or null before any AI advance.</param>
/// <param name="Table">The turn, setup, combat, and stack.</param>
/// <param name="Commanders">Commander tax and casts, by commander designation.</param>
/// <param name="Players">Each seat as <c>p1</c> sees it, in seat order.</param>
/// <param name="LegalActions">The actions <c>p1</c> may take now.</param>
/// <param name="ActionLog">The log as <c>p1</c> sees it.</param>
internal sealed record PlaytestSessionResponse(
    string SessionId,
    string Status,
    string SessionFingerprint,
    string StateHash,
    string? StopReason,
    PlaytestTableResponse Table,
    IReadOnlyList<PlaytestCommanderResponse> Commanders,
    IReadOnlyList<PlaytestPlayerResponse> Players,
    IReadOnlyList<PlaytestLegalActionResponse> LegalActions,
    IReadOnlyList<PlaytestActionLogEntryResponse> ActionLog)
{
    /// <summary>
    /// The read model of <paramref name="view"/>, the <c>p1</c> projection, with each seat's deck
    /// from <paramref name="assignments"/>.
    /// </summary>
    public static PlaytestSessionResponse From(string sessionId, PlaytestPlayerView view, IEnumerable<PlaytestSeatAssignment> assignments)
    {
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(assignments);
        var seats = assignments.ToDictionary(static seat => seat.PlayerId, StringComparer.Ordinal);
        var table = view.Table;
        return new PlaytestSessionResponse(
            sessionId,
            view.Status,
            view.SessionFingerprint,
            view.StateHash,
            view.StopReason,
            PlaytestTableResponse.From(table),
            [.. table.Commander.Tax.Keys
                .Union(table.Commander.Casts.Keys, StringComparer.Ordinal)
                .Order(StringComparer.Ordinal)
                .Select(designation => new PlaytestCommanderResponse(
                    designation,
                    table.Commander.Tax.GetValueOrDefault(designation),
                    table.Commander.Casts.GetValueOrDefault(designation)))],
            [.. table.Players.Values
                .OrderBy(static player => player.SeatIndex)
                .ThenBy(static player => player.Id, StringComparer.Ordinal)
                .Select(player => PlaytestPlayerResponse.From(player, table, seats.GetValueOrDefault(player.Id)))],
            [.. view.LegalActions.Select(PlaytestLegalActionResponse.From)],
            [.. view.ActionLog.Select(PlaytestActionLogEntryResponse.From)]);
    }

    /// <summary>Only the type name and status: the read model carries the handle, hashes, and cards.</summary>
    public override string ToString() => $"{nameof(PlaytestSessionResponse)} {{ Status = {Status} }}";
}

/// <summary>The turn, setup, combat, priority, and stack of the table.</summary>
internal sealed record PlaytestTableResponse(
    long TurnNumber,
    string Phase,
    string Step,
    string? ActivePlayerId,
    string? PriorityPlayerId,
    string SetupPhase,
    string? StartingPlayerId,
    string CombatPhase,
    IReadOnlyList<PlaytestStackItemResponse> Stack)
{
    public static PlaytestTableResponse From(GameView table) =>
        new(
            table.Turn.Number,
            PlaytestWire.Of(table.Turn.Phase),
            PlaytestWire.Of(table.Turn.Step),
            table.ActivePlayerId,
            table.PriorityPlayerId,
            PlaytestWire.Of(table.Setup.Phase),
            table.Setup.StartingPlayerId,
            PlaytestWire.Of(table.Combat.Phase),
            [.. table.Stack.Select(PlaytestStackItemResponse.From)]);
}

/// <summary>One stack item, top first: its identity, object, and chosen targets.</summary>
internal sealed record PlaytestStackItemResponse(
    string Id,
    string Type,
    string ControllerId,
    PlaytestObjectResponse? Card,
    IReadOnlyList<PlaytestTargetResponse> Targets)
{
    public static PlaytestStackItemResponse From(StackItemView item) =>
        new(
            item.Id,
            PlaytestWire.Of(item.Type),
            item.ControllerId,
            item.Card is { } card ? PlaytestObjectResponse.From(card) : null,
            [.. item.Targets.Select(static target => new PlaytestTargetResponse(target.Id, PlaytestWire.Of(target.Type)))]);
}

/// <summary>A chosen target.</summary>
internal sealed record PlaytestTargetResponse(string Id, string Type);

/// <summary>A commander's tax on its next cast and its casts from the command zone.</summary>
internal sealed record PlaytestCommanderResponse(string DesignationId, long Tax, long Casts);

/// <summary>Combat damage one commander dealt to a player.</summary>
internal sealed record PlaytestCommanderDamageResponse(string DesignationId, long Damage);

/// <summary>
/// One seat as <c>p1</c> sees it: counts for every hidden zone, the public zones, and
/// <see cref="Hand"/> only when the projection shows it (<c>p1</c>'s own).
/// </summary>
internal sealed record PlaytestPlayerResponse(
    string PlayerId,
    long SeatIndex,
    Guid? DeckId,
    string? DeckName,
    string Controller,
    long Life,
    bool HasLost,
    long LibraryCount,
    long HandCount,
    IReadOnlyList<PlaytestObjectResponse>? Hand,
    IReadOnlyList<PlaytestPermanentResponse> Battlefield,
    IReadOnlyList<PlaytestObjectResponse> Graveyard,
    IReadOnlyList<PlaytestObjectResponse> Exile,
    IReadOnlyList<PlaytestObjectResponse> Command,
    IReadOnlyList<PlaytestCommanderDamageResponse> CommanderDamage)
{
    public static PlaytestPlayerResponse From(PlayerView player, GameView table, PlaytestSeatAssignment? seat)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(table);
        var zones = player.Zones;
        return new PlaytestPlayerResponse(
            player.Id,
            player.SeatIndex,
            seat?.DeckId,
            seat?.DeckName,
            PlaytestWire.Controller(seat?.Controller ?? PlaytestSeatController.Ai),
            player.Life,
            player.HasLost,
            zones.LibraryCount,
            zones.HandCount,
            zones.Hand is { IsDefault: false } hand ? [.. hand.Select(PlaytestObjectResponse.From)] : null,
            [.. zones.Battlefield.Select(PlaytestPermanentResponse.From)],
            [.. zones.Graveyard.Select(PlaytestObjectResponse.From)],
            [.. zones.Exile.Select(PlaytestObjectResponse.From)],
            [.. zones.Command.Select(PlaytestObjectResponse.From)],
            table.Commander.Damage.TryGetValue(player.Id, out var damage)
                ? [.. damage.Select(static pair => new PlaytestCommanderDamageResponse(pair.Key, pair.Value))]
                : []);
    }
}

/// <summary>A card the projection shows, with its printed characteristics.</summary>
internal sealed record PlaytestObjectResponse(
    string Id,
    string CardId,
    string? Name,
    string OwnerId,
    string ControllerId,
    string Zone,
    string? CommanderDesignationId,
    string? AttachedToId,
    bool Tapped,
    bool SummoningSick,
    long Damage,
    string? TypeLine,
    string? ManaCost,
    long? Power,
    long? Toughness)
{
    public static PlaytestObjectResponse From(GameObject card)
    {
        ArgumentNullException.ThrowIfNull(card);
        var characteristics = card.Characteristics;
        return new PlaytestObjectResponse(
            card.Id,
            card.CardId,
            card.Name ?? characteristics.Capability?.Name,
            card.OwnerId,
            card.ControllerId,
            PlaytestWire.Of(card.Zone),
            card.CommanderDesignationId,
            card.AttachedToId,
            card.Tapped,
            card.SummoningSick,
            card.Damage,
            characteristics.TypeLine,
            characteristics.ManaCost,
            characteristics.Power,
            characteristics.Toughness);
    }
}

/// <summary>A battlefield object with the characteristics continuous modifiers give it.</summary>
internal sealed record PlaytestPermanentResponse(
    PlaytestObjectResponse Card,
    long? Power,
    long? Toughness,
    IReadOnlyList<string> Keywords,
    bool IsModified)
{
    public static PlaytestPermanentResponse From(PermanentView permanent) =>
        new(PlaytestObjectResponse.From(permanent.Card), permanent.Power, permanent.Toughness, [.. permanent.Keywords], permanent.IsModified);
}

/// <summary>
/// One of <c>p1</c>'s legal actions: its identifier (echoed as <c>actionId</c>), its type, the
/// name of the object it is about when <c>p1</c> can see it, its engine-bound arguments, its
/// inputs with their options, and its costs.
/// </summary>
internal sealed record PlaytestLegalActionResponse(
    string Id,
    string Type,
    string? ObjectName,
    JsonElement Args,
    IReadOnlyList<PlaytestActionInputResponse> Inputs,
    IReadOnlyList<PlaytestActionCostResponse> Costs)
{
    public static PlaytestLegalActionResponse From(PlaytestActionView action) =>
        new(
            action.Id,
            action.Type,
            action.ObjectName,
            PlaytestWire.Json(action.Args),
            [.. action.Inputs.Select(PlaytestActionInputResponse.From)],
            [.. action.Costs.Select(PlaytestActionCostResponse.From)]);
}

/// <summary>
/// One input an action declares. <see cref="Choice"/> is the <c>choices</c> member that carries
/// it, or null when the browser cannot supply it.
/// </summary>
internal sealed record PlaytestActionInputResponse(
    string Key,
    string? Choice,
    string Kind,
    bool Required,
    long? Min,
    long? Max,
    IReadOnlyList<PlaytestInputOptionResponse> Options)
{
    public static PlaytestActionInputResponse From(ActionInput input) =>
        new(
            input.Key,
            PlaytestChoices.ChoiceOf(input.Key),
            input.Kind,
            input.Required,
            input.Min,
            input.Max,
            [.. input.Options.Select(static option => new PlaytestInputOptionResponse(
                option.Id,
                option.Label,
                PlaytestWire.Json(option.Value),
                PlaytestWire.Json(option.Details)))]);
}

/// <summary>One published option; <see cref="Value"/> is what the choice sends back.</summary>
internal sealed record PlaytestInputOptionResponse(string Id, string? Label, JsonElement Value, JsonElement Details);

/// <summary>
/// A cost an action requires: a casting cost (<c>casting_cost</c>, with the source zone, base,
/// additions such as commander tax, reductions, and total) or an activation cost
/// (<c>activation_cost</c>, with the object, ability, and its tap, sacrifice, discard, mana, and
/// life parts). The members of the other kind are null.
/// </summary>
internal sealed record PlaytestActionCostResponse(
    string Type,
    bool Payable,
    string? SourceZone,
    PlaytestManaCostResponse? Base,
    IReadOnlyList<PlaytestCostAdjustmentResponse> Additions,
    IReadOnlyList<PlaytestCostAdjustmentResponse> Reductions,
    PlaytestManaCostResponse? Total,
    string? ObjectId,
    long? AbilityIndex,
    bool? Tap,
    bool? SacrificeSelf,
    bool? DiscardSelf,
    PlaytestManaCostResponse? Mana,
    long? Life)
{
    public static PlaytestActionCostResponse From(ActionCostRequest cost) => cost switch
    {
        CostRequest casting => new(
            "casting_cost",
            casting.Payable,
            PlaytestWire.Of(casting.SourceZone),
            PlaytestManaCostResponse.From(casting.Base),
            [.. casting.Additions.Select(PlaytestCostAdjustmentResponse.From)],
            [.. casting.Reductions.Select(PlaytestCostAdjustmentResponse.From)],
            PlaytestManaCostResponse.From(casting.Total),
            null,
            null,
            null,
            null,
            null,
            null,
            null),
        ActivationCostRequest activation => new(
            "activation_cost",
            activation.Payable,
            null,
            null,
            [],
            [],
            null,
            activation.ObjectId,
            activation.AbilityIndex,
            activation.Tap,
            activation.SacrificeSelf,
            activation.DiscardSelf,
            PlaytestManaCostResponse.From(activation.Mana),
            activation.Life),
        _ => throw new ArgumentOutOfRangeException(nameof(cost), cost.GetType().Name, null),
    };
}

/// <summary>A mana cost by symbol.</summary>
internal sealed record PlaytestManaCostResponse(long White, long Blue, long Black, long Red, long Green, long Colorless, long Generic)
{
    public static PlaytestManaCostResponse? From(Cost? cost) =>
        cost is null ? null : new(cost.White, cost.Blue, cost.Black, cost.Red, cost.Green, cost.Colorless, cost.Generic);
}

/// <summary>A generic-mana addition or reduction, such as commander tax.</summary>
internal sealed record PlaytestCostAdjustmentResponse(string Type, long Generic, string? Scope, string? SourceObjectId, string? SourceCardId)
{
    public static PlaytestCostAdjustmentResponse From(CostAdjustment adjustment) =>
        new(adjustment.Type, adjustment.Generic, adjustment.Scope, adjustment.SourceObjectId, adjustment.SourceCardId);
}

/// <summary>
/// One action-log entry as <c>p1</c> sees it: the public metadata every viewer sees, and the
/// private metadata only of <c>p1</c>'s own entries.
/// </summary>
internal sealed record PlaytestActionLogEntryResponse(
    int Index,
    string PlayerId,
    string ActionId,
    string ActionType,
    string StateHashBefore,
    string StateHashAfter,
    JsonElement Public,
    JsonElement Private)
{
    public static PlaytestActionLogEntryResponse From(ActionLogEntryView entry) =>
        new(
            entry.Index,
            entry.PlayerId,
            entry.ActionId,
            entry.ActionType,
            entry.StateHashBefore,
            entry.StateHashAfter,
            PlaytestWire.Json(entry.Public),
            PlaytestWire.Json(entry.Private));
}

/// <summary>
/// An action or continue answer: the current read model, the stop reason, the AI steps this
/// command took, whether it was answered from the idempotency ledger, and the rules error code
/// when an AI step failed (the steps before it stay applied).
/// </summary>
internal sealed record PlaytestCommandResponse(
    PlaytestSessionResponse Session,
    string? StopReason,
    int AiSteps,
    bool Replayed,
    string? AiFailureReason)
{
    /// <summary>Only the outcome: the nested session carries the handle, hashes, and cards.</summary>
    public override string ToString() =>
        $"{nameof(PlaytestCommandResponse)} {{ StopReason = {StopReason}, AiSteps = {AiSteps}, Replayed = {Replayed} }}";
}

/// <summary>The snake_case wire tokens of the engine's enumerations, and rules values as JSON.</summary>
internal static class PlaytestWire
{
    /// <summary>The canonical JSON of a rules value.</summary>
    public static JsonElement Json(RulesValue value)
    {
        ArgumentNullException.ThrowIfNull(value);
        using var document = JsonDocument.Parse(CanonicalWriter.Write(value));
        return document.RootElement.Clone();
    }

    public static string Controller(PlaytestSeatController controller) => controller switch
    {
        PlaytestSeatController.Human => "human",
        PlaytestSeatController.Ai => "ai",
        _ => throw new ArgumentOutOfRangeException(nameof(controller), controller, null),
    };

    public static string Of(Zone value) => value switch
    {
        Zone.Library => "library",
        Zone.Hand => "hand",
        Zone.Battlefield => "battlefield",
        Zone.Graveyard => "graveyard",
        Zone.Exile => "exile",
        Zone.Command => "command",
        Zone.Stack => "stack",
        _ => throw new ArgumentOutOfRangeException(nameof(value), value, null),
    };

    public static string Of(TurnPhase value) => value switch
    {
        TurnPhase.Beginning => "beginning",
        TurnPhase.Main => "main",
        TurnPhase.Combat => "combat",
        TurnPhase.Ending => "ending",
        _ => throw new ArgumentOutOfRangeException(nameof(value), value, null),
    };

    public static string Of(TurnStep value) => value switch
    {
        TurnStep.Untap => "untap",
        TurnStep.Upkeep => "upkeep",
        TurnStep.Draw => "draw",
        TurnStep.PrecombatMain => "precombat_main",
        TurnStep.BeginningOfCombat => "beginning_of_combat",
        TurnStep.DeclareAttackers => "declare_attackers",
        TurnStep.DeclareBlockers => "declare_blockers",
        TurnStep.CombatDamage => "combat_damage",
        TurnStep.EndOfCombat => "end_of_combat",
        TurnStep.PostcombatMain => "postcombat_main",
        TurnStep.EndStep => "end_step",
        TurnStep.Cleanup => "cleanup",
        _ => throw new ArgumentOutOfRangeException(nameof(value), value, null),
    };

    public static string Of(SetupPhase value) => value switch
    {
        SetupPhase.Mulligans => "mulligans",
        SetupPhase.Complete => "complete",
        _ => throw new ArgumentOutOfRangeException(nameof(value), value, null),
    };

    public static string Of(CombatPhase value) => value switch
    {
        CombatPhase.None => "none",
        CombatPhase.DeclareAttackers => "declare_attackers",
        CombatPhase.DeclareBlockers => "declare_blockers",
        CombatPhase.Complete => "complete",
        _ => throw new ArgumentOutOfRangeException(nameof(value), value, null),
    };

    public static string Of(StackItemType value) => value switch
    {
        StackItemType.Spell => "spell",
        StackItemType.TriggeredAbility => "triggered_ability",
        StackItemType.ActivatedAbility => "activated_ability",
        _ => throw new ArgumentOutOfRangeException(nameof(value), value, null),
    };

    public static string Of(TargetType value) => value switch
    {
        TargetType.Player => "player",
        TargetType.GameObject => "game_object",
        TargetType.StackItem => "stack_item",
        _ => throw new ArgumentOutOfRangeException(nameof(value), value, null),
    };
}
