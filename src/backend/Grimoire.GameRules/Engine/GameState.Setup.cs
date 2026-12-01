using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;

namespace Grimoire.GameRules.Engine;

/// <summary>Opening hands: mulligan declarations in turn order, free mulligans, and bottoming.</summary>
public sealed partial record GameState
{
    /// <summary>The number of mulligans a Commander player takes without bottoming a card.</summary>
    private const long FreeMulligans = 1;

    /// <summary>Declares a mulligan for the current declaration round.</summary>
    internal RulesResult<GameState> TakeMulligan(string playerId)
    {
        if (SetupDeclarationError(playerId) is { } error)
        {
            return RulesResult.Failure<GameState>(error);
        }

        if (!MulliganAllowed(playerId))
        {
            return RulesResult.Failure<GameState>(RulesErrorCodes.MulliganLimitReached);
        }

        var declared = this with
        {
            Setup = Setup with { MulliganDeclarations = Setup.MulliganDeclarations.SetItem(playerId, MulliganDeclaration.Mulligan) },
        };
        return RulesResult.Success(
            declared.AppendEvent(GameEventTypes.MulliganDeclared, playerId, null, null, RulesValue.EmptyMap, EventCause.Setup(playerId)).ProcessMulliganDeclarations());
    }

    /// <summary>Keeps the opening hand for the current declaration round.</summary>
    internal RulesResult<GameState> KeepOpeningHand(string playerId)
    {
        if (SetupDeclarationError(playerId) is { } error)
        {
            return RulesResult.Failure<GameState>(error);
        }

        var kept = this with
        {
            Setup = Setup with
            {
                KeptPlayerIds = AppendUnique(Setup.KeptPlayerIds, playerId),
                MulliganDeclarations = Setup.MulliganDeclarations.SetItem(playerId, MulliganDeclaration.Keep),
            },
        };
        return RulesResult.Success(
            kept.AppendEvent(GameEventTypes.OpeningHandKept, playerId, null, null, RulesValue.EmptyMap, EventCause.Setup(playerId)).ProcessMulliganDeclarations());
    }

    /// <summary>
    /// Puts the cards the player owes on the bottom of their library; <paramref name="objectIds"/>
    /// is a list of hand object identifiers.
    /// </summary>
    internal RulesResult<GameState> BottomOpeningHandCards(string playerId, RulesValue objectIds)
    {
        var stateError = SetupPlayerError(playerId)
                         ?? (Setup.WaitingBottomPlayerIds.Contains(playerId, StringComparer.Ordinal)
                             ? null
                             : RulesErrorCodes.OpeningHandBottomingNotPending);
        if (stateError is not null)
        {
            return RulesResult.Failure<GameState>(stateError);
        }

        // A list of identifiers is the action's declared input shape; anything else is a bad argument value.
        if (objectIds is not RulesList list || !list.Items.All(static item => item is RulesText))
        {
            return RulesResult.Failure<GameState>(RulesErrorCodes.UnexpectedActionArgs);
        }

        ImmutableArray<string> ids = [.. list.Items.Cast<RulesText>().Select(static item => item.Value)];
        var error = (ids.Distinct(StringComparer.Ordinal).Count() == ids.Length ? null : RulesErrorCodes.DuplicateBottomCards)
                    ?? (ids.Length == CountFor(Setup.BottomCounts, playerId) ? null : RulesErrorCodes.InvalidBottomCount);
        if (error is not null)
        {
            return RulesResult.Failure<GameState>(error);
        }

        var player = Players[playerId];
        var wanted = SortedKeyed.SetFrom(ids);
        var bottomed = player.Zones.Hand.Where(card => wanted.Contains(card.Id)).ToImmutableArray();
        if (bottomed.Length != wanted.Count)
        {
            return RulesResult.Failure<GameState>(RulesErrorCodes.ObjectNotInHand);
        }

        var zones = player.Zones with
        {
            Hand = [.. player.Zones.Hand.Where(card => !wanted.Contains(card.Id))],
            Library = player.Zones.Library.AddRange(bottomed.Select(static card => MoveToZone(card, Zone.Library))),
        };
        var game = WithPlayer(player with { Zones = zones });
        game = game with { Setup = game.Setup with { BottomedPlayerIds = AppendUnique(game.Setup.BottomedPlayerIds, playerId) } };
        game = game.AppendEvent(
            GameEventTypes.OpeningHandBottomed,
            playerId,
            null,
            Zone.Library,
            OneEntryMap("object_ids", RulesValue.List(ids.Select(static id => (RulesValue)id))),
            EventCause.Setup(playerId));
        game = game with
        {
            Setup = game.Setup with
            {
                WaitingBottomPlayerIds = [.. game.Setup.WaitingBottomPlayerIds.Where(id => !string.Equals(id, playerId, StringComparison.Ordinal))],
            },
        };
        return RulesResult.Success(game.CloseMulligansIfComplete());
    }

    /// <summary>The first player in turn order who has neither kept nor declared this round; null when none.</summary>
    internal string? SetupDeclarerId() =>
        TurnOrder.FirstOrDefault(playerId =>
            !Setup.KeptPlayerIds.Contains(playerId, StringComparer.Ordinal) &&
            !Setup.MulliganDeclarations.ContainsKey(playerId));

