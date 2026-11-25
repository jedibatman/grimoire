using System.Collections.Immutable;

namespace Grimoire.Server.Features.Playtesting.Internal.Readiness;

/// <summary>
/// The table request checks that need no deck read, in order after the route's deck: a
/// malformed opponent identifier (treated as not found), a count other than three, a
/// duplicate, and the route's deck as an opponent. The two checks that read decks, an
/// unavailable opponent and a non-Commander deck, follow in <see cref="PlaytestReadiness"/>.
/// </summary>
internal static class PlaytestRequestChecks
{
    /// <summary>The number of opponents a table seats.</summary>
    public const int OpponentCount = 3;

    /// <summary>The length of a hyphenated identifier; parsing alone would accept surrounding whitespace.</summary>
    private const int HyphenatedLength = 36;

    /// <summary>The sentence shown for each refusal.</summary>
    public static string MessageOf(string reason) => reason switch
    {
        PlaytestRequestRejections.MalformedOpponent => "One selected deck is no longer available.",
        PlaytestRequestRejections.OpponentCount => "Choose exactly three opponent decks.",
        PlaytestRequestRejections.DuplicateOpponent => "Choose three different opponent decks.",
        PlaytestRequestRejections.HumanAsOpponent => "The active deck cannot also be an opponent.",
        PlaytestRequestRejections.OpponentUnavailable => "One selected opponent deck is no longer available.",
        PlaytestRequestRejections.OpponentNotCommander => "Every selected deck must use the Commander format.",
        _ => throw new ArgumentOutOfRangeException(nameof(reason), reason, null),
    };

    /// <summary>The refusal for <paramref name="reason"/>, with its sentence.</summary>
    public static PlaytestPreparation.RequestInvalid Reject(string reason) => new(reason, MessageOf(reason));

    /// <summary>
    /// The first failing check of the four, or null with <paramref name="opponents"/> holding the
    /// parsed opponents in request order. Only the 36-character hyphenated form parses, case-insensitive;
    /// braces, the 32-digit form, and surrounding whitespace are malformed.
    /// </summary>
    public static PlaytestPreparation.RequestInvalid? Check(
        Guid humanDeckId,
        ImmutableArray<string> opponentDeckIds,
        out ImmutableArray<Guid> opponents)
    {
        opponents = [];
        var sent = opponentDeckIds.IsDefault ? [] : opponentDeckIds;
        var parsed = ImmutableArray.CreateBuilder<Guid>(sent.Length);
        foreach (var text in sent)
        {
            if (text is not { Length: HyphenatedLength } || !Guid.TryParseExact(text, "D", out var id))
            {
                return Reject(PlaytestRequestRejections.MalformedOpponent);
            }

            parsed.Add(id);
        }

        if (parsed.Count != OpponentCount)
        {
            return Reject(PlaytestRequestRejections.OpponentCount);
        }

        if (parsed.Distinct().Count() != parsed.Count)
        {
            return Reject(PlaytestRequestRejections.DuplicateOpponent);
        }

        if (parsed.Contains(humanDeckId))
        {
            return Reject(PlaytestRequestRejections.HumanAsOpponent);
        }

        opponents = parsed.MoveToImmutable();
        return null;
    }
}
