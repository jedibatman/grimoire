using System.Collections.Immutable;
using Grimoire.GameRules.Snapshots;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Decks.Contracts;
using Grimoire.Server.Features.Playtesting.Internal.Persistence;

namespace Grimoire.Server.Features.Playtesting.Internal.Readiness;

/// <summary>
/// Setup and table preparation through the published Decks and Catalog contracts and the
/// ruleset reader. It logs nothing: the caller knows the route and reports the outcome
/// through <see cref="PlaytestReadinessDiagnostics"/>.
/// </summary>
/// <remarks>
/// <para>
/// A preparation checks and loads in this order, stopping at the first failure: the latest
/// completed ruleset (an absent or incompatible <c>rules</c> shape answers only unavailable,
/// with no report); the route's deck (missing or foreign is not found); the opponent checks
/// that need no read (malformed, count, duplicate, the route's deck as an opponent); each
/// opponent in request order (missing or foreign is unavailable); the Commander format of the
/// route's deck and then each opponent; the latest completed Commander banlist with its
/// entries; the catalog's Commander readiness; and the card facts of the four decks.
/// </para>
/// <para>
/// Each input is loaded once: one ruleset read, one construction read per deck, one banlist
/// read, one readiness read, and one card-facts read over every Oracle card of the four
/// decks. The report and the table are both built from those values.
/// </para>
/// </remarks>
internal sealed class PlaytestReadiness(
    IDeckConstructionReader decks,
    IDeckCommanderBanlistReader banlists,
    ICatalogDeckCards catalogCards,
    ICatalogReadiness catalogReadiness,
    IPlaytestRulesetReader rulesets,
    IPlaytestingAvailabilityProbe availability,
    PlaytestReadinessEvaluator evaluator) : IPlaytestReadiness
{
    public async Task<PlaytestSetupRead> ReadSetupAsync(Guid ownerId, Guid deckId, CancellationToken cancellationToken)
    {
        var states = await availability.ProbeAsync(cancellationToken);
        if (!states.RulesAvailable)
        {
            return new PlaytestSetupRead.RulesUnavailable(states.Rules);
        }

        DeckConstruction deck;
        switch (await decks.ReadAsync(ownerId, deckId, cancellationToken))
        {
            case DecksResult<DeckConstruction?>.Unavailable unavailable:
                return new PlaytestSetupRead.DecksUnavailable(unavailable.State);
            case DecksResult<DeckConstruction?>.Available { Value: null }:
                return new PlaytestSetupRead.DeckNotFound();
            case DecksResult<DeckConstruction?>.Available { Value: { } found }:
                deck = found;
                break;
            default:
                throw new InvalidOperationException("Unknown deck read result.");
        }

        switch (await decks.ListCommanderDecksAsync(ownerId, cancellationToken))
        {
            case DecksResult<IReadOnlyList<DeckSummary>>.Unavailable unavailable:
                return new PlaytestSetupRead.DecksUnavailable(unavailable.State);
            case DecksResult<IReadOnlyList<DeckSummary>>.Available available:
                return new PlaytestSetupRead.Available(new PlaytestSetup(
                    new DeckSummary(deck.Id, deck.Name, deck.Format, deck.InsertedAt, deck.UpdatedAt),
                    PlaytestDeckMapping.IsCommander(deck),
                    [.. available.Value.Where(summary => summary.Id != deck.Id)]));
            default:
                throw new InvalidOperationException("Unknown deck list result.");
        }
    }

    public async Task<PlaytestPreparation> PrepareAsync(
        Guid ownerId,
        PlaytestTableRequest request,
        string seed,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(seed);

        RulesetManifest? ruleset;
        switch (await rulesets.ReadLatestCompletedAsync(cancellationToken))
        {
            case PlaytestRulesetRead.Unavailable unavailable:
                return new PlaytestPreparation.RulesUnavailable(unavailable.State);
            case PlaytestRulesetRead.Available available:
                ruleset = available.Latest;
                break;
            default:
                throw new InvalidOperationException("Unknown ruleset read result.");
        }

        DeckConstruction human;
        switch (await decks.ReadAsync(ownerId, request.HumanDeckId, cancellationToken))
        {
            case DecksResult<DeckConstruction?>.Unavailable unavailable:
                return new PlaytestPreparation.DecksUnavailable(unavailable.State);
            case DecksResult<DeckConstruction?>.Available { Value: null }:
                return new PlaytestPreparation.DeckNotFound();
            case DecksResult<DeckConstruction?>.Available { Value: { } found }:
                human = found;
                break;
            default:
                throw new InvalidOperationException("Unknown deck read result.");
        }

        if (PlaytestRequestChecks.Check(human.Id, request.OpponentDeckIds, out var opponentIds) is { } refused)
        {
            return refused;
        }

        var opponents = ImmutableArray.CreateBuilder<DeckConstruction>(opponentIds.Length);
        foreach (var opponentId in opponentIds)
        {
            switch (await decks.ReadAsync(ownerId, opponentId, cancellationToken))
            {
                case DecksResult<DeckConstruction?>.Unavailable unavailable:
                    return new PlaytestPreparation.DecksUnavailable(unavailable.State);
                case DecksResult<DeckConstruction?>.Available { Value: null }:
                    return PlaytestRequestChecks.Reject(PlaytestRequestRejections.OpponentUnavailable);
                case DecksResult<DeckConstruction?>.Available { Value: { } found }:
                    opponents.Add(found);
                    break;
                default:
                    throw new InvalidOperationException("Unknown deck read result.");
            }
        }

        if (!PlaytestDeckMapping.IsCommander(human) || !opponents.All(PlaytestDeckMapping.IsCommander))
        {
            return PlaytestRequestChecks.Reject(PlaytestRequestRejections.OpponentNotCommander);
        }

        DeckCommanderBanlistSnapshot? banlist;
        switch (await banlists.ReadLatestAsync(PlaytestDeckMapping.CommanderFormat, cancellationToken))
        {
            case DecksResult<DeckCommanderBanlistSnapshot?>.Unavailable unavailable:
                return new PlaytestPreparation.DecksUnavailable(unavailable.State);
            case DecksResult<DeckCommanderBanlistSnapshot?>.Available available:
                banlist = available.Value;
                break;
            default:
                throw new InvalidOperationException("Unknown banlist read result.");
        }

        // An absent or incompatible catalog cannot be read; a catalog that is merely not
        // Commander-ready still serves facts and becomes a table blocker.
        var readiness = await catalogReadiness.GetAsync(cancellationToken);
        if (readiness.State is CatalogState.Absent or CatalogState.Incompatible)
        {
            return new PlaytestPreparation.CatalogUnavailable(readiness.State);
        }

        var commanderReady = readiness.State == CatalogState.Available && readiness.CommanderReady;
        ImmutableArray<DeckConstruction> all = [human, .. opponents];
        IReadOnlyDictionary<Guid, DeckCatalogCardFacts> cardFacts;
        switch (await catalogCards.GetAsync([.. all.SelectMany(PlaytestDeckMapping.OracleCardIds).Distinct()], [], cancellationToken))
        {
            case DeckCatalogCardsResult.Unavailable unavailable:
                return new PlaytestPreparation.CatalogUnavailable(unavailable.State);
            case DeckCatalogCardsResult.Available available:
                cardFacts = available.Cards.ToDictionary(static pair => pair.Key, static pair => pair.Value.Facts);
                break;
            default:
                throw new InvalidOperationException("Unknown card facts result.");
        }

        return evaluator.Evaluate(new PlaytestReadinessInputs(
            human,
            opponents.MoveToImmutable(),
            cardFacts,
            ruleset,
            banlist,
            commanderReady,
            seed));
    }
}
