using System.Collections.Immutable;
using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Snapshots;

namespace Grimoire.Server.Features.Decks.Contracts;

/// <summary>
/// The card capability support contract: capability bundles and per-card support decisions from
/// the rules library's compiled grants, against the process's support manifest. Both members
/// read only that process-lifetime manifest, which is loaded before any work that can call them.
/// </summary>
public interface ICardCapabilitySupport
{
    /// <summary>
    /// The capability bundle of <paramref name="facts"/>, built at <paramref name="builtAt"/>
    /// through <see cref="CapabilityBundle.Compile"/>; its version is the bundle's digest.
    /// </summary>
    /// <exception cref="InvalidOperationException">The support manifest has not been loaded.</exception>
    CapabilityBundle Build(IReadOnlyCollection<CatalogCardFacts> facts, DateTimeOffset builtAt);

    /// <summary>
    /// Each card's support decision through <see cref="CapabilityBundle.Decide"/>, in input order,
    /// for a caller that needs tiers or builds a card set in batches.
    /// </summary>
    /// <exception cref="InvalidOperationException">The support manifest has not been loaded.</exception>
    ImmutableArray<CardSupportDecision> Decide(IReadOnlyCollection<CatalogCardFacts> facts);
}
