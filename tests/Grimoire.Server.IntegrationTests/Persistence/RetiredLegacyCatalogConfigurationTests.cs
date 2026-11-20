using Grimoire.Server.Configuration;
using Grimoire.Server.Infrastructure.Persistence.TargetDatabase;
using Microsoft.Extensions.Configuration;

namespace Grimoire.Server.IntegrationTests.Persistence;

/// <summary>
/// The legacy catalog connection was removed with the move to target-owned catalog
/// tables, so a stale <c>ConnectionStrings:LegacyCatalog</c> setting, even an empty one,
/// stops startup instead of being silently ignored.
/// </summary>
public sealed class RetiredLegacyCatalogConfigurationTests
{
    [Theory]
    [InlineData("Host=legacy;Database=grimoire_dev;Username=reader")]
    [InlineData("")]
    public void AnyLegacyCatalogConnectionSettingFailsStartup(string value)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:LegacyCatalog"] = value
            })
            .Build();

        var refusal = Assert.Throws<TargetUsageException>(() => RetiredTargetConfiguration.ThrowIfPresent(configuration));
        Assert.Equal(RetiredTargetConfiguration.LegacyCatalogConnectionRemoved, refusal.Message);
    }

    [Fact]
    public void OtherConnectionStringsAreNotRetired()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Platform"] = "Host=target;Database=grimoire_target;Username=web",
                ["ConnectionStrings:LegacyCatalogX"] = "unrelated"
            })
            .Build();

        RetiredTargetConfiguration.ThrowIfPresent(configuration);
    }
}
