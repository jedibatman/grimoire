using Grimoire.GameRules.Compilation;
using Grimoire.Server.IntegrationTests.Catalog.Support;

namespace Grimoire.Server.IntegrationTests.Playtesting.Game;

/// <summary>
/// The server side of the walk fixture agreement: every walk fixture card, mapped through
/// <see cref="PlaytestGameFixtures.Facts"/>, assesses <c>current</c> against the walk fixture
/// manifest, so the server's walks run on the cards the manifest describes.
/// </summary>
public sealed class PlaytestWalkManifestAgreementTests
{
    [Fact]
    public void EveryWalkFixtureCardAssessesCurrentAgainstTheWalkManifest()
    {
        var manifest = TestSupportManifests.WalkFixtureManifest;

        Assert.Equal(
            manifest.Rows.Keys.Order(StringComparer.Ordinal),
            PlaytestGameFixtures.Cards.Select(static card => card.Id).Order(StringComparer.Ordinal));
        Assert.All(PlaytestGameFixtures.Cards, card =>
        {
            var assessment = manifest.Assess(PlaytestGameFixtures.Facts(card));
            Assert.True(assessment.State == SupportAssessmentState.Current, $"{card.Id} assesses {assessment.State}.");
        });
    }
}
