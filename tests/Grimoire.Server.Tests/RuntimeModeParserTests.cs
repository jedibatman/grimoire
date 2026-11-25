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
    [InlineData("grant-analytics", RuntimeMode.GrantAnalytics)]
    [InlineData("Grant-Analytics", RuntimeMode.GrantAnalytics)]
    [InlineData("worker", RuntimeMode.Worker)]
    [InlineData("catalog-bootstrap", RuntimeMode.CatalogBootstrap)]
    [InlineData("catalog-seed-refresh", RuntimeMode.CatalogSeedRefresh)]
    [InlineData("catalog-sync", RuntimeMode.CatalogSync)]
    [InlineData("jobs", RuntimeMode.Jobs)]
    [InlineData("rules-ingest", RuntimeMode.RulesIngest)]
    [InlineData("banlist-ingest", RuntimeMode.BanlistIngest)]
    [InlineData("playtest-coverage", RuntimeMode.PlaytestCoverage)]
    [InlineData("Playtest-Coverage", RuntimeMode.PlaytestCoverage)]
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
    /// An unknown mode fails closed, including names shaped like a real mode.
    /// </summary>
    [Theory]
    [InlineData("unknown-mode")]
    [InlineData("inspect")]
    [InlineData("inspect-identity")]
    [InlineData("grant-analytic")]
    [InlineData("grant_analytics")]
    [InlineData("rules_ingest")]
    [InlineData("playtest")]
    public void UnknownPositionalModeFailsClosed(string token)
    {
        var exception = Assert.Throws<InvalidOperationException>(() =>
            RuntimeModeParser.Parse([token]));

        Assert.Contains(
            "web, migrate, worker, promote-admin, grant-analytics, catalog-bootstrap, catalog-seed-refresh, catalog-sync, jobs, rules-ingest, banlist-ingest, or playtest-coverage",
            exception.Message);
    }
}
