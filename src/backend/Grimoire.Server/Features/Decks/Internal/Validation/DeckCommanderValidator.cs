using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Snapshots;
using Grimoire.Server.Features.Decks.Contracts;

namespace Grimoire.Server.Features.Decks.Internal.Validation;

/// <summary>
/// Commander validation on explicit inputs: a construction, the card facts of its Oracle cards,
/// an optional banlist snapshot, and the Commander-ready flag. It reads nothing. Each card's
/// snapshot comes from <see cref="CardSnapshotNormalizer"/> and the unsupported-card warnings
/// from one <see cref="CapabilityBundle"/> built per report; the construction checks are the
/// deck's own.
/// </summary>
internal sealed partial class DeckCommanderValidator(TimeProvider timeProvider)
{
    /// <summary>The capability bundle version every report is built with.</summary>
    public const string CapabilityBundleVersion = "initial-capabilities-v1";

    /// <summary>
    /// Validates the construction. Card facts are matched to construction rows by parsing each
    /// fact's Oracle card identifier; facts for cards the construction does not hold are
    /// ignored, and a construction card with no facts counts as missing catalog data.
    /// </summary>
    /// <exception cref="ArgumentException">Two facts records name the same construction card.</exception>
    public DeckCommanderValidationReport Validate(
        DeckConstruction construction,
        IReadOnlyCollection<CatalogCardFacts> cardFacts,
        DeckCommanderBanlistSnapshot? banlistSnapshot,
        bool commanderReady)
    {
        ArgumentNullException.ThrowIfNull(construction);
        ArgumentNullException.ThrowIfNull(cardFacts);

        var cards = Cards(construction, cardFacts);
        var bundle = CapabilityBundle.Build(
            cards.Values.Select(static card => card.Snapshot),
            CapabilityBundleVersion,
            includeInitialCapabilities: true,
            builtAt: timeProvider.GetUtcNow());
        return new Run(construction, cards, banlistSnapshot, commanderReady, bundle).Report();
    }

    /// <summary>The facts and snapshot of each construction card that has facts.</summary>
    private static Dictionary<Guid, DeckCard> Cards(DeckConstruction construction, IReadOnlyCollection<CatalogCardFacts> cardFacts)
    {
        var held = construction.Entries.Select(static entry => entry.OracleCardId)
            .Concat(construction.Commanders.Select(static commander => commander.OracleCardId))
            .ToHashSet();
        var cards = new Dictionary<Guid, DeckCard>();
        foreach (var facts in cardFacts)
        {
            if (facts is null)
            {
                throw new ArgumentException("A card facts record is null.", nameof(cardFacts));
            }

            if (!Guid.TryParse(facts.OracleCardId, out var oracleCardId) || !held.Contains(oracleCardId))
            {
                continue;
            }

            if (!cards.TryAdd(oracleCardId, new DeckCard(facts, CardSnapshotNormalizer.Normalize(facts))))
            {
                throw new ArgumentException($"More than one card facts record names Oracle card {oracleCardId}.", nameof(cardFacts));
            }
        }

        return cards;
    }

    /// <summary>One construction card's raw facts and normalized snapshot.</summary>
    private sealed record DeckCard(CatalogCardFacts Facts, CatalogCardSnapshot Snapshot);
}
