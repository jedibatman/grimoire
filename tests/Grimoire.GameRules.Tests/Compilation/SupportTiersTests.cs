using Grimoire.GameRules.Compilation;
using Grimoire.GameRules.Snapshots;

namespace Grimoire.GameRules.Tests.Compilation;

/// <summary>Support tiers from a compiled card, its untested templates, and its scenario result.</summary>
public sealed class SupportTiersTests
{
    private static CompiledCard Visionary => OracleCompiler.Compile(new CatalogCardFacts
    {
        OracleCardId = "tier-visionary",
        Name = "Tier Visionary",
        Layout = "normal",
        PayloadTypeLine = "Creature — Elf",
        PayloadManaCost = "{1}{G}",
        OracleText = "When this creature enters, draw a card.",
        Power = "1",
        Toughness = "1",
    });

    [Fact]
    public void ACompleteCardWithTestedTemplatesAndAPassingScenarioIsCovered()
    {
        Assert.Equal(CompilationOutcome.Complete, Visionary.Outcome);
        Assert.Equal(Shape(SupportTiers.Covered), Shape(SupportTiers.Evaluate(Visionary, [OracleGrammar.KeywordList], GeneratedScenarioResult.Passed)));
    }

    [Fact]
    public void ACardThatIsNotCompleteIsNotSupportedForThatAlone()
    {
        var partial = Visionary with { Outcome = CompilationOutcome.Partial };

        Assert.Equal(Shape(SupportTiers.NotSupported, SupportTierReasons.NotComplete), Shape(SupportTiers.Evaluate(partial, [], null)));
    }

    [Fact]
    public void AUsedTemplateWithoutEvidenceIsTemplateUntested()
    {
        var tier = SupportTiers.Evaluate(Visionary, [OracleGrammar.SelfEntersDraw, OracleGrammar.CreatureStats, OracleGrammar.KeywordList], GeneratedScenarioResult.ProbeUnobserved);

        Assert.Equal(
            Shape(
                SupportTiers.NotSupported,
                SupportTierReasons.ScenarioProbeUnobserved,
                SupportTierReasons.TemplateUntested + "=" + OracleGrammar.CreatureStats,
                SupportTierReasons.TemplateUntested + "=" + OracleGrammar.SelfEntersDraw),
            Shape(tier));
    }

    [Theory]
    [InlineData(nameof(GeneratedScenarioResult.CostUnpayable), SupportTierReasons.ScenarioCostUnpayable)]
    [InlineData(nameof(GeneratedScenarioResult.ActionUnavailable), SupportTierReasons.ScenarioActionUnavailable)]
    [InlineData(nameof(GeneratedScenarioResult.RulesError), SupportTierReasons.ScenarioRulesError)]
    [InlineData(nameof(GeneratedScenarioResult.EffectDeferred), SupportTierReasons.ScenarioEffectDeferred)]
    [InlineData(nameof(GeneratedScenarioResult.ProbeUnobserved), SupportTierReasons.ScenarioProbeUnobserved)]
    [InlineData(nameof(GeneratedScenarioResult.Nondeterministic), SupportTierReasons.ScenarioNondeterministic)]
    [InlineData(nameof(GeneratedScenarioResult.SignatureMismatch), SupportTierReasons.ScenarioSignatureMismatch)]
    public void EachFailedScenarioResultHasItsReason(string scenario, string reason) =>
        Assert.Equal(Shape(SupportTiers.NotSupported, reason), Shape(SupportTiers.Evaluate(Visionary, [], Enum.Parse<GeneratedScenarioResult>(scenario))));

    [Fact]
    public void ACoveredCardWithAPassingVerifiedCaseIsVerifiedAndAPinMismatchStaysCovered()
    {
        Assert.Equal(Shape(SupportTiers.Verified), Shape(SupportTiers.Evaluate(Visionary, [], GeneratedScenarioResult.Passed, VerifiedCaseResult.Passed)));
        Assert.Equal(
            Shape(SupportTiers.Covered, SupportTierReasons.VerifiedPinMismatch),
            Shape(SupportTiers.Evaluate(Visionary, [], GeneratedScenarioResult.Passed, VerifiedCaseResult.PinMismatch)));
        Assert.Equal(Shape(SupportTiers.Covered), Shape(SupportTiers.Evaluate(Visionary, [], GeneratedScenarioResult.Passed, VerifiedCaseResult.Failed)));
        Assert.Equal(Shape(SupportTiers.Covered), Shape(SupportTiers.Evaluate(Visionary, [], GeneratedScenarioResult.Passed, null)));
        Assert.Equal(
            Shape(SupportTiers.NotSupported, SupportTierReasons.ScenarioRulesError),
            Shape(SupportTiers.Evaluate(Visionary, [], GeneratedScenarioResult.RulesError, VerifiedCaseResult.Passed)));
    }

    [Fact]
    public void EveryScenarioResultIsMapped() =>
        Assert.All(Enum.GetValues<GeneratedScenarioResult>(), static scenario => SupportTiers.Evaluate(Visionary, [], scenario));

    [Fact]
    public void ADefaultUntestedListMeansNoneAreUntested() =>
        Assert.Equal(Shape(SupportTiers.Covered), Shape(SupportTiers.Evaluate(Visionary, default, GeneratedScenarioResult.Passed)));

    [Fact]
    public void ACompleteCardNeedsItsScenarioResult() =>
        Assert.Throws<ArgumentNullException>(() => SupportTiers.Evaluate(Visionary, [], null));

    [Fact]
    public void UsedTemplatesAreTheNodeRulesAndAppliedRulesInOrdinalOrder() =>
        Assert.Equal(
            [OracleGrammar.CreatureStats, OracleGrammar.PermanentCard, OracleGrammar.SelfEntersDraw],
            SupportTiers.UsedTemplates(Visionary));

    /// <summary>A tier as text, since records holding immutable arrays compare them by reference.</summary>
    private static string Shape(SupportTier tier) =>
        Shape(tier.Tier, [.. tier.Reasons.Select(static reason => reason.Detail is null ? reason.Code : reason.Code + "=" + reason.Detail)]);

    private static string Shape(string tier, params string[] reasons) => tier + ":" + string.Join(",", reasons);
}
