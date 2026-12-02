using System.Collections.Immutable;
using System.Text;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Compilation;

namespace Grimoire.GameRules.Tests.Compilation;

/// <summary>
/// The walk capture of design Decision 16: <c>tests/Fixtures/playtest/walks/provider-capabilities.json</c>
/// holds, one canonical encoding per line in fixture order, each walk-fixture card's capability as the
/// retired capability providers built it from the fixture snapshots before the switch. The bundle that
/// <see cref="CapabilityBundle.Compile"/> builds over the 48 fixture cards with the fixture manifest
/// must grant every card a capability equal to its line byte for byte. The providers are gone, so the
/// capture cannot be regenerated and this test only compares; it exists only until slice E records the evidence.
/// </summary>
public sealed class WalkCaptureTests
{
    private static string CapturePath => Path.Combine(WalkFixtureFacts.FixtureDirectory, "provider-capabilities.json");

    [Fact]
    public void EachWalkCardsCompiledGrantEqualsTheCaptureByteForByte()
    {
        var manifest = SupportManifest.Parse(File.ReadLines(SupportManifestBuilder.FixtureManifestPath));
        Assert.Equal(SupportManifestAvailability.Available, manifest.Availability);

        var bundle = CapabilityBundle.Compile(WalkFixtureFacts.Cards, manifest.Manifest, DateTimeOffset.UnixEpoch);
        var granted = WalkFixtureFacts.Cards.Select(card => bundle.CardsByOracleId[card.OracleCardId]).ToImmutableArray();

        Assert.Equal(48, WalkFixtureFacts.Cards.Length);
        Assert.Empty(bundle.UnsupportedCardIds);
        Assert.Equal(CaptureLines(), granted.Select(static capability => Encoding.UTF8.GetString(CanonicalWriter.BytesOf(capability))));
    }

    /// <summary>The capture's lines between its brackets, without their separating commas.</summary>
    private static ImmutableArray<string> CaptureLines()
    {
        var lines = File.ReadAllLines(CapturePath);
        Assert.Equal("[", lines[0]);
        Assert.Equal("]", lines[^1]);
        return [.. lines[1..^1].Select(static line => line.EndsWith(',') ? line[..^1] : line)];
    }
}
