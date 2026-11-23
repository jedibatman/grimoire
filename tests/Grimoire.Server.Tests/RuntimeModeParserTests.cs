using Grimoire.Server.Infrastructure.Persistence;

namespace Grimoire.Server.Tests;

public sealed class RuntimeModeParserTests
{
    [Fact]
    public void HostSwitchesDefaultToWebAndRemainAvailableToAspNetCore()
    {
        string[] arguments = ["--applicationName=Grimoire.Server"];

        var mode = RuntimeModeParser.Parse(arguments);
        var hostArguments = RuntimeModeParser.HostArguments(arguments);

        Assert.Equal(RuntimeMode.Web, mode);
        Assert.Equal(arguments, hostArguments);
    }

    [Theory]
    [InlineData("web", RuntimeMode.Web)]
    [InlineData("migrate", RuntimeMode.Migrate)]
    [InlineData("promote-admin", RuntimeMode.PromoteAdmin)]
    [InlineData("worker", RuntimeMode.Worker)]
    [InlineData("catalog-bootstrap", RuntimeMode.CatalogBootstrap)]
    [InlineData("catalog-seed-refresh", RuntimeMode.CatalogSeedRefresh)]
    [InlineData("catalog-sync", RuntimeMode.CatalogSync)]
    [InlineData("jobs", RuntimeMode.Jobs)]
    public void ExplicitModeConsumesOnlyTheFirstPositionalArgument(
        string token,
        RuntimeMode expectedMode)
    {
        string[] arguments = [token, "--environment=Development"];

        var mode = RuntimeModeParser.Parse(arguments);
        var hostArguments = RuntimeModeParser.HostArguments(arguments);

        Assert.Equal(expectedMode, mode);
        Assert.Equal(["--environment=Development"], hostArguments);
    }

    /// <summary>
    /// An unknown mode fails closed, and the retired inspection modes are unknown.
    /// </summary>
    [Theory]
    [InlineData("unknown-mode")]
    [InlineData("inspect-legacy")]
    [InlineData("inspect-legacy-identity")]
    public void UnknownPositionalModeFailsClosed(string token)
    {
        var exception = Assert.Throws<InvalidOperationException>(() =>
            RuntimeModeParser.Parse([token]));

        Assert.Contains(
            "web, migrate, worker, promote-admin, catalog-bootstrap, catalog-seed-refresh, catalog-sync, or jobs",
            exception.Message);
    }
}
