using System.Collections.Immutable;
using Grimoire.GameRules.Engine;
using Grimoire.GameRules.Snapshots;
using static Grimoire.GameRules.Capabilities.Providers.ProviderSupport;

namespace Grimoire.GameRules.Capabilities.Providers;

/// <summary>
/// Asks every provider, in a fixed order, for a snapshot's capability. It never picks a winner: two
/// claims make the card unsupported until the overlap is resolved by hand.
/// </summary>
internal static class CapabilityRegistry
{
    public const string ProviderConflict = CapabilityUnsupportedReasons.CapabilityProviderConflict;
    public const string IdentityMismatch = CapabilityUnsupportedReasons.CapabilityProviderIdentityMismatch;

    /// <summary>The providers in declared order.</summary>
    public static ImmutableArray<ICapabilityProvider> DefaultProviders { get; } =
    [
        new InitialCapabilities(),
        new SelectedManaSources(),
        new BasicLandSearchers(),
        new FetchLands(),
        new ForestSearchSpells(),
        new CardDraw(),
        new ChainReaction(),
        new CostReducers(),
        new UntapEffects(),
        new Sweepers(),
        new TargetedRemoval(),
        new SimpleAuras(),
        new EnterDrawTriggers(),
        new OrdinaryPermanents(),
        new CombatKeywords(),
    ];

    /// <summary>
    /// Null when no provider claims the snapshot, the claim when exactly one does, and an unsupported
    /// conflict capability when several do.
    /// </summary>
    public static CardCapability? ForSnapshot(CatalogCardSnapshot snapshot, ImmutableArray<ICapabilityProvider> providers)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var claims = providers
            .Select(provider => provider.ForSnapshot(snapshot))
            .OfType<CardCapability>()
            .Select(capability => WithIdentity(capability, snapshot))
            .ToImmutableArray();
        return claims switch
        {
            [] => null,
            [var only] => only,
            _ => Unsupported(snapshot, Distinct(claims.SelectMany(static claim => OrEmpty(claim.UnsupportedReasons)).Append(ProviderConflict))),
        };
    }

    private static CardCapability WithIdentity(CardCapability capability, CatalogCardSnapshot snapshot)
    {
        if (capability.OracleCardId != snapshot.OracleCardId || capability.Name != snapshot.Name)
        {
            return Unsupported(snapshot, [IdentityMismatch]);
        }

        return OrEmpty(capability.Subtypes).IsEmpty ? capability with { Subtypes = OrEmpty(snapshot.Subtypes) } : capability;
    }
}

/// <summary>Hand-authored capabilities for the first simulation cards, recognized by exact name only.</summary>
internal sealed class InitialCapabilities : ICapabilityProvider
{
    public CardCapability? ForSnapshot(CatalogCardSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (!StructurallyAuthored(snapshot))
        {
            return null;
        }

        return snapshot.Name switch
        {
            "Sol Ring" => Supported(snapshot, [TapFor(Mana("C", 2))], []),
            "Arcane Signet" => Supported(snapshot, [TapFor(Mana("commander_identity_choice"))], []),
            "Grizzly Bears" => Supported(snapshot, [], [new CreatureCharacteristicsEffect(snapshot.Power ?? "", snapshot.Toughness ?? "")]),
            "Divination" => Supported(snapshot, [], [new DrawCardsEffect(2, false, "controller", null)]),
            "Lightning Bolt" => Supported(snapshot, [], [new DamageEffect(3, "any_target", null)]),
            "Murder" => Supported(snapshot, [], [new DestroyEffect("creature")]),
            "Counterspell" => Supported(snapshot, [], [new CounterSpellEffect("spell")]),
            _ => null,
        };
    }
}
