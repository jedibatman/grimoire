using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Compilation;
using Grimoire.GameRules.Snapshots;
using static Grimoire.GameRules.Capabilities.CapabilityBuilders;

namespace Grimoire.GameRules.Capabilities;

/// <summary>Builds capability bundles from card facts and a support manifest (design Decisions 9 and 10).</summary>
public sealed partial record CapabilityBundle
{
    /// <summary>The caller tag the capability bundle version hashes under.</summary>
    internal const string ContentTag = "capability-content";

    /// <summary>The prefix of every capability bundle version.</summary>
    internal const string VersionPrefix = "capabilities-";

    /// <summary>
    /// One card's grant decision. It normalizes the card's snapshot, assesses the card against
    /// <paramref name="manifest"/>, and grants it only when the snapshot has no catalog blocker, the
    /// assessment is <c>current</c> with tier <c>covered</c> or <c>verified</c>, and the compiled
    /// capability passes the schema check. Otherwise the card is unsupported with one reason, in this
    /// order of precedence: the catalog blocker, <c>support_manifest_unavailable</c>,
    /// <c>capability_not_assessed</c>, <c>support_manifest_stale</c>, <c>capability_not_covered</c>,
    /// <c>invalid_capability_schema</c>. Legalities are never read.
    /// </summary>
    public static CardSupportDecision Decide(CatalogCardFacts facts, SupportManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(facts);
        ArgumentNullException.ThrowIfNull(manifest);
        var played = facts with { Legalities = null };
        return Decide(CardSnapshotNormalizer.Normalize(played), manifest.Assess(played));
    }

    /// <summary>The decision for a normalized snapshot and its assessment; the one place the precedence lives.</summary>
    internal static CardSupportDecision Decide(CatalogCardSnapshot snapshot, SupportAssessment assessment)
    {
        var blocker = OrEmpty(snapshot.UnsupportedReasons).FirstOrDefault(static reason =>
            reason is CapabilityUnsupportedReasons.MissingTypeLine or CapabilityUnsupportedReasons.BasicLandManaUnknown);
        var reason = blocker ?? assessment.State switch
        {
            SupportAssessmentState.Unavailable => CapabilityUnsupportedReasons.SupportManifestUnavailable,
            SupportAssessmentState.NotAssessed => CapabilityUnsupportedReasons.CapabilityNotAssessed,
            SupportAssessmentState.Stale => CapabilityUnsupportedReasons.SupportManifestStale,
            _ when assessment.Tier is SupportTiers.Covered or SupportTiers.Verified && assessment.Capability is not null => null,
            _ => CapabilityUnsupportedReasons.CapabilityNotCovered,
        };

        if (reason is null)
        {
            var capability = assessment.Capability!;
            if (CapabilitySchema.Validate(capability).IsEmpty)
            {
                return new CardSupportDecision(assessment, null, capability);
            }

            reason = InvalidSchema;
        }

        return new CardSupportDecision(assessment, blocker, Unsupported(snapshot, [reason]));
    }

    /// <summary>
    /// Builds a bundle from card facts and a support manifest. It calls <see cref="Decide"/> for each
    /// card and records exactly the capability it decides, a later card replacing an earlier one with
    /// the same Oracle ID, then computes the version through <see cref="VersionOf"/>. The build time is
    /// recorded, normalized to UTC, and stays out of the version.
    /// </summary>
    public static CapabilityBundle Compile(IEnumerable<CatalogCardFacts> facts, SupportManifest manifest, DateTimeOffset builtAt)
    {
        ArgumentNullException.ThrowIfNull(facts);
        ArgumentNullException.ThrowIfNull(manifest);
        var cards = SortedKeyed.Builder<CardCapability>();
        var tiers = SortedKeyed.Builder<string>();
        foreach (var card in facts)
        {
            var decision = Decide(card, manifest);
            var id = decision.Capability.OracleCardId;
            cards[id] = decision.Capability;
            if (decision.Granted)
            {
                tiers[id] = decision.Assessment.Tier!;
            }
            else
            {
                tiers.Remove(id);
            }
        }

        var built = cards.ToImmutable();
        ImmutableArray<string> unsupported = [.. built.Where(static pair => pair.Value.SupportStatus != SupportStatus.Supported).Select(static pair => pair.Key)];
        return new CapabilityBundle
        {
            Version = VersionOf(built, unsupported, tiers.ToImmutable()),
            CardsByOracleId = built,
            UnsupportedCardIds = unsupported,
            BuiltAt = builtAt,
        };
    }

    /// <summary>
    /// The capability bundle version (design Decision 10): <c>capabilities-</c> followed by the
    /// canonical hash, under the caller tag <c>capability-content</c>, of a map holding the
    /// capabilities by Oracle ID (<c>cards</c>), the unsupported Oracle IDs (<c>unsupported</c>), and
    /// each supported card's tier, <c>covered</c> or <c>verified</c> (<c>tiers</c>). Input order does
    /// not matter, so a caller that decides cards in batches can compute one version over them all.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// <paramref name="unsupported"/> is not exactly the cards that are not supported, or
    /// <paramref name="tiers"/> does not give exactly the supported cards a tier of <c>covered</c> or <c>verified</c>.
    /// </exception>
    public static string VersionOf(
        IReadOnlyDictionary<string, CardCapability> cards,
        IEnumerable<string> unsupported,
        IReadOnlyDictionary<string, string> tiers)
    {
        ArgumentNullException.ThrowIfNull(cards);
        ArgumentNullException.ThrowIfNull(unsupported);
        ArgumentNullException.ThrowIfNull(tiers);
        var sortedCards = SortedKeyed.From(cards);
        var sortedUnsupported = SortedKeyed.SetFrom(unsupported);
        var sortedTiers = SortedKeyed.From(tiers);
        var notSupported = SortedKeyed.SetFrom(sortedCards.Where(static pair => pair.Value.SupportStatus != SupportStatus.Supported).Select(static pair => pair.Key));
        if (!sortedUnsupported.SetEquals(notSupported))
        {
            throw new ArgumentException("The unsupported identities must be exactly the cards that are not supported.", nameof(unsupported));
        }

        if (sortedTiers.Count != sortedCards.Count - notSupported.Count ||
            sortedTiers.Any(pair => notSupported.Contains(pair.Key) || !sortedCards.ContainsKey(pair.Key) || pair.Value is not (SupportTiers.Covered or SupportTiers.Verified)))
        {
            throw new ArgumentException("Every supported card, and only those, needs the tier covered or verified.", nameof(tiers));
        }

        return VersionPrefix + CanonicalHash.OfRecord(ContentTag, new CapabilityContent(sortedCards, [.. sortedUnsupported], sortedTiers));
    }

    /// <summary>What the capability bundle version hashes: a map whose fields are written in ordinal key order.</summary>
    private sealed record CapabilityContent(
        ImmutableSortedDictionary<string, CardCapability> Cards,
        ImmutableArray<string> Unsupported,
        ImmutableSortedDictionary<string, string> Tiers) : ICanonicalRecord
    {
        void ICanonicalRecord.WriteCanonical(CanonicalWriter writer) => writer.BeginObject()
            .FieldMap("cards", Cards, static (inner, capability) => inner.WriteRecord(capability))
            .Field("tiers", Tiers)
            .Field("unsupported", Unsupported)
            .EndObject();
    }
}
