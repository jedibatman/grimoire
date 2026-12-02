using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Compilation;
using static Grimoire.GameRules.Capabilities.CapabilityBuilders;

namespace Grimoire.GameRules.Capabilities;

/// <summary>Builds capability bundles from explicit capabilities.</summary>
public sealed partial record CapabilityBundle
{
    /// <summary>The reason a supported capability that fails the schema is downgraded.</summary>
    internal const string InvalidSchema = CapabilityUnsupportedReasons.InvalidCapabilitySchema;

    /// <summary>
    /// Builds a bundle from explicit capabilities. A supported capability that fails the schema is
    /// downgraded to unsupported, so a partial shape never reads as playable. A later capability
    /// for the same card replaces an earlier one. The version comes from <see cref="VersionOf"/>,
    /// with every supported card's tier recorded as <c>covered</c>, since a hand-built capability
    /// carries no tier evidence.
    /// </summary>
    internal static CapabilityBundle FromCapabilities(IEnumerable<CardCapability> capabilities, DateTimeOffset builtAt)
    {
        ArgumentNullException.ThrowIfNull(capabilities);
        var cards = SortedKeyed.Builder<CardCapability>();
        foreach (var capability in capabilities)
        {
            var validated = Validated(capability);
            cards[validated.OracleCardId] = validated;
        }

        var built = cards.ToImmutable();
        var supported = built.Where(static pair => pair.Value.SupportStatus == SupportStatus.Supported).Select(static pair => pair.Key);
        string[] unsupported = [.. built.Where(static pair => pair.Value.SupportStatus != SupportStatus.Supported).Select(static pair => pair.Key)];
        return new CapabilityBundle
        {
            Version = VersionOf(built, unsupported, SortedKeyed.From(supported.Select(static id => KeyValuePair.Create(id, SupportTiers.Covered)))),
            CardsByOracleId = built,
            UnsupportedCardIds = [.. unsupported],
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
}
