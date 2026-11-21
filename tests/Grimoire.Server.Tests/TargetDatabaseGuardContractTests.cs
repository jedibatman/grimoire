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
            ["--print-target-identity", "--environment=Development"],
            out var hostArguments);

        Assert.True(parsed.PrintIdentity);
        Assert.Null(parsed.OptInIdentity);
        Assert.Equal(["--environment=Development"], hostArguments);
    }

    [Theory]
    [InlineData("--adopt-existing-identity")]
    [InlineData("--restamp-target-marker")]
    public void OptInTakesItsIdentitySeparatelyOrInline(string flag)
    {
        var separate = TargetMigrationArguments.Parse([flag, Identity, "--x=y"], out var separateHost);
        var inline = TargetMigrationArguments.Parse([$"{flag}={Identity}"], out var inlineHost);

        var expected = new TargetDatabaseIdentity("7311234567890123456", "grimoire_dev");
        Assert.Equal(expected, separate.OptInIdentity);
        Assert.Equal(expected, inline.OptInIdentity);
        Assert.Equal(["--x=y"], separateHost);
        Assert.Empty(inlineHost);
        Assert.Equal(flag == "--adopt-existing-identity", separate.AdoptExistingIdentity is not null);
        Assert.Equal(flag == "--restamp-target-marker", separate.RestampTargetMarker is not null);
    }

    [Theory]
    [InlineData("--adopt-existing-identity")]
    [InlineData("--adopt-existing-identity", "--environment=Development")]
    [InlineData("--adopt-existing-identity", "grimoire_dev")]
    [InlineData("--adopt-existing-identity", "abc:grimoire_dev")]
    [InlineData("--adopt-existing-identity", "123:")]
    [InlineData("--adopt-existing-identity=:grimoire_dev")]
    [InlineData("--print-target-identity=yes")]
    [InlineData("--print-target-identity", "--print-target-identity")]
    [InlineData("--print-target-identity", "--adopt-existing-identity", Identity)]
    [InlineData("--adopt-existing-identity", Identity, "--restamp-target-marker", Identity)]
    [InlineData("--restamp-target-marker", Identity, "--restamp-target-marker", Identity)]
    public void InvalidFlagCombinationsAndValuesFailClosed(params string[] arguments)
    {
        Assert.Throws<TargetUsageException>(() => TargetMigrationArguments.Parse(arguments, out _));
    }

    [Theory]
    [InlineData(TargetRuntimeMode.Web, "--adopt-existing-identity", Identity)]
    [InlineData(TargetRuntimeMode.Web, "--restamp-target-marker=" + Identity)]
    [InlineData(TargetRuntimeMode.PromoteAdmin, "--print-target-identity")]
    [InlineData(TargetRuntimeMode.InspectLegacyIdentity, "--environment=Development", "--adopt-existing-identity", Identity)]
    [InlineData(TargetRuntimeMode.Web, "--Adopt-Existing-Identity", Identity)]
    [InlineData(TargetRuntimeMode.Web, "--RESTAMP-TARGET-MARKER=" + Identity)]
    [InlineData(TargetRuntimeMode.Web, "/adopt-existing-identity", Identity)]
    [InlineData(TargetRuntimeMode.Web, "/Restamp-Target-Marker=" + Identity)]
    [InlineData(TargetRuntimeMode.Web, "-print-target-identity")]
    [InlineData(TargetRuntimeMode.Web, "adopt-existing-identity=" + Identity)]
    [InlineData(TargetRuntimeMode.PromoteAdmin, "Print-Target-Identity=true")]
    [InlineData(TargetRuntimeMode.CatalogBootstrap, "--force", "--adopt-existing-identity", Identity)]
    [InlineData(TargetRuntimeMode.CatalogSync, "--force", "--adopt-existing-identity", Identity)]
    [InlineData(TargetRuntimeMode.Jobs, "list", "--restamp-target-marker=" + Identity)]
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
            ["--adopt-existing-identity", Identity]);
        TargetMigrationArguments.RequireNoneOutsideMigrate(
            TargetRuntimeMode.Web,
            ["--environment=Development", "--urls", "http://127.0.0.1:0"]);

        // A bare value that only looks like a flag name is not a configuration key.
        TargetMigrationArguments.RequireNoneOutsideMigrate(
            TargetRuntimeMode.Web,
            ["--note", "adopt-existing-identity", "/Logging:LogLevel:Default=Warning"]);
    }

    [Theory]
    [InlineData(TargetRuntimeMode.Web, TargetGuardPolicy.Web)]
    [InlineData(TargetRuntimeMode.Migrate, TargetGuardPolicy.Migrate)]
    [InlineData(TargetRuntimeMode.InspectLegacyIdentity, null)]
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
