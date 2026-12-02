using System.Collections.Immutable;
using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Snapshots;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Decks.Contracts;

namespace Grimoire.Server.Features.Decks.Internal.Validation;

/// <summary>
/// The one <see cref="ICardCapabilitySupport"/>: the rules library's compiled grants against
/// <see cref="ICatalogSupportManifest.Manifest"/>, which throws rather than reads when the
/// manifest has not been loaded.
/// </summary>
internal sealed class CardCapabilitySupport(ICatalogSupportManifest manifest) : ICardCapabilitySupport
{
    public CapabilityBundle Build(IReadOnlyCollection<CatalogCardFacts> facts, DateTimeOffset builtAt)
    {
        ArgumentNullException.ThrowIfNull(facts);
        return CapabilityBundle.Compile(facts, manifest.Manifest, builtAt);
    }

    public ImmutableArray<CardSupportDecision> Decide(IReadOnlyCollection<CatalogCardFacts> facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        var held = manifest.Manifest;
        return [.. facts.Select(card => CapabilityBundle.Decide(card, held))];
    }
}
