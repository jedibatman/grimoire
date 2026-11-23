using Grimoire.GameRules.Canonical;

namespace Grimoire.GameRules.Engine;

/// <summary>The untrusted action boundary.</summary>
public static partial class RulesEngine
{
    /// <summary>
    /// Binds a current legal action for an untrusted caller. The checks run in order: the viewer
    /// must be the actor's seat (<c>unauthorized_viewer</c>); the expected hash must be the current
    /// state hash (<c>stale_game_state</c>); the identifier must name a current legal action
    /// (<c>illegal_action_id</c>); then each caller argument must be an input key the action
    /// declares. An engine-bound key returns <c>engine_bound_action_arg</c>; a duplicate or
    /// undeclared key returns <c>unexpected_action_args</c>. The bound action can be applied with
    /// <see cref="ApplyAction"/> and recorded in a <see cref="Engine.Replay"/>.
    /// </summary>
    public static RulesResult<GameAction> BindLegalAction(
        GameState game,
        string playerId,
        Viewer viewer,
        string actionId,
        string expectedStateHash,
        IEnumerable<KeyValuePair<string, RulesValue>> args) =>
        throw new NotImplementedException();
}
