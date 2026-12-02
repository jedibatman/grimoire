using System.Collections.Immutable;

namespace Grimoire.GameRules.Engine;

/// <summary>
/// Legal-action composition. Each family lives with its subsystem and sorts its own actions; this
/// file decides which families apply and concatenates them in a fixed order.
/// </summary>
public static partial class RulesEngine
{
    /// <summary>
    /// The actions <paramref name="playerId"/> may take now, in a stable order. Only the player's
    /// own seat viewer gets actions; a finished game, an unknown player, and a player who has lost
    /// get none.
    /// </summary>
    public static ImmutableArray<GameAction> LegalActions(GameState game, string playerId, Viewer viewer)
    {
        ArgumentNullException.ThrowIfNull(game);
        ArgumentNullException.ThrowIfNull(playerId);
        ArgumentNullException.ThrowIfNull(viewer);
        if (!viewer.IsSeatOf(playerId) ||
            game.Status != GameStatus.Waiting ||
            !game.Players.TryGetValue(playerId, out var player) ||
            player.HasLost)
        {
            return [];
        }

        if (game.SetupOpen)
        {
            return SetupActions(game, playerId);
        }

        // A dead commander's zone choice comes before everything else (rule 903.9a).
        if (game.CommanderZoneChoicePending)
        {
            return CommanderZoneActions(game, playerId);
        }

        // Then the legend rule's choice of which permanent to keep (rule 704.5j).
        if (game.LegendRuleChoicePending)
        {
            return LegendRuleActions(game, playerId);
        }

        var combat = CombatDeclarationActions(game, playerId);
        if (!combat.IsEmpty)
        {
            return combat;
        }

        if (game.CombatDeclarationPending || !string.Equals(game.PriorityPlayerId, playerId, StringComparison.Ordinal))
        {
            return [];
        }

        var draw = DrawActions(game, playerId);
        if (!draw.IsEmpty)
        {
            return draw;
        }

        return LandActions(game, playerId)
            .AddRange(ManaAbilityActions(game, playerId))
            .AddRange(ActivatedAbilityActions(game, playerId))
            .AddRange(CommanderCastActions(game, playerId))
            .AddRange(HandCastActions(game, playerId))
            .Add(PassPriorityAction(game, playerId));
    }
}
