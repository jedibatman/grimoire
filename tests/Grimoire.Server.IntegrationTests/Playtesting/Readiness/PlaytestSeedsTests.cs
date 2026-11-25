using System.Buffers.Text;
using Grimoire.Server.Features.Playtesting.Internal.Start;

namespace Grimoire.Server.IntegrationTests.Playtesting.Readiness;

/// <summary>A start seed is 128 random bits as 22 unpadded base64url characters.</summary>
public sealed class PlaytestSeedsTests
{
    [Fact]
    public void ASeedIsSixteenRandomBytesInBase64Url()
    {
        var seeds = Enumerable.Range(0, 64).Select(static _ => PlaytestSeeds.Generate()).ToList();

        Assert.All(seeds, static seed =>
        {
            Assert.Equal(22, seed.Length);
            Assert.Matches("^[A-Za-z0-9_-]{22}$", seed);
            Assert.Equal(PlaytestSeeds.ByteLength, Base64Url.DecodeFromChars(seed).Length);
        });
        Assert.Equal(seeds.Count, seeds.Distinct(StringComparer.Ordinal).Count());
    }
}
