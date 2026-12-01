using System.Collections.Immutable;
using System.Text;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Compilation;
using Grimoire.GameRules.Snapshots;

namespace Grimoire.GameRules.Tests.Compilation;

/// <summary>
/// The walk capture of design Decision 16: <c>tests/Fixtures/playtest/walks/provider-capabilities.json</c>
/// holds, one canonical encoding per line in fixture order, each walk-fixture card's capability as
/// <see cref="CapabilityBundle.Build"/> built it from the fixture snapshots before the switch. Each
/// card's compiled capability must equal its line byte for byte. To rebuild the capture, run this
/// class with <c>GRIMOIRE_WALK_CAPTURE_WRITE=1</c>; it exists only until slice E records the evidence.
/// </summary>
public sealed class WalkCaptureTests
{
    public const string WriteVariable = "GRIMOIRE_WALK_CAPTURE_WRITE";

    private static string CapturePath => Path.Combine(WalkFixtureFacts.FixtureDirectory, "provider-capabilities.json");

    [Fact]
    public void TheCaptureHoldsEveryWalkCardsProviderCapability()
    {
        var built = ProviderLines();
        if (Environment.GetEnvironmentVariable(WriteVariable) == "1")
        {
            File.WriteAllText(CapturePath, "[\n" + string.Join(",\n", built) + "\n]\n", new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }

        Assert.Equal(48, WalkFixtureFacts.Cards.Length);
        Assert.Equal(built, CaptureLines());
    }

    [Fact]
    public void EachWalkCardsCompiledCapabilityEqualsTheCaptureByteForByte()
    {
        var capture = CaptureLines();
        var compiled = WalkFixtureFacts.Cards.Select(static card => OracleCompiler.Compile(card)).ToImmutableArray();

        Assert.All(compiled, static card => Assert.Equal(CompilationOutcome.Complete, card.Outcome));
        Assert.Equal(capture, compiled.Select(static card => Encoding.UTF8.GetString(CanonicalWriter.BytesOf(card.Capability!))));
    }

    /// <summary>The capture's lines between its brackets, without their separating commas.</summary>
    private static ImmutableArray<string> CaptureLines()
    {
        var lines = File.ReadAllLines(CapturePath);
        Assert.Equal("[", lines[0]);
        Assert.Equal("]", lines[^1]);
        return [.. lines[1..^1].Select(static line => line.EndsWith(',') ? line[..^1] : line)];
    }

    /// <summary>The canonical encoding of each fixture card's capability as the providers build it, in fixture order.</summary>
    private static ImmutableArray<string> ProviderLines()
    {
        var snapshots = WalkFixtureFacts.Cards.Select(CardSnapshotNormalizer.Normalize).ToImmutableArray();
        var bundle = CapabilityBundle.Build(snapshots, "walk-capture", includeInitialCapabilities: true, DateTimeOffset.UnixEpoch);
        return [.. snapshots.Select(snapshot => Encoding.UTF8.GetString(CanonicalWriter.BytesOf(bundle.CardsByOracleId[snapshot.OracleCardId])))];
    }
}
