using Grimoire.Server.Features.Contracts;
using Grimoire.Server.Infrastructure.Persistence;

namespace Grimoire.Server.Tests;

/// <summary>
/// The composition root reaches a feature's host-only command through
/// <see cref="FeatureHostCommands"/>: only <c>catalog-seed-refresh</c> has one, and it is the
/// Catalog feature's internal seed refresh host.
/// </summary>
public sealed class FeatureHostCommandsTests
{
    [Fact]
    public void CatalogSeedRefreshIsTheCatalogSeedHost()
    {
        var command = FeatureHostCommands.Find(TargetRuntimeMode.CatalogSeedRefresh);

        Assert.NotNull(command);
        Assert.Equal(TargetRuntimeMode.CatalogSeedRefresh, command.Mode);
        Assert.Equal("Grimoire.Server.Features.Catalog.Internal.Seed.CatalogSeedRefreshHost", command.GetType().FullName);
    }

    [Fact]
    public void EveryOtherModeHasNoHostCommand()
    {
        Assert.All(
            Enum.GetValues<TargetRuntimeMode>().Where(static mode => mode != TargetRuntimeMode.CatalogSeedRefresh),
            static mode => Assert.Null(FeatureHostCommands.Find(mode)));
    }

    [Fact]
    public async Task TheSeedHostRejectsMissingOutputWithExitCode2()
    {
        var command = FeatureHostCommands.Find(TargetRuntimeMode.CatalogSeedRefresh)!;

        Assert.Equal(2, await command.RunAsync([], TestContext.Current.CancellationToken));
    }
}
