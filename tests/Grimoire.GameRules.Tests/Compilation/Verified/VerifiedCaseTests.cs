using Grimoire.GameRules.Compilation;
using Grimoire.GameRules.Tests.Compilation.Seed;

namespace Grimoire.GameRules.Tests.Compilation.Verified;

/// <summary>Runs the Verified registry (design Decision 7) and checks that every walk-fixture card has a case.</summary>
public sealed class VerifiedCaseTests
{
    public static TheoryData<string> Names => [.. VerifiedRegistry.Cases.Keys];

    [Theory]
    [MemberData(nameof(Names))]
    public void EachCaseMatchesItsPinsAndPasses(string name)
    {
        var verified = VerifiedRegistry.Cases[name];
        var card = OracleCompiler.Compile(WalkFixtureFacts.Cards.Single(card => card.Name == name));

        Assert.Equal(verified.TextDigests, card.Faces.Select(static face => face.TextDigest));
        Assert.Equal(verified.TreeDigests, card.Faces.Select(static face => face.TreeDigest));
        Assert.Equal(verified.RecordsDigest, card.RecordsDigest);
        verified.Run();
    }

    [Fact]
    public void EveryWalkCardHasACase() =>
        Assert.Equal(WalkFixtureFacts.Cards.Select(static card => card.Name).Order(StringComparer.Ordinal), VerifiedRegistry.Cases.Keys);

    [Fact]
    public void AChangedPinOrAFailingBehaviorIsNotPassed()
    {
        var verified = VerifiedRegistry.Cases["Lightning Bolt"];
        var card = OracleCompiler.Compile(WalkFixtureFacts.Cards.Single(static card => card.Name == "Lightning Bolt"));

        Assert.Equal(VerifiedCaseResult.Passed, VerifiedRegistry.Evaluate(verified, card));
        Assert.Equal(VerifiedCaseResult.PinMismatch, VerifiedRegistry.Evaluate(verified with { RecordsDigest = new string('0', 64) }, card));
        Assert.Equal(VerifiedCaseResult.PinMismatch, VerifiedRegistry.Evaluate(verified with { TreeDigests = [new string('0', 64)] }, card));
        Assert.Equal(VerifiedCaseResult.PinMismatch, VerifiedRegistry.Evaluate(verified with { TextDigests = [] }, card));
        Assert.Equal(VerifiedCaseResult.Failed, VerifiedRegistry.Evaluate(verified with { Run = static () => Assert.Fail("probe") }, card));
    }

    [Fact]
    public void TheRecordsDigestLeavesOutIdentityAndIsNullUnlessComplete()
    {
        var fixture = OracleCompiler.Compile(WalkFixtureFacts.Cards.Single(static card => card.Name == "Lightning Bolt"));
        var seed = OracleCompiler.Compile(CatalogSeedReader.CommittedCommanderLegalCards.Single(static card => card.Name == "Lightning Bolt"));
        var otherCost = OracleCompiler.Compile(WalkFixtureFacts.Cards.Single(static card => card.Name == "Lightning Bolt") with { PayloadManaCost = "{1}{R}" });
        var partial = OracleCompiler.Compile(WalkFixtureFacts.Cards.Single(static card => card.Name == "Lightning Bolt") with { OracleText = "Lightning Bolt deals 3 damage to any target.\nScry 9." });

        Assert.NotEqual(fixture.OracleCardId, seed.OracleCardId);
        Assert.Equal(fixture.RecordsDigest, seed.RecordsDigest);
        Assert.NotEqual(fixture.RecordsDigest, otherCost.RecordsDigest);
        Assert.NotEqual(CompilationOutcome.Complete, partial.Outcome);
        Assert.Null(partial.RecordsDigest);
        Assert.Matches("^[0-9a-f]{64}$", fixture.RecordsDigest);
    }
}