    /// <summary>True when the player's next mulligan would still leave at least one card after bottoming.</summary>
    internal bool MulliganAllowed(string playerId)
    {
        var nextBottomCount = CountFor(Setup.MulligansTaken, playerId) + 1 - FreeMulligans;
        return Math.Max(nextBottomCount, 0) < Setup.OpeningHandSize;
    }

    private string? SetupPlayerError(string playerId)
    {
        if (Status != GameStatus.Waiting)
        {
            return RulesErrorCodes.GameNotActive;
        }

        if (!SetupOpen)
        {
            return RulesErrorCodes.SetupPhaseClosed;
        }

        if (!Players.ContainsKey(playerId))
        {
            return RulesErrorCodes.UnknownPlayer;
        }

        return IsLost(playerId) ? RulesErrorCodes.PlayerLost : null;
    }

    private string? SetupDeclarationError(string playerId)
    {
        if (SetupPlayerError(playerId) is { } error)
        {
            return error;
        }

        if (Setup.KeptPlayerIds.Contains(playerId, StringComparer.Ordinal))
        {
            return RulesErrorCodes.OpeningHandAlreadyKept;
        }

        if (Setup.WaitingBottomPlayerIds.Contains(playerId, StringComparer.Ordinal))
        {
            return RulesErrorCodes.OpeningHandBottomingPending;
        }

        if (Setup.MulliganDeclarations.ContainsKey(playerId))
        {
            return RulesErrorCodes.MulliganAlreadyDeclared;
        }

        if (!Setup.WaitingBottomPlayerIds.IsEmpty)
        {
            return RulesErrorCodes.OpeningHandBottomingPending;
        }

        return string.Equals(SetupDeclarerId(), playerId, StringComparison.Ordinal) ? null : RulesErrorCodes.SetupDeclarationOutOfOrder;
    }

    /// <summary>
    /// Once every player who has not kept has declared, applies this round's mulligans: each
    /// mulliganing player shuffles their hand back, draws a new one, and may owe cards to the bottom.
    /// </summary>
    private GameState ProcessMulliganDeclarations()
    {
        var roundComplete = TurnOrder
            .Where(playerId => !Setup.KeptPlayerIds.Contains(playerId, StringComparer.Ordinal))
            .All(Setup.MulliganDeclarations.ContainsKey);
        if (!Setup.WaitingBottomPlayerIds.IsEmpty || !roundComplete)
        {
            return this;
        }

        var game = this;
        var waiting = ImmutableArray<string>.Empty;
        foreach (var (playerId, declaration) in Setup.MulliganDeclarations)
        {
            if (declaration != MulliganDeclaration.Mulligan)
            {
                continue;
            }

            (game, var bottomCount) = game.ApplyMulligan(playerId);
            if (bottomCount > 0)
            {
                waiting = AppendUnique(waiting, playerId);
            }
        }

        game = game with
        {
            Setup = game.Setup with
            {
                MulliganDeclarations = SortedKeyed.Empty<MulliganDeclaration>(),
                WaitingBottomPlayerIds = waiting,
            },
        };
        return game.CloseMulligansIfComplete();
    }

    private (GameState Game, long BottomCount) ApplyMulligan(string playerId)
    {
        var player = Players[playerId];
        var mulliganCount = CountFor(Setup.MulligansTaken, playerId) + 1;
        var bottomCount = Math.Max(mulliganCount - FreeMulligans, 0);
        var returned = player.Zones.Hand.Concat(player.Zones.Library).Select(static card => MoveToZone(card, Zone.Library));
        var (library, hand) = DrawOpeningHand(ShuffleLibrary(returned, SeededRank.MulliganScope(mulliganCount), playerId), Setup.OpeningHandSize);

        var game = WithPlayer(player with { Zones = player.Zones with { Library = library, Hand = hand } });
        game = game with
        {
            Setup = game.Setup with
            {
                MulligansTaken = game.Setup.MulligansTaken.SetItem(playerId, mulliganCount),
                BottomCounts = game.Setup.BottomCounts.SetItem(playerId, bottomCount),
            },
        };
        game = game.AppendEvent(
            GameEventTypes.MulliganTaken,
            playerId,
            null,
            null,
            RulesValue.Map([("mulligans_taken", mulliganCount), ("bottom_count", bottomCount)]),
            EventCause.Setup(playerId));
        return (game, bottomCount);
    }

    /// <summary>Closes setup when nobody owes cards to the bottom and every player has kept.</summary>
    private GameState CloseMulligansIfComplete() =>
        Setup.WaitingBottomPlayerIds.IsEmpty && TurnOrder.All(playerId => Setup.KeptPlayerIds.Contains(playerId, StringComparer.Ordinal))
            ? this with { Setup = Setup with { Phase = SetupPhase.Complete } }
            : this;

    private static ImmutableArray<string> AppendUnique(ImmutableArray<string> values, string value) =>
        values.Contains(value, StringComparer.Ordinal) ? values : values.Add(value);
}
