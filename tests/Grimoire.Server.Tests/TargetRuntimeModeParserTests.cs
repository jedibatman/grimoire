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
    [InlineData("inspect-legacy", TargetRuntimeMode.InspectLegacy)]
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

    [Fact]
    public void UnknownPositionalModeFailsClosed()
    {
        var exception = Assert.Throws<InvalidOperationException>(() =>
            TargetRuntimeModeParser.Parse(["unknown-mode"]));

        Assert.Contains("web, migrate, or inspect-legacy", exception.Message);
    }
}
