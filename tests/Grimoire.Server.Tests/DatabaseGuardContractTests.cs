using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.Database;

namespace Grimoire.Server.Tests;

/// <summary>The <c>migrate</c> flags and the per-mode guard policy table.</summary>
public sealed class DatabaseGuardContractTests
{
    private const string Identity = "7311234567890123456:grimoire_dev";

    [Fact]
    public void NoFlagsLeaveEveryHostArgument()
    {
        string[] arguments = ["--environment=Development", "--urls", "http://127.0.0.1:5000"];

        var parsed = MigrationArguments.Parse(arguments, out var hostArguments);

        Assert.Same(MigrationArguments.None, parsed);
        Assert.Equal(arguments, hostArguments);
    }

    [Fact]
    public void PreflightFlagIsRemovedFromTheHostArguments()
    {
        var parsed = MigrationArguments.Parse(
            ["--print-database-identity", "--environment=Development"],
            out var hostArguments);

        Assert.True(parsed.PrintIdentity);
        Assert.Null(parsed.RestampDatabaseMarker);
        Assert.Equal(["--environment=Development"], hostArguments);
    }

    [Fact]
    public void RestampTakesItsIdentitySeparatelyOrInline()
    {
        const string flag = "--restamp-database-marker";
        var separate = MigrationArguments.Parse([flag, Identity, "--Section:Key=y"], out var separateHost);
        var inline = MigrationArguments.Parse([$"{flag}={Identity}"], out var inlineHost);

        var expected = new DatabaseIdentity("7311234567890123456", "grimoire_dev");
        Assert.Equal(expected, separate.RestampDatabaseMarker);
        Assert.Equal(expected, inline.RestampDatabaseMarker);
        Assert.Equal(["--Section:Key=y"], separateHost);
        Assert.Empty(inlineHost);
    }

    [Theory]
    [InlineData("--restamp-database-marker")]
    [InlineData("--restamp-database-marker", "--environment=Development")]
    [InlineData("--restamp-database-marker", "grimoire_dev")]
    [InlineData("--restamp-database-marker", "abc:grimoire_dev")]
    [InlineData("--restamp-database-marker", "123:")]
    [InlineData("--restamp-database-marker=:grimoire_dev")]
    [InlineData("--print-database-identity=yes")]
    [InlineData("--print-database-identity", "--print-database-identity")]
    [InlineData("--print-database-identity", "--restamp-database-marker", Identity)]
    [InlineData("--restamp-database-marker", Identity, "--restamp-database-marker", Identity)]
    public void InvalidFlagCombinationsAndValuesFailClosed(params string[] arguments)
    {
        Assert.Throws<UsageException>(() => MigrationArguments.Parse(arguments, out _));
    }

