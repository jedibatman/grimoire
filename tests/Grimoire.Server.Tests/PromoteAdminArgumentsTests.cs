using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.Database;

namespace Grimoire.Server.Tests;

/// <summary>
/// <c>promote-admin --email &lt;address&gt;</c> and <c>grant-analytics --email &lt;address&gt;</c>:
/// the address is removed before the host sees its arguments, and no usage error or printed
/// value ever echoes it. Each command names itself in its usage message.
/// </summary>
public sealed class PromoteAdminArgumentsTests
{
    private const string Address = "owner-secret-4f1a@example.test";

    [Theory]
    [InlineData("--email", Address)]
    [InlineData("--email=" + Address)]
    [InlineData("--EMAIL", Address)]
    public void EmailIsTakenOutOfTheHostArguments(params string[] flag)
    {
        string[] arguments = ["--environment=Development", .. flag, "--Logging:LogLevel:Default=Warning"];

        var parsed = PromoteAdminArguments.Parse(arguments, out var hostArguments);

        Assert.Equal(Address, parsed.Email);
        Assert.Equal(["--environment=Development", "--Logging:LogLevel:Default=Warning"], hostArguments);
        Assert.DoesNotContain(Address, parsed.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData]
    [InlineData("--email")]
    [InlineData("--email=")]
    [InlineData("--email=  ")]
    [InlineData("--email", "--environment=Development")]
    [InlineData("--email", Address, "--email", Address)]
    [InlineData("--email=" + Address, "--email=" + Address)]
    public void MissingBlankOrRepeatedEmailIsAUsageErrorThatNeverEchoesTheValue(params string[] arguments)
    {
        var refusal = Assert.Throws<UsageException>(() =>
            PromoteAdminArguments.Parse(arguments, out _));

        Assert.Contains(PromoteAdminArguments.EmailFlag, refusal.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Address, refusal.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("--email", Address)]
    [InlineData("--email=" + Address)]
    public void GrantAnalyticsTakesTheSameFlag(params string[] flag)
    {
        string[] arguments = ["--environment=Development", .. flag];

        var parsed = PromoteAdminArguments.Parse(PromoteAdminArguments.GrantAnalyticsCommand, arguments, out var hostArguments);

        Assert.Equal(Address, parsed.Email);
        Assert.Equal(["--environment=Development"], hostArguments);
    }

    [Theory]
    [InlineData(PromoteAdminArguments.PromoteAdminCommand)]
    [InlineData(PromoteAdminArguments.GrantAnalyticsCommand)]
    public void AMissingEmailNamesTheCommand(string command)
    {
        var refusal = Assert.Throws<UsageException>(() =>
            PromoteAdminArguments.Parse(command, ["--environment=Development"], out _));

        Assert.Equal($"{command} requires --email <address>.", refusal.Message);
    }

    [Fact]
    public void PromoteAdminKeepsItsUsageMessages()
    {
        Assert.Equal(
            "promote-admin requires --email <address>.",
            Assert.Throws<UsageException>(() => PromoteAdminArguments.Parse([], out _)).Message);
        Assert.Equal(
            "--email requires an address.",
            Assert.Throws<UsageException>(() => PromoteAdminArguments.Parse(["--email"], out _)).Message);
        Assert.Equal(
            "--email may appear once.",
            Assert.Throws<UsageException>(() => PromoteAdminArguments.Parse(["--email", Address, "--email", Address], out _)).Message);
    }

    [Theory]
    [InlineData]
    [InlineData("--email=")]
    [InlineData("--email", Address, "--email", Address)]
    public void GrantAnalyticsUsageErrorsNeverEchoTheValue(params string[] arguments)
    {
        var refusal = Assert.Throws<UsageException>(() =>
            PromoteAdminArguments.Parse(PromoteAdminArguments.GrantAnalyticsCommand, arguments, out _));

        Assert.Contains(PromoteAdminArguments.EmailFlag, refusal.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Address, refusal.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(RuntimeMode.PromoteAdmin)]
    [InlineData(RuntimeMode.GrantAnalytics)]
    public void MigrateFlagsStayRefusedInTheEmailModes(RuntimeMode mode)
    {
        Assert.Throws<UsageException>(() => MigrationArguments.RequireNoneOutsideMigrate(
            mode,
            ["--email", Address, "--restamp-database-marker", "7311234567890123456:grimoire_dev"]));
    }
}
