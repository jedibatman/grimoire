using Grimoire.Server.Features.Playtesting.Internal.Commands;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.IntegrationTests.Persistence;
using static Grimoire.Server.IntegrationTests.Playtesting.Commands.PlaytestCommandsTestSupport;

namespace Grimoire.Server.IntegrationTests.Playtesting.Commands;

/// <summary>
/// The <c>rules-ingest</c> and <c>banlist-ingest</c> mode delegates the composition root runs,
/// resolved from the production registrations of each mode: a usage error exits <c>2</c>
/// before the database guard runs, a database the guard refuses exits <c>3</c> and writes
/// nothing, and a migrated database is opened by the guard and stores the source.
/// </summary>
[Collection(PlaytestCommandsPostgreSqlTestGroup.Name)]
public sealed class PlaytestIngestModePostgreSqlTests(PostgreSqlFixture fixture)
{
    private const int DatabaseRefusedEvent = 1205;
    private const string BanlistFile = """{"format": "commander", "entries": [{"sourceName": "Missing Relic"}]}""";

    public static TheoryData<string> Modes() => ["rules", "banlist"];

    /// <summary>
    /// On an unmarked database a usage error exits <c>2</c> and names no value; the guard never
    /// runs (no database refusal is logged), so the database dump is unchanged.
    /// </summary>
    [Theory]
    [MemberData(nameof(Modes))]
    public async Task AUsageErrorExitsTwoBeforeTheGuardRuns(string mode)
    {
        await fixture.ResetAsync(Cancellation);
        await using var host = await CreateHostAsync(mode);
        var before = await fixture.DumpDatabaseAsync(Cancellation);

        var run = await RunAsync(host, mode, "--file", "secret-one.txt", "--file", "secret-two.txt");

        Assert.Equal(PlaytestIngestExitCodes.Invalid, run.ExitCode);
        Assert.StartsWith(mode == "rules" ? RulesIngestArguments.Command : BanlistIngestArguments.Command, run.ErrorOutput, StringComparison.Ordinal);
        Assert.DoesNotContain("secret", run.ErrorOutput, StringComparison.Ordinal);
        Assert.Empty(Events(host.Logs, DatabaseRefusedEvent));
        Assert.Equal(before, await fixture.DumpDatabaseAsync(Cancellation));
    }

    /// <summary>
    /// On an unmarked database a valid request is refused by the guard: exit <c>3</c>, the
    /// guard's database refusal and the command's <c>unavailable</c> refusal logged, no Catalog
    /// lookup, and the database dump unchanged.
    /// </summary>
    [Theory]
    [MemberData(nameof(Modes))]
    public async Task AValidRequestOnAnUnmarkedDatabaseExitsThreeAndWritesNothing(string mode)
    {
        await fixture.ResetAsync(Cancellation);
        await using var host = await CreateHostAsync(mode);
        var name = WriteSource(host, mode);
        var before = await fixture.DumpDatabaseAsync(Cancellation);

        var run = await RunAsync(host, mode, "--file", name);

        Assert.Equal(PlaytestIngestExitCodes.Unavailable, run.ExitCode);
        Assert.Empty(run.Output);
        Assert.Contains("database guard refused", run.ErrorOutput, StringComparison.Ordinal);
        Assert.Equal("marker_missing", Assert.Single(Events(host.Logs, DatabaseRefusedEvent)).Properties["reason"]);
        var refused = Assert.Single(Events(host.Logs, mode == "rules" ? 2182 : 2184));
        Assert.Equal("unavailable", refused.Properties["reason"]);
        Assert.Empty(host.Names.Calls);
        Assert.Equal(before, await fixture.DumpDatabaseAsync(Cancellation));
    }

    /// <summary>
    /// On a migrated database whose write gate nothing has opened, the mode's own guard run
    /// opens it, and the source is stored with exit <c>0</c>.
    /// </summary>
    [Theory]
    [MemberData(nameof(Modes))]
    public async Task AValidRequestOnAMigratedDatabaseIsGuardedAndStored(string mode)
    {
        await ResetAndMigrateAsync(fixture);
        await using var host = await CreateHostAsync(mode);
        var name = WriteSource(host, mode);

        var run = await RunAsync(host, mode, "--file", name);

        Assert.Equal(PlaytestIngestExitCodes.Completed, run.ExitCode);
        Assert.Empty(run.ErrorOutput);
        Assert.Empty(Events(host.Logs, DatabaseRefusedEvent));
        Assert.Equal(
            mode == "rules" ? new long[] { 1, 5, 5, 0, 0 } : new long[] { 0, 0, 0, 1, 1 },
            await CountsAsync(fixture));
        Assert.Single(Events(host.Logs, mode == "rules" ? 2180 : 2183));
    }

    /// <summary>The production provider of the mode, with the write gate left closed.</summary>
    private Task<PlaytestCommandHost> CreateHostAsync(string mode) =>
        PlaytestCommandHost.CreateAsync(
            fixture,
            mode: mode == "rules" ? RuntimeMode.RulesIngest : RuntimeMode.BanlistIngest,
            guarded: false);

    private static string WriteSource(PlaytestCommandHost host, string mode)
    {
        var name = mode == "rules" ? "rules.txt" : "banlist.json";
        host.WriteImport(name, mode == "rules" ? RulesFixture : BanlistFile);
        return name;
    }

    private static Task<CommandRun> RunAsync(PlaytestCommandHost host, string mode, params string[] arguments) =>
        mode == "rules" ? host.RulesModeAsync(arguments) : host.BanlistModeAsync(arguments);
}
