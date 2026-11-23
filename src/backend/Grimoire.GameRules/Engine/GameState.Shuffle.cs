using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;

namespace Grimoire.GameRules.Engine;

/// <summary>The seeded <c>sha256-rank-v1</c> library shuffle and opening-hand draws.</summary>
public sealed partial record GameState
{
    /// <summary>
    /// Orders a player's library by ascending shuffle rank under this game's seed and a scope:
    /// <c>setup</c>, <c>mulligan:&lt;n&gt;</c>, or <c>search:&lt;stackItemId&gt;</c>.
    /// </summary>
    internal ImmutableArray<GameObject> ShuffleLibrary(IEnumerable<GameObject> library, string scope, string playerId) =>
        ShuffleLibrary(library, Seed, scope, playerId);

    internal static ImmutableArray<GameObject> ShuffleLibrary(IEnumerable<GameObject> library, string seed, string scope, string playerId) =>
        SeededRank.Shuffle(library, static card => card.Id, seed, scope, playerId);

    /// <summary>Draws up to <paramref name="count"/> cards from the top of a library into a new hand.</summary>
    internal static (ImmutableArray<GameObject> Library, ImmutableArray<GameObject> Hand) DrawOpeningHand(
        ImmutableArray<GameObject> library,
        long count)
    {
        var drawn = (int)Math.Clamp(count, 0, library.Length);
        return ([.. library.Skip(drawn)], [.. library.Take(drawn).Select(static card => MoveToZone(card, Zone.Hand))]);
    }
}
