using System.Globalization;
using Grimoire.GameRules.Engine;
using Grimoire.GameRules.Tests.Support;

namespace Grimoire.GameRules.Tests.Properties.Determinism;

/// <summary>
/// At every state of 32 seeded walks, the untrusted boundary rejects a forged action identifier, the
/// previous state's hash, and every viewer other than the actor's seat, checking the viewer first,
/// then the hash, then the identifier (design Decision 6).
/// </summary>
public sealed class BoundaryRejectionTests
{
    public static TheoryData<int> Seeds => DeterminismWalks.Seeds;

    [Theory]
    [MemberData(nameof(Seeds))]
    public void EveryStepChangesTheStateHash(int seed)
    {
        var states = DeterminismWalks.Trace(seed).States;

        for (var index = 1; index < states.Length; index++)
        {
            Assert.NotEqual(states[index - 1].StateHash, states[index].StateHash);
        }
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void ForgedIdentifiersStaleHashesAndOtherViewersAreRejected(int seed)
    {
        var trace = DeterminismWalks.Trace(seed);
        for (var index = 0; index < trace.States.Length; index++)
        {
            var game = trace.States[index];
            if (SeededWalker.ActingSeat(game) is not var (playerId, actions))
            {
                continue;
            }

            // The action the walker takes here; before the last state, the logged step applied it.
            var action = trace.Walker.ChooseAction(index, actions);
            var args = trace.Walker.ChooseInputs(index, action);
            var at = string.Create(CultureInfo.InvariantCulture, $"seed {seed} state {index} {playerId} {action.Id}");
            if (index < trace.Walk.Log.Length)
            {
                Assert.Equal(trace.Walk.Log[index].ActionId, action.Id);
            }

            foreach (var forgedId in new[] { action.Id + ":forged", "forged_action" })
            {
                AssertRejected(RulesErrorCodes.IllegalActionId, at, RulesEngine.ApplyLegalAction(game, playerId, Viewer.Seat(playerId), forgedId, game.StateHash, args));
            }

            if (index > 0)
            {
                var previous = trace.States[index - 1].StateHash;
                AssertRejected(RulesErrorCodes.StaleGameState, at, RulesEngine.ApplyLegalAction(game, playerId, Viewer.Seat(playerId), action.Id, previous, args));
                AssertRejected(RulesErrorCodes.StaleGameState, at, RulesEngine.ApplyLegalAction(game, playerId, Viewer.Seat(playerId), "forged_action", previous, args));
            }

            var otherViewers = game.TurnOrder
                .Where(other => !string.Equals(other, playerId, StringComparison.Ordinal))
                .Select(Viewer.Seat)
                .Append(Viewer.Public)
                .Append(Viewer.Omniscient);
            foreach (var viewer in otherViewers)
            {
                AssertRejected(RulesErrorCodes.UnauthorizedViewer, at, RulesEngine.ApplyLegalAction(game, playerId, viewer, action.Id, game.StateHash, args));
                AssertRejected(RulesErrorCodes.UnauthorizedViewer, at, RulesEngine.ApplyLegalAction(game, playerId, viewer, "forged_action", "stale", args));
            }
        }
    }

    private static void AssertRejected(string code, string at, RulesResult<GameState> result)
    {
        Assert.False(result.IsSuccess, at);
        Assert.True(code == result.Error.Code, $"{at}: expected {code}, got {result.Error.Code}");
        Assert.Contains(result.Error.Code, RulesErrorCodes.All);
    }
}
