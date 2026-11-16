using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.TargetDatabase;

namespace Grimoire.Server.Tests;

/// <summary>
/// <c>promote-admin --email &lt;address&gt;</c>: the address is removed before the host
/// sees its arguments, and no usage error or printed value ever echoes it.
/// </summary>
public sealed class TargetPromoteAdminArgumentsTests
{
    private const string Address = "owner-secret-4f1a@example.test";

    [Theory]
    [InlineData("--email", Address)]
    [InlineData("--email=" + Address)]
    [InlineData("--EMAIL", Address)]
    public void EmailIsTakenOutOfTheHostArguments(params string[] flag)
    {
        string[] arguments = ["--environment=Development", .. flag, "--Logging:LogLevel:Default=Warning"];

        var parsed = TargetPromoteAdminArguments.Parse(arguments, out var hostArguments);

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
        var refusal = Assert.Throws<TargetUsageException>(() =>
            TargetPromoteAdminArguments.Parse(arguments, out _));

        Assert.Contains(TargetPromoteAdminArguments.EmailFlag, refusal.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Address, refusal.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void MigrateFlagsStayRefusedInPromoteAdmin()
    {
        Assert.Throws<TargetUsageException>(() => TargetMigrationArguments.RequireNoneOutsideMigrate(
            TargetRuntimeMode.PromoteAdmin,
            ["--email", Address, "--adopt-existing-identity", "7311234567890123456:grimoire_dev"]));
    }
}
