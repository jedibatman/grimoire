using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Compilation;
using Grimoire.GameRules.Snapshots;
using Grimoire.GameRules.Tests.Compilation;
using Grimoire.GameRules.Tests.Compilation.Seed;

namespace Grimoire.GameRules.Tests.Capabilities;

/// <summary>
/// Compiled grants (design Decisions 9 and 10): <see cref="CapabilityBundle.Decide"/> grants only a
/// current covered or verified card with no catalog blocker and gives every other card one reason
/// in the published precedence, <see cref="CapabilityBundle.Compile"/> records exactly what it
/// decides, and <see cref="CapabilityBundle.VersionOf"/> digests records, unsupported identities,
/// and tiers but not the build time.
/// </summary>
public sealed class CapabilityBundleCompileTests
{
    private static readonly DateTimeOffset BuiltAt = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

    private static readonly Lazy<SupportManifest> CommittedSeedManifest =
        new(static () => SupportManifest.Parse(File.ReadLines(SupportManifestBuilder.SeedManifestPath)).Manifest);

    private static CatalogCardFacts Bear => SupportManifestModelTests.Bear;

    [Fact]
    public void DecideGrantsACurrentCoveredAndACurrentVerifiedCard()
    {
        foreach (var tier in new[] { SupportTiers.Covered, SupportTiers.Verified })
        {
            var decision = CapabilityBundle.Decide(Bear, Manifest(Bear, tier));

            Assert.True(decision.Granted);
            Assert.Null(decision.UnsupportedReason);
            Assert.Null(decision.CatalogBlocker);
            Assert.Equal(SupportStatus.Supported, decision.Capability.SupportStatus);
            Assert.Equal(tier, decision.Assessment.Tier);
            Assert.Equal(CanonicalWriter.BytesOf(OracleCompiler.Compile(Bear).Capability!), CanonicalWriter.BytesOf(decision.Capability));
        }
    }

    [Fact]
    public void DecideRefusesACurrentNotSupportedStaleNotAssessedAndUnavailableCardWithItsReason()
    {
        var notCovered = CapabilityBundle.Decide(Bear, Manifest(Bear, SupportTiers.NotSupported));
        var stale = CapabilityBundle.Decide(Bear with { Power = "3" }, Manifest(Bear, SupportTiers.Covered));
        var notAssessed = CapabilityBundle.Decide(Bear, SupportManifest.FromRows([]));
        var unavailable = CapabilityBundle.Decide(Bear, SupportManifest.Unavailable);

        AssertRefused(notCovered, CapabilityUnsupportedReasons.CapabilityNotCovered, SupportAssessmentState.Current);
        AssertRefused(stale, CapabilityUnsupportedReasons.SupportManifestStale, SupportAssessmentState.Stale);
        AssertRefused(notAssessed, CapabilityUnsupportedReasons.CapabilityNotAssessed, SupportAssessmentState.NotAssessed);
        AssertRefused(unavailable, CapabilityUnsupportedReasons.SupportManifestUnavailable, SupportAssessmentState.Unavailable);
        Assert.Equal(SupportTiers.NotSupported, notCovered.Assessment.Tier);
        Assert.Null(notCovered.CatalogBlocker);
    }

    [Fact]
    public void AMalformedOrMismatchedManifestLeavesEveryUnblockedCardUnavailable()
    {
        var parse = SupportManifest.Parse(["{\"format\":\"rules-support-manifest-v1\"}"]);

        AssertRefused(CapabilityBundle.Decide(Bear, parse.Manifest), CapabilityUnsupportedReasons.SupportManifestUnavailable, SupportAssessmentState.Unavailable);
    }

