using Grimoire.Server.Features.Decks.Contracts;
using Grimoire.Server.Features.Playtesting.Internal.Adapter;

namespace Grimoire.Server.Features.Playtesting.Internal.Readiness;

/// <summary>
/// The pre-action freshness check (check 6): reloads the four constructions through the
/// owner-scoped Decks reader, one read per deck in seat order, and recomputes each deck
/// fingerprint. A deck that is gone, is no longer a Commander deck, or has another fingerprint
/// is stale. It reads no catalog data: the names that order a deck's rows come from the table
/// itself, so an unchanged deck gives its start fingerprint, and any changed row changes the
/// fingerprint whatever its name. It logs nothing.
/// </summary>
internal sealed class PlaytestDeckFreshness(IDeckConstructionReader decks, IPlaytestAdapter adapter) : IPlaytestDeckFreshness
{
    public async Task<PlaytestFreshness> CheckAsync(Guid ownerId, PlaytestTable table, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(table);
        var names = PlaytestDeckMapping.SeatCardNames(table);
        string? NameOf(Guid id) => names.TryGetValue(PlaytestDeckMapping.Text(id), out var name) ? name : null;

        var stale = new List<Guid>();
        foreach (var assignment in table.Assignments)
        {
            switch (await decks.ReadAsync(ownerId, assignment.DeckId, cancellationToken))
            {
                case DecksResult<DeckConstruction?>.Unavailable unavailable:
                    return new PlaytestFreshness.DecksUnavailable(unavailable.State);
                case DecksResult<DeckConstruction?>.Available { Value: { } construction }
                    when PlaytestDeckMapping.IsCommander(construction) &&
                        table.DeckFingerprints.TryGetValue(assignment.DeckId, out var started) &&
                        string.Equals(adapter.DeckFingerprint(PlaytestDeckMapping.ToDeck(construction, NameOf)), started, StringComparison.Ordinal):
                    break;
                case DecksResult<DeckConstruction?>.Available:
                    stale.Add(assignment.DeckId);
                    break;
                default:
                    throw new InvalidOperationException("Unknown deck read result.");
            }
        }

        return stale.Count == 0
            ? new PlaytestFreshness.Fresh()
            : new PlaytestFreshness.Stale([.. stale.Distinct().OrderBy(PlaytestDeckMapping.Text, StringComparer.Ordinal)]);
    }
}
