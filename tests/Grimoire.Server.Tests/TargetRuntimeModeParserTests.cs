using Grimoire.Server.Infrastructure.Persistence;

namespace Grimoire.Server.Tests;

public sealed class TargetRuntimeModeParserTests
{
    [Fact]
    public void HostSwitchesDefaultToWebAndRemainAvailableToAspNetCore()
    {
        string[] arguments = ["--applicationName=Grimoire.Server"];

        var mode = TargetRuntimeModeParser.Parse(arguments);
        var hostArguments = TargetRuntimeModeParser.HostArguments(arguments);

        Assert.Equal(TargetRuntimeMode.Web, mode);
        Assert.Equal(arguments, hostArguments);
    }

    [Theory]
    [InlineData("web", TargetRuntimeMode.Web)]
    [InlineData("migrate", TargetRuntimeMode.Migrate)]
    [InlineData("inspect-legacy-identity", TargetRuntimeMode.InspectLegacyIdentity)]
    [InlineData("promote-admin", TargetRuntimeMode.PromoteAdmin)]
    [InlineData("worker", TargetRuntimeMode.Worker)]
    [InlineData("catalog-bootstrap", TargetRuntimeMode.CatalogBootstrap)]
    [InlineData("catalog-seed-refresh", TargetRuntimeMode.CatalogSeedRefresh)]
    [InlineData("catalog-sync", TargetRuntimeMode.CatalogSync)]
    [InlineData("jobs", TargetRuntimeMode.Jobs)]
    public void ExplicitModeConsumesOnlyTheFirstPositionalArgument(
        string token,
        TargetRuntimeMode expectedMode)
    {
        string[] arguments = [token, "--environment=Development"];

        var mode = TargetRuntimeModeParser.Parse(arguments);
        var hostArguments = TargetRuntimeModeParser.HostArguments(arguments);

        Assert.Equal(expectedMode, mode);
        Assert.Equal(["--environment=Development"], hostArguments);
    }

    /// <summary>
    /// An unknown mode fails closed, and the retired <c>inspect-legacy</c> catalog
    /// inspection is one: no legacy catalog path is left.
    /// </summary>
    [Theory]
    [InlineData("unknown-mode")]
    [InlineData("inspect-legacy")]
    public void UnknownPositionalModeFailsClosed(string token)
    {
        var exception = Assert.Throws<InvalidOperationException>(() =>
            TargetRuntimeModeParser.Parse([token]));

        Assert.Contains(
            "web, migrate, worker, inspect-legacy-identity, promote-admin, catalog-bootstrap, catalog-seed-refresh, catalog-sync, or jobs",
            exception.Message);
    }
}
