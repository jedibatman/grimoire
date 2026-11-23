using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.TargetDatabase;

namespace Grimoire.Server.Tests;

/// <summary>The <c>migrate</c> flags and the per-mode guard policy table.</summary>
public sealed class TargetDatabaseGuardContractTests
{
    private const string Identity = "7311234567890123456:grimoire_dev";

    [Fact]
    public void NoFlagsLeaveEveryHostArgument()
    {
        string[] arguments = ["--environment=Development", "--urls", "http://127.0.0.1:5000"];

        var parsed = TargetMigrationArguments.Parse(arguments, out var hostArguments);

        Assert.Same(TargetMigrationArguments.None, parsed);
        Assert.Equal(arguments, hostArguments);
    }

    [Fact]
    public void PreflightFlagIsRemovedFromTheHostArguments()
    {
        var parsed = TargetMigrationArguments.Parse(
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
        var separate = TargetMigrationArguments.Parse([flag, Identity, "--Section:Key=y"], out var separateHost);
        var inline = TargetMigrationArguments.Parse([$"{flag}={Identity}"], out var inlineHost);

        var expected = new TargetDatabaseIdentity("7311234567890123456", "grimoire_dev");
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
        Assert.Throws<TargetUsageException>(() => TargetMigrationArguments.Parse(arguments, out _));
    }

    /// <summary>
    /// A retired or unknown flag is refused rather than passed to the host, where it would
    /// be an unused configuration key and the run a full <c>migrate</c>.
    /// </summary>
    [Theory]
    [InlineData("--print-target-identity")]
    [InlineData("--restamp-target-marker", Identity)]
    [InlineData("--restamp-target-marker=" + Identity)]
    [InlineData("--adopt-existing-identity", Identity)]
    [InlineData("/adopt-existing-identity=" + Identity)]
    [InlineData("adopt-existing-identity=" + Identity)]
    [InlineData("--environment=Development", "--print-target-identity")]
    [InlineData("--print-database-identity", "--x")]
    [InlineData("--ConnectionStrings__Platform=Host=db")]
    [InlineData(Identity)]
    public void AnArgumentThatIsNeitherAFlagNorAConfigurationKeyIsRefused(params string[] arguments)
    {
        var refusal = Assert.Throws<TargetUsageException>(() => TargetMigrationArguments.Parse(arguments, out _));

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

        var parsed = TargetMigrationArguments.Parse(arguments, out var hostArguments);

        Assert.Same(TargetMigrationArguments.None, parsed);
        Assert.Equal(arguments, hostArguments);
    }

    [Theory]
    [InlineData(TargetRuntimeMode.Web, "--restamp-database-marker", Identity)]
    [InlineData(TargetRuntimeMode.Web, "--restamp-database-marker=" + Identity)]
    [InlineData(TargetRuntimeMode.PromoteAdmin, "--print-database-identity")]
    [InlineData(TargetRuntimeMode.Worker, "--environment=Development", "--restamp-database-marker", Identity)]
    [InlineData(TargetRuntimeMode.Web, "--Restamp-Database-Marker", Identity)]
    [InlineData(TargetRuntimeMode.Web, "--RESTAMP-DATABASE-MARKER=" + Identity)]
    [InlineData(TargetRuntimeMode.Web, "/restamp-database-marker", Identity)]
    [InlineData(TargetRuntimeMode.Web, "/Restamp-Database-Marker=" + Identity)]
    [InlineData(TargetRuntimeMode.Web, "-print-database-identity")]
    [InlineData(TargetRuntimeMode.Web, "restamp-database-marker=" + Identity)]
    [InlineData(TargetRuntimeMode.PromoteAdmin, "Print-Database-Identity=true")]
    [InlineData(TargetRuntimeMode.CatalogBootstrap, "--force", "--restamp-database-marker", Identity)]
    [InlineData(TargetRuntimeMode.CatalogSync, "--force", "--restamp-database-marker", Identity)]
    [InlineData(TargetRuntimeMode.Jobs, "list", "--restamp-database-marker=" + Identity)]
    public void MigrateFlagsAreRefusedOutsideMigrate(TargetRuntimeMode mode, params string[] arguments)
    {
        var refusal = Assert.Throws<TargetUsageException>(() =>
            TargetMigrationArguments.RequireNoneOutsideMigrate(mode, arguments));

        Assert.EndsWith("applies only to migrate.", refusal.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Identity, refusal.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void MigrateFlagsAreAllowedInMigrateAndOtherArgumentsEverywhere()
    {
        TargetMigrationArguments.RequireNoneOutsideMigrate(
            TargetRuntimeMode.Migrate,
            ["--restamp-database-marker", Identity]);
        TargetMigrationArguments.RequireNoneOutsideMigrate(
            TargetRuntimeMode.Web,
            ["--environment=Development", "--urls", "http://127.0.0.1:0"]);

        // A bare value that only looks like a flag name is not a configuration key.
        TargetMigrationArguments.RequireNoneOutsideMigrate(
            TargetRuntimeMode.Web,
            ["--note", "restamp-database-marker", "/Logging:LogLevel:Default=Warning"]);
    }

    [Theory]
    [InlineData(TargetRuntimeMode.Web, TargetGuardPolicy.Web)]
    [InlineData(TargetRuntimeMode.Migrate, TargetGuardPolicy.Migrate)]
    [InlineData(TargetRuntimeMode.PromoteAdmin, TargetGuardPolicy.MarkedWriter)]
    [InlineData(TargetRuntimeMode.Worker, TargetGuardPolicy.Web)]
    [InlineData(TargetRuntimeMode.CatalogBootstrap, TargetGuardPolicy.MarkedWriter)]
    [InlineData(TargetRuntimeMode.CatalogSeedRefresh, null)]
    [InlineData(TargetRuntimeMode.CatalogSync, TargetGuardPolicy.MarkedWriter)]
    [InlineData(TargetRuntimeMode.Jobs, TargetGuardPolicy.MarkedWriter)]
    public void EveryModeHasAnExplicitGuardPolicy(TargetRuntimeMode mode, TargetGuardPolicy? expected)
    {
        Assert.Equal(expected, TargetDatabaseGuardModes.PolicyFor(mode));
    }

    [Fact]
    public void EveryDeclaredModeIsInThePolicyTable()
    {
        foreach (var mode in Enum.GetValues<TargetRuntimeMode>())
        {
            // Throws for a mode added without a policy.
            _ = TargetDatabaseGuardModes.PolicyFor(mode);
        }

        Assert.Throws<InvalidOperationException>(() =>
            TargetDatabaseGuardModes.PolicyFor((TargetRuntimeMode)int.MaxValue));
    }
}
