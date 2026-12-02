using Grimoire.GameRules.Capabilities;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.DeckSupport;

namespace Grimoire.Server.Features.Catalog.Internal.RulesSupport;

/// <summary>The outcome of one card's rules support read.</summary>
internal abstract record CardRulesSupportResult
{
    private CardRulesSupportResult()
    {
    }

    /// <summary>The card and the catalog data date of the transaction that read it.</summary>
    public sealed record Found(CardRulesSupport Support, DateTimeOffset? CatalogDataAsOf) : CardRulesSupportResult;

    /// <summary>No MTG Oracle card has the identifier.</summary>
    public sealed record NotFound : CardRulesSupportResult;

    /// <summary>The catalog cannot be read, in <paramref name="State"/> for <paramref name="Reason"/>.</summary>
    public sealed record CatalogUnavailable(CatalogState State, string Reason) : CardRulesSupportResult;

    /// <summary>The support manifest is not available, for <paramref name="Reason"/>.</summary>
    public sealed record SupportUnavailable(string Reason) : CardRulesSupportResult;
}

/// <summary>
/// The per-card rules support read (design Decision 2): the manifest's availability, then the
/// card's facts through the same query the deck validator and playtests read, then the bundle's
/// own decision. It never waits for the format snapshot. The route checks catalog readiness and
/// its parameters before calling it.
/// </summary>
internal sealed class CardRulesSupportReader(ICatalogSupportManifest manifest, IRulesSupportCardReads cards)
{
    public async Task<CardRulesSupportResult> ReadAsync(Guid oracleCardId, CancellationToken cancellationToken)
    {
        await manifest.EnsureLoadedAsync(cancellationToken);
        if (RulesSupportUnavailableReasons.ForManifest(manifest.Availability) is { } reason)
        {
            return new CardRulesSupportResult.SupportUnavailable(reason);
        }

        var read = await cards.GetRulesSupportCardAsync(oracleCardId, cancellationToken);
        switch (read)
        {
            case CatalogRulesSupportCard.Unavailable unavailable:
                return new CardRulesSupportResult.CatalogUnavailable(unavailable.State, unavailable.Reason);
            case CatalogRulesSupportCard.NotFound:
                return new CardRulesSupportResult.NotFound();
        }

        var found = (CatalogRulesSupportCard.Found)read;
        var facts = RulesSupportFacts.From(found.Facts);
        var decision = CapabilityBundle.Decide(facts, manifest.Manifest);
        return new CardRulesSupportResult.Found(
            CardRulesSupport.From(facts, decision, found.StoredCommanderLegality, CapabilityTaxonomy.Embedded),
            found.CatalogDataAsOf);
    }
}