    [Fact]
    public void TheCatalogBlockerComesFirstWhateverTheManifestSays()
    {
        // A card with a catalog blocker compiles Failed, so no covered row of it can be current; its
        // blocker wins over every assessment: current not_supported, stale covered, not assessed, and unavailable.
        var untyped = Bear with { PayloadTypeLine = null };
        var lair = new CatalogCardFacts
        {
            OracleCardId = "00000000-0000-0000-0000-000000000005",
            Name = "Lair",
            Layout = "normal",
            PayloadName = "Lair",
            PayloadTypeLine = "Basic Land — Lair",
        };

        // Each covered row is a Complete card's under the blocked card's Oracle ID, so it is stale for the blocked card.
        foreach (var (card, blocker, covered) in new[]
                 {
                     (untyped, CapabilityUnsupportedReasons.MissingTypeLine, Bear),
                     (lair, CapabilityUnsupportedReasons.BasicLandManaUnknown, Bear with { OracleCardId = lair.OracleCardId }),
                 })
        {
            SupportManifest[] manifests =
            [
                Manifest(card, SupportTiers.NotSupported),
                Manifest(covered, SupportTiers.Covered),
                SupportManifest.FromRows([]),
                SupportManifest.Unavailable,
            ];
            Assert.Equal(SupportAssessmentState.Current, manifests[0].Assess(card).State);
            Assert.Equal(SupportAssessmentState.Stale, manifests[1].Assess(card).State);
            Assert.All(manifests, manifest =>
            {
                var decision = CapabilityBundle.Decide(card, manifest);
                Assert.False(decision.Granted);
                Assert.Equal(blocker, decision.CatalogBlocker);
                Assert.Equal(blocker, decision.UnsupportedReason);
                Assert.Equal([blocker], decision.Capability.UnsupportedReasons);
            });
        }
    }

    [Fact]
    public void ASupportedCandidateThatFailsTheSchemaIsDowngradedWithItsReason()
    {
        // The compiler rejects such a lowering itself, so the decision is reached through its internal seam.
        var invalid = OracleCompiler.Compile(Bear).Capability! with { Effects = [new DestroyEffect("nonblack_creature")] };
        var row = SupportManifestRows.FromCompilation(Bear, SupportTiers.Covered);
        var assessment = new SupportAssessment(SupportAssessmentState.Current, row, invalid);

        var decision = CapabilityBundle.Decide(CardSnapshotNormalizer.Normalize(Bear), assessment);

        Assert.False(decision.Granted);
        Assert.Equal(CapabilityUnsupportedReasons.InvalidCapabilitySchema, decision.UnsupportedReason);
        Assert.Empty(decision.Capability.Abilities);
        Assert.Empty(decision.Capability.Effects);
    }

    [Fact]
    public void DecideIgnoresLegalities()
    {
        var manifest = Manifest(Bear, SupportTiers.Covered);
        var stored = Bear with { Legalities = SortedKeyed.From([KeyValuePair.Create("commander", "legal"), KeyValuePair.Create("vintage", "banned")]) };
        var empty = Bear with { Legalities = SortedKeyed.Empty<string>() };

        var decisions = new[] { Bear, stored, empty }.Select(card => CapabilityBundle.Decide(card, manifest)).ToImmutableArray();

        Assert.All(decisions, static decision => Assert.True(decision.Granted));
        Assert.Single(decisions.Select(static decision => Convert.ToHexString(CanonicalWriter.BytesOf(decision.Capability))).Distinct(StringComparer.Ordinal));
        Assert.Equal(
            CapabilityBundle.Compile([Bear], manifest, BuiltAt).Version,
            CapabilityBundle.Compile([stored], manifest, BuiltAt).Version);

        var notCovered = Manifest(Bear, SupportTiers.NotSupported);
        Assert.Equal(
            CapabilityBundle.Decide(stored, notCovered).UnsupportedReason,
            CapabilityBundle.Decide(empty, notCovered).UnsupportedReason);
    }

    [Fact]
    public void ABasicLandIsGrantedWithItsOneManaAbility()
    {
        var forest = CatalogSeedReader.CommittedCommanderLegalCards.Single(static card => card.Name == "Forest");

        var decision = CapabilityBundle.Decide(forest, CommittedSeedManifest.Value);

        Assert.True(decision.Granted);
        Assert.Equal(SupportTiers.Verified, decision.Assessment.Tier);
        Assert.Equal(
            CanonicalWriter.BytesOf(new ManaAbility(new ManaAbilityCost(true, null, null), [new ManaProduction("G", 1, null, null)], null, [])),
            CanonicalWriter.BytesOf(Assert.Single(decision.Capability.Abilities)));
        Assert.Empty(decision.Capability.Effects);
    }