    /// <summary>
    /// An unknown flag is refused rather than passed to the host, where it would
    /// be an unused configuration key and the run a full <c>migrate</c>.
    /// </summary>
    [Theory]
    [InlineData("--print-server-identity")]
    [InlineData("--restamp-server-marker", Identity)]
    [InlineData("--restamp-server-marker=" + Identity)]
    [InlineData("--reuse-existing-identity", Identity)]
    [InlineData("/reuse-existing-identity=" + Identity)]
    [InlineData("reuse-existing-identity=" + Identity)]
    [InlineData("--environment=Development", "--print-server-identity")]
    [InlineData("--print-database-identity", "--x")]
    [InlineData("--ConnectionStrings__Platform=Host=db")]
    [InlineData(Identity)]
    public void AnArgumentThatIsNeitherAFlagNorAConfigurationKeyIsRefused(params string[] arguments)
    {
        var refusal = Assert.Throws<UsageException>(() => MigrationArguments.Parse(arguments, out _));

        Assert.DoesNotContain("7311234567890123456", refusal.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ConfigurationOverridesPassThroughWithTheirValues()
    {
        string[] arguments =
        [
            "--Platform:WebRole", "grimoire_web",
            "--ConnectionStrings:Platform=Host=db",
            "Identity:Clients:docs:Type=public",
            "/environment", "Development",
            "--urls=http://127.0.0.1:5000"
        ];

        var parsed = MigrationArguments.Parse(arguments, out var hostArguments);

        Assert.Same(MigrationArguments.None, parsed);
        Assert.Equal(arguments, hostArguments);
    }

    [Theory]
    [InlineData(RuntimeMode.Web, "--restamp-database-marker", Identity)]
    [InlineData(RuntimeMode.Web, "--restamp-database-marker=" + Identity)]
    [InlineData(RuntimeMode.PromoteAdmin, "--print-database-identity")]
    [InlineData(RuntimeMode.Worker, "--environment=Development", "--restamp-database-marker", Identity)]
    [InlineData(RuntimeMode.Web, "--Restamp-Database-Marker", Identity)]
    [InlineData(RuntimeMode.Web, "--RESTAMP-DATABASE-MARKER=" + Identity)]
    [InlineData(RuntimeMode.Web, "/restamp-database-marker", Identity)]
    [InlineData(RuntimeMode.Web, "/Restamp-Database-Marker=" + Identity)]
    [InlineData(RuntimeMode.Web, "-print-database-identity")]
    [InlineData(RuntimeMode.Web, "restamp-database-marker=" + Identity)]
    [InlineData(RuntimeMode.PromoteAdmin, "Print-Database-Identity=true")]
    [InlineData(RuntimeMode.GrantAnalytics, "--email", "owner@example.test", "--print-database-identity")]
    [InlineData(RuntimeMode.CatalogBootstrap, "--force", "--restamp-database-marker", Identity)]
    [InlineData(RuntimeMode.CatalogSync, "--force", "--restamp-database-marker", Identity)]
    [InlineData(RuntimeMode.Jobs, "list", "--restamp-database-marker=" + Identity)]
    [InlineData(RuntimeMode.RulesIngest, "--file", "rules.txt", "--restamp-database-marker", Identity)]
    [InlineData(RuntimeMode.PlaytestCoverage, "--commander-catalog", "--print-database-identity")]
    public void MigrateFlagsAreRefusedOutsideMigrate(RuntimeMode mode, params string[] arguments)
    {
        var refusal = Assert.Throws<UsageException>(() =>
            MigrationArguments.RequireNoneOutsideMigrate(mode, arguments));

        Assert.EndsWith("applies only to migrate.", refusal.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Identity, refusal.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void MigrateFlagsAreAllowedInMigrateAndOtherArgumentsEverywhere()
    {
        MigrationArguments.RequireNoneOutsideMigrate(
            RuntimeMode.Migrate,
            ["--restamp-database-marker", Identity]);
        MigrationArguments.RequireNoneOutsideMigrate(
            RuntimeMode.Web,
            ["--environment=Development", "--urls", "http://127.0.0.1:0"]);

        // A bare value that only looks like a flag name is not a configuration key.
        MigrationArguments.RequireNoneOutsideMigrate(
            RuntimeMode.Web,
            ["--note", "restamp-database-marker", "/Logging:LogLevel:Default=Warning"]);
    }

    [Theory]
    [InlineData(RuntimeMode.Web, GuardPolicy.Web)]
    [InlineData(RuntimeMode.Migrate, GuardPolicy.Migrate)]
    [InlineData(RuntimeMode.PromoteAdmin, GuardPolicy.MarkedWriter)]
    [InlineData(RuntimeMode.GrantAnalytics, GuardPolicy.MarkedWriter)]
    [InlineData(RuntimeMode.Worker, GuardPolicy.Web)]
    [InlineData(RuntimeMode.CatalogBootstrap, GuardPolicy.MarkedWriter)]
    [InlineData(RuntimeMode.CatalogSeedRefresh, null)]
    [InlineData(RuntimeMode.CatalogSync, GuardPolicy.MarkedWriter)]
    [InlineData(RuntimeMode.Jobs, GuardPolicy.MarkedWriter)]
    [InlineData(RuntimeMode.RulesIngest, GuardPolicy.MarkedWriter)]
    [InlineData(RuntimeMode.BanlistIngest, GuardPolicy.MarkedWriter)]
    [InlineData(RuntimeMode.PlaytestCoverage, GuardPolicy.MarkedReader)]
    public void EveryModeHasAnExplicitGuardPolicy(RuntimeMode mode, GuardPolicy? expected)
    {
        Assert.Equal(expected, DatabaseGuardModes.PolicyFor(mode));
    }

    [Fact]
    public void EveryDeclaredModeIsInThePolicyTable()
    {
        foreach (var mode in Enum.GetValues<RuntimeMode>())
        {
            // Throws for a mode added without a policy.
            _ = DatabaseGuardModes.PolicyFor(mode);
        }

        Assert.Throws<InvalidOperationException>(() =>
            DatabaseGuardModes.PolicyFor((RuntimeMode)int.MaxValue));
    }
}
