using Grimoire.GameRules.Snapshots;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Decks.Contracts;
using Grimoire.Server.Features.Decks.Internal.Persistence;
using Grimoire.Server.Features.Decks.Internal.Validation;
using Grimoire.Server.Infrastructure.Diagnostics;
using Microsoft.EntityFrameworkCore;

namespace Grimoire.Server.Features.Decks.Internal.Construction;

/// <summary>
/// The one <see cref="IDeckCommanderValidation"/>. The default form reads, at call time, the
/// owner's construction, the card facts of its Oracle cards, the latest completed Commander
/// banlist snapshot, and Commander readiness, then runs <see cref="DeckCommanderValidator"/>;
/// the explicit form runs the validator on the caller's inputs and reads nothing.
/// </summary>
internal sealed class DeckCommanderValidationService(
    IDecksAvailabilityGate gate,
    IDbContextFactory<DecksDbContext> contexts,
    IDeckCommanderBanlistReader banlists,
    ICatalogReadiness readiness,
    ICatalogDeckCards catalogCards,
    DeckCommanderValidator validator) : IDeckCommanderValidation
{
    public const string CommanderFormat = "commander";

    public async Task<DecksResult<DeckCommanderValidationReport?>> ValidateAsync(
        Guid ownerId,
        Guid deckId,
        CancellationToken cancellationToken)
    {
        var availability = await gate.CheckAsync(DiagnosticEvents.DecksContractTransport, cancellationToken);
        if (!availability.IsAvailable)
        {
            return new DecksResult<DeckCommanderValidationReport?>.Unavailable(availability.State);
        }

        var construction = await DeckConstructionReader.LoadAsync(contexts, ownerId, deckId, cancellationToken);
        if (construction is null)
        {
            return new DecksResult<DeckCommanderValidationReport?>.Available(null);
        }

        DeckCommanderBanlistSnapshot? snapshot;
        switch (await banlists.ReadLatestAsync(CommanderFormat, cancellationToken))
        {
            case DecksResult<DeckCommanderBanlistSnapshot?>.Available available:
                snapshot = available.Value;
                break;
            case DecksResult<DeckCommanderBanlistSnapshot?>.Unavailable unavailable:
                return new DecksResult<DeckCommanderValidationReport?>.Unavailable(unavailable.State);
            default:
                throw new InvalidOperationException("Unknown banlist read result.");
        }

        var catalog = await readiness.GetAsync(cancellationToken);
        var commanderReady = catalog.State == CatalogState.Available && catalog.CommanderReady;

        var oracleCardIds = construction.Entries.Select(static entry => entry.OracleCardId)
            .Concat(construction.Commanders.Select(static commander => commander.OracleCardId))
            .Distinct()
            .ToList();
        IReadOnlyCollection<CatalogCardFacts> facts = await catalogCards.GetAsync(oracleCardIds, [], cancellationToken) switch
        {
            DeckCatalogCardsResult.Available available =>
                [.. available.Cards.Values.Select(static card => DeckCatalogCardFactsMapping.ToCatalogCardFacts(card.Facts))],

            // An unreadable catalog leaves every card without facts; the validator reports
            // them as missing catalog data, and readiness already reads not ready.
            _ => []
        };

        return new DecksResult<DeckCommanderValidationReport?>.Available(
            validator.Validate(construction, facts, snapshot, commanderReady));
    }

    public DeckCommanderValidationReport Validate(
        DeckConstruction construction,
        IReadOnlyCollection<CatalogCardFacts> cardFacts,
        DeckCommanderBanlistSnapshot? banlistSnapshot,
        bool commanderReady) =>
        validator.Validate(construction, cardFacts, banlistSnapshot, commanderReady);
}