    [Fact]
    public void CompileGrantsExactlyTheCardsDecideGrantsOverTheCommittedSeed()
    {
        var manifest = CommittedSeedManifest.Value;
        var cards = CatalogSeedReader.CommittedCommanderLegalCards;

        var bundle = CapabilityBundle.Compile(cards, manifest, BuiltAt);
        var decisions = cards.Select(card => CapabilityBundle.Decide(card, manifest)).ToImmutableArray();

        Assert.Equal(cards.Length, bundle.CardsByOracleId.Count);
        Assert.Equal(
            decisions.Select(static decision => decision.Capability.OracleCardId + " " + Convert.ToHexString(CanonicalWriter.BytesOf(decision.Capability))).Order(StringComparer.Ordinal),
            bundle.CardsByOracleId.Select(static pair => pair.Key + " " + Convert.ToHexString(CanonicalWriter.BytesOf(pair.Value))));
        Assert.Equal(decisions.Where(static decision => !decision.Granted).Select(static decision => decision.Capability.OracleCardId).Order(StringComparer.Ordinal), bundle.UnsupportedCardIds);

        // Every card agrees with the committed manifest, so the grants are its covered and verified cards.
        Assert.DoesNotContain(decisions, static decision => decision.Assessment.State != SupportAssessmentState.Current);
        var header = manifest.Header!;
        Assert.Equal(header.TierCounts[SupportTiers.Covered] + header.TierCounts[SupportTiers.Verified], decisions.Count(static decision => decision.Granted));
        Assert.Equal(
            decisions.Where(static decision => !decision.Granted).Select(static decision => decision.UnsupportedReason).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal),
            ImmutableArray.Create(CapabilityUnsupportedReasons.CapabilityNotCovered));
        Assert.Equal(
            CapabilityBundle.VersionOf(
                bundle.CardsByOracleId,
                bundle.UnsupportedCardIds,
                decisions.Where(static decision => decision.Granted).ToDictionary(static decision => decision.Capability.OracleCardId, static decision => decision.Assessment.Tier!, StringComparer.Ordinal)),
            bundle.Version);
    }

    [Fact]
    public void TheVersionIsAContentDigestUnderItsOwnCallerTag()
    {
        var empty = CapabilityBundle.Compile([], SupportManifest.Unavailable, BuiltAt);

        Assert.Equal(
            "capabilities-" + CanonicalHash.Compute("capability-content", RulesValue.Map([("cards", RulesValue.EmptyMap), ("tiers", RulesValue.EmptyMap), ("unsupported", RulesValue.List())])),
            empty.Version);
        Assert.DoesNotContain("capability-content", CanonicalHash.ReservedTags);
        Assert.Matches("^capabilities-[0-9a-f]{64}$", CapabilityBundle.Compile([Bear], Manifest(Bear, SupportTiers.Covered), BuiltAt).Version);
        Assert.Equal(BuiltAt, empty.BuiltAt);
    }

    [Fact]
    public void ARecordsAnUnsupportedOrATierChangeChangesTheVersionAndTheBuildTimeDoesNot()
    {
        var bigger = Bear with { Power = "3" };
        var covered = CapabilityBundle.Compile([Bear], Manifest(Bear, SupportTiers.Covered), BuiltAt);

        var otherRecords = CapabilityBundle.Compile([bigger], Manifest(bigger, SupportTiers.Covered), BuiltAt);
        var unsupported = CapabilityBundle.Compile([Bear], Manifest(Bear, SupportTiers.NotSupported), BuiltAt);
        var verified = CapabilityBundle.Compile([Bear], Manifest(Bear, SupportTiers.Verified), BuiltAt);
        var later = CapabilityBundle.Compile([Bear], Manifest(Bear, SupportTiers.Covered), BuiltAt.AddDays(1));

        Assert.Equal(4, new[] { covered.Version, otherRecords.Version, unsupported.Version, verified.Version }.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(CanonicalWriter.BytesOf(covered.CardsByOracleId[Bear.OracleCardId]), CanonicalWriter.BytesOf(verified.CardsByOracleId[Bear.OracleCardId]));
        Assert.Equal(covered.Version, later.Version);
        Assert.NotEqual(covered.BuiltAt, later.BuiltAt);
    }

    [Fact]
    public void TheVersionDoesNotDependOnInputOrderOrBatching()
    {
        var other = Bear with { OracleCardId = "00000000-0000-0000-0000-000000000003", Name = "Other Bear" };
        var manifest = SupportManifest.FromRows([SupportManifestRows.FromCompilation(Bear, SupportTiers.Covered), SupportManifestRows.FromCompilation(other, SupportTiers.NotSupported)]);

        var forward = CapabilityBundle.Compile([Bear, other], manifest, BuiltAt);
        var backward = CapabilityBundle.Compile([other, Bear], manifest, BuiltAt);
        var decisions = new[] { other, Bear }.Select(card => CapabilityBundle.Decide(card, manifest)).ToImmutableArray();
        var batched = CapabilityBundle.VersionOf(
            decisions.ToDictionary(static decision => decision.Capability.OracleCardId, static decision => decision.Capability, StringComparer.Ordinal),
            decisions.Where(static decision => !decision.Granted).Select(static decision => decision.Capability.OracleCardId),
            decisions.Where(static decision => decision.Granted).ToDictionary(static decision => decision.Capability.OracleCardId, static decision => decision.Assessment.Tier!, StringComparer.Ordinal));

        Assert.Equal(forward.Version, backward.Version);
        Assert.Equal(forward.Version, batched);
        Assert.Equal([other.OracleCardId], forward.UnsupportedCardIds);
    }

    [Fact]
    public void VersionOfRefusesUnsupportedIdentitiesOrTiersThatDisagreeWithTheCards()
    {
        var bundle = CapabilityBundle.Compile([Bear], Manifest(Bear, SupportTiers.Covered), BuiltAt);
        var tiers = new Dictionary<string, string>(StringComparer.Ordinal) { [Bear.OracleCardId] = SupportTiers.Covered };

        Assert.Equal(bundle.Version, CapabilityBundle.VersionOf(bundle.CardsByOracleId, [], tiers));
        Assert.Throws<ArgumentException>(() => CapabilityBundle.VersionOf(bundle.CardsByOracleId, [Bear.OracleCardId], tiers));
        Assert.Throws<ArgumentException>(() => CapabilityBundle.VersionOf(bundle.CardsByOracleId, [], new Dictionary<string, string>(StringComparer.Ordinal)));
        Assert.Throws<ArgumentException>(() => CapabilityBundle.VersionOf(bundle.CardsByOracleId, [], new Dictionary<string, string>(StringComparer.Ordinal) { [Bear.OracleCardId] = SupportTiers.NotSupported }));
        Assert.Throws<ArgumentException>(() => CapabilityBundle.VersionOf(bundle.CardsByOracleId, [], new Dictionary<string, string>(tiers, StringComparer.Ordinal) { ["elsewhere"] = SupportTiers.Covered }));
    }

    [Fact]
    public void ALaterCardWithTheSameOracleIdReplacesAnEarlierOne()
    {
        var manifest = Manifest(Bear, SupportTiers.Covered);

        var bundle = CapabilityBundle.Compile([Bear with { Power = "3" }, Bear], manifest, BuiltAt);

        Assert.Empty(bundle.UnsupportedCardIds);
        Assert.Equal(CapabilityBundle.Compile([Bear], manifest, BuiltAt).Version, bundle.Version);
    }

    [Fact]
    public void ThePublishedReasonSetsAreReadOnlyOrdinalSets()
    {
        Assert.Same(StringComparer.Ordinal, SupportTierReasons.All.KeyComparer);
        Assert.Same(StringComparer.Ordinal, CompilationReasons.All.KeyComparer);
        Assert.Contains(SupportTierReasons.VerifiedPinMismatch, SupportTierReasons.All);
        Assert.Contains(CompilationReasons.UnmappedSpan, CompilationReasons.All);
        Assert.Subset(
            CapabilityUnsupportedReasons.All.ToHashSet(StringComparer.Ordinal),
            new HashSet<string>(StringComparer.Ordinal)
            {
                CapabilityUnsupportedReasons.CapabilityNotCovered,
                CapabilityUnsupportedReasons.CapabilityNotAssessed,
                CapabilityUnsupportedReasons.SupportManifestStale,
                CapabilityUnsupportedReasons.SupportManifestUnavailable,
            });
    }

    private static SupportManifest Manifest(CatalogCardFacts facts, string tier) => SupportManifest.FromRows([SupportManifestRows.FromCompilation(facts, tier)]);

    private static void AssertRefused(CardSupportDecision decision, string reason, SupportAssessmentState state)
    {
        Assert.False(decision.Granted);
        Assert.Equal(state, decision.Assessment.State);
        Assert.Equal(reason, decision.UnsupportedReason);
        Assert.Equal([reason], decision.Capability.UnsupportedReasons);
        Assert.Equal(SupportStatus.Unsupported, decision.Capability.SupportStatus);
        Assert.Empty(decision.Capability.Abilities);
        Assert.Empty(decision.Capability.Effects);
    }
}
