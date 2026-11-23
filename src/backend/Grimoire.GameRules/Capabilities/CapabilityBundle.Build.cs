using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Capabilities.Providers;
using Grimoire.GameRules.Snapshots;
using static Grimoire.GameRules.Capabilities.Providers.ProviderSupport;

namespace Grimoire.GameRules.Capabilities;

/// <summary>Builds capability bundles from normalized catalog snapshots.</summary>
public sealed partial record CapabilityBundle
{
    /// <summary>The reason a supported capability that fails the schema is downgraded.</summary>
    internal const string InvalidSchema = CapabilityUnsupportedReasons.InvalidCapabilitySchema;

    /// <summary>
    /// Builds a bundle from normalized snapshots. Basic lands with known colors are supported
    /// directly; other cards come from the capability providers when
    /// <paramref name="includeInitialCapabilities"/> is set, and stay unsupported otherwise.
    /// </summary>
    public static CapabilityBundle Build(
        IEnumerable<CatalogCardSnapshot> snapshots,
        string bundleVersion,
        bool includeInitialCapabilities,
        DateTimeOffset builtAt) =>
        Build(snapshots, bundleVersion, includeInitialCapabilities, builtAt, CapabilityRegistry.DefaultProviders);

    /// <summary>Builds a bundle with an explicit provider list.</summary>
    internal static CapabilityBundle Build(
        IEnumerable<CatalogCardSnapshot> snapshots,
        string bundleVersion,
        bool includeInitialCapabilities,
        DateTimeOffset builtAt,
        ImmutableArray<ICapabilityProvider> providers)
    {
        ArgumentNullException.ThrowIfNull(snapshots);
        var capabilities = snapshots.Select(snapshot => FromSnapshot(snapshot, includeInitialCapabilities, providers));
        return FromCapabilities(capabilities, bundleVersion, builtAt);
    }

    /// <summary>
    /// Builds a bundle from explicit capabilities. A supported capability that fails the schema is
    /// downgraded to unsupported, so a partial shape never reads as playable. A later capability
    /// for the same card replaces an earlier one.
    /// </summary>
    internal static CapabilityBundle FromCapabilities(IEnumerable<CardCapability> capabilities, string bundleVersion, DateTimeOffset builtAt)
    {
        ArgumentNullException.ThrowIfNull(capabilities);
        ArgumentNullException.ThrowIfNull(bundleVersion);
        var cards = SortedKeyed.Builder<CardCapability>();
        foreach (var capability in capabilities)
        {
            var validated = Validated(capability);
            cards[validated.OracleCardId] = validated;
        }

        return new CapabilityBundle
        {
            Version = bundleVersion,
            CardsByOracleId = cards.ToImmutable(),
            UnsupportedCardIds = [.. cards.Where(static pair => pair.Value.SupportStatus != SupportStatus.Supported).Select(static pair => pair.Key)],
            BuiltAt = builtAt,
        };
    }

    private static CardCapability Validated(CardCapability capability)
    {
        ArgumentNullException.ThrowIfNull(capability);
        if (CapabilitySchema.Validate(capability).IsEmpty)
        {
            return capability;
        }

        return capability with
        {
            SupportStatus = SupportStatus.Unsupported,
            Abilities = [],
            Effects = [],
            UnsupportedReasons = Distinct(OrEmpty(capability.UnsupportedReasons).Append(InvalidSchema)),
        };
    }

    private static CardCapability FromSnapshot(
        CatalogCardSnapshot snapshot,
        bool includeInitialCapabilities,
        ImmutableArray<ICapabilityProvider> providers)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot is { IsBasicLand: true, SupportStatus: SupportStatus.Supported } && !OrEmpty(snapshot.ProducedManaColors).IsEmpty)
        {
            return Supported(snapshot, [TapFor([.. snapshot.ProducedManaColors.Select(static color => Mana(color))])], []);
        }

        var authored = includeInitialCapabilities ? CapabilityRegistry.ForSnapshot(snapshot, providers) : null;
        return authored ?? Unsupported(snapshot, Distinct(OrEmpty(snapshot.UnsupportedReasons).Append(NotAuthored)));
    }
}
