using Grimoire.Server.Features.Decks.Internal.Persistence;
using Grimoire.Server.IntegrationTests.Persistence;
using Npgsql;
using static Grimoire.Server.IntegrationTests.Decks.Persistence.DecksPersistenceTestSupport;

namespace Grimoire.Server.IntegrationTests.Decks.Persistence;

/// <summary>
/// Both sides of the deck fact check's Commander rules exception, through the production
/// <c>migrate</c>: without a step at <c>MigrationStepOrder.RulesShape</c> no ruleset table
/// is evaluated and the banlist tables stay read-only; with a test-registered step there the
/// check requires exactly that step's four-entry grant list and fails on a missing entry or
/// an extra privilege, by object class.
/// </summary>
[Collection(DecksPersistencePostgreSqlTestGroup.Name)]
public sealed class DeckRulesStepPostgreSqlTests(PostgreSqlFixture fixture)
{
    private const string BanlistReadAndInsert =
        "SELECT=True,INSERT=True,UPDATE=False,DELETE=False,TRUNCATE=False,REFERENCES=False,TRIGGER=False";

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    /// <summary>
    /// With no rules step registered the ruleset tables do not exist, and <c>migrate</c>
    /// still passes: no fact names them, so none is evaluated against a missing relation.
    /// </summary>
    [Fact]
    public async Task WithoutTheRulesStepNoRulesetTableIsEvaluated()
    {
        await fixture.ResetAsync(Cancellation);

        await fixture.MigrateAsync(Cancellation);

        Assert.True(await fixture.ScalarAdminAsync<bool>(
            "SELECT to_regclass('public.mtg_rulesets') IS NULL AND to_regclass('public.mtg_rule_entries') IS NULL",
            Cancellation));
        foreach (var table in DeckShape.BanlistTables)
        {
            Assert.Equal(
                "SELECT=True,INSERT=False,UPDATE=False,DELETE=False,TRUNCATE=False,REFERENCES=False,TRIGGER=False",
                await PrivilegesAsync(fixture, table, Cancellation));
        }
    }

    /// <summary>
    /// With the rules step and its four-entry list the check passes, and the web role holds
    /// exactly <c>SELECT</c> and <c>INSERT</c> on both ruleset and both banlist tables.
    /// </summary>
    [Fact]
    public async Task TheRulesStepWithItsFourEntryListPasses()
    {
        await fixture.ResetAsync(Cancellation);

        await MigrateWithRulesStepAsync(fixture, new TestRulesShapeStep(), Cancellation);

        foreach (var table in new[] { RulesetsTable, RuleEntriesTable, DeckShape.BanlistSnapshots, DeckShape.BanlistEntries })
        {
            Assert.Equal(BanlistReadAndInsert, await PrivilegesAsync(fixture, table, Cancellation));
        }

        // A second run converges on the same privileges.
        await MigrateWithRulesStepAsync(fixture, new TestRulesShapeStep(), Cancellation);
        Assert.Equal(BanlistReadAndInsert, await PrivilegesAsync(fixture, DeckShape.BanlistEntries, Cancellation));

        // The web role may insert banlist rows now, and still may not change or delete them.
        await fixture.LoadCatalogDataAsync(Cancellation);
        await using var connection = new NpgsqlConnection(fixture.WebConnectionString);
        await connection.OpenAsync(Cancellation);
        await ExecuteAsync(
            connection,
            """
            INSERT INTO public.mtg_banlist_snapshots (id, format, source_kind, source_uri, source_version, source_sha256,
                status, ingested_at, inserted_at, updated_at)
            VALUES ('b9000000-0000-4000-8000-000000000001', 'commander', 'manual', 'manual', 'v', 'sha', 'completed',
                now(), now(), now());
            INSERT INTO public.mtg_banlist_entries (id, banlist_snapshot_id, format, source_name, normalized_name,
                restriction_kind, oracle_card_id, resolution_status, inserted_at, updated_at)
            VALUES ('b9000000-0000-4000-8000-000000000002', 'b9000000-0000-4000-8000-000000000001', 'commander',
                'Probe Card', 'probe card', 'banned', NULL, 'unresolved', now(), now());
            """);
        var digest = await DeckRowDigestAsync(fixture, Cancellation);
        foreach (var sql in new[]
                 {
                     "UPDATE public.mtg_banlist_snapshots SET status = 'failed'",
                     "DELETE FROM public.mtg_banlist_snapshots",
                     "UPDATE public.mtg_banlist_entries SET restriction_kind = 'restricted'",
                     "DELETE FROM public.mtg_banlist_entries"
                 })
        {
            var denied = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(connection, sql));
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, denied.SqlState);
            Assert.Equal(digest, await DeckRowDigestAsync(fixture, Cancellation));
        }

        Assert.Equal(1L, await fixture.ScalarAdminAsync<long>(
            "SELECT count(*) FROM public.mtg_banlist_entries WHERE id = 'b9000000-0000-4000-8000-000000000002' AND restriction_kind = 'banned'",
            Cancellation));
    }

    public static TheoryData<string, string> ExtraPrivileges() => new()
    {
        { "GRANT UPDATE ON TABLE public.mtg_rule_entries TO PUBLIC;", DeckShapeStep.RulesetTableExtraViolation },
        { "GRANT DELETE ON TABLE public.mtg_rulesets TO PUBLIC;", DeckShapeStep.RulesetTableExtraViolation },
        { "GRANT TRUNCATE ON TABLE public.mtg_rule_entries TO PUBLIC;", DeckShapeStep.RulesetTableExtraViolation },
        { "GRANT DELETE ON TABLE public.mtg_banlist_entries TO PUBLIC;", DeckShapeStep.BanlistUpdateOrDeleteViolation },
        { "GRANT UPDATE ON TABLE public.mtg_banlist_snapshots TO PUBLIC;", DeckShapeStep.BanlistUpdateOrDeleteViolation },
        { "GRANT TRUNCATE ON TABLE public.deck_entries TO PUBLIC;", DeckShapeStep.DeckTableExtraViolation }
    };

    /// <summary>
    /// With the rules step registered, an extra privilege on a ruleset, banlist, or deck table
    /// fails the check by object class and rolls the grants back.
    /// </summary>
    [Theory]
    [MemberData(nameof(ExtraPrivileges))]
    public async Task AnExtraPrivilegeFailsTheCheckWithTheRulesStep(string tamperSql, string violation)
    {
        await fixture.ResetAsync(Cancellation);
        await MigrateWithRulesStepAsync(fixture, new TestRulesShapeStep(), Cancellation);
        await fixture.ExecuteAdminAsync(tamperSql, Cancellation);
        var before = await fixture.CaptureSecuritySnapshotAsync(Cancellation);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            MigrateWithRulesStepAsync(fixture, new TestRulesShapeStep(), Cancellation));

        Assert.Contains(violation, exception.Message, StringComparison.Ordinal);
        Assert.Equal(before, await fixture.CaptureSecuritySnapshotAsync(Cancellation));
    }

    public static TheoryData<int, string> MissingEntries() => new()
    {
        { 0, DeckShapeStep.LacksRulesetGrantViolation },
        { 1, DeckShapeStep.LacksRulesetGrantViolation },
        { 2, DeckShapeStep.LacksBanlistInsertViolation },
        { 3, DeckShapeStep.LacksBanlistInsertViolation }
    };

    /// <summary>
    /// A rules step whose grant list misses one of its four entries fails the check by object
    /// class, and the failed run rolls its grants back.
    /// </summary>
    [Theory]
    [MemberData(nameof(MissingEntries))]
    public async Task AMissingEntryFailsTheCheck(int omitted, string violation)
    {
        await fixture.ResetAsync(Cancellation);
        await fixture.MigrateAsync(Cancellation);
        var grants = TestRulesShapeStep.FourEntryList.Where((_, index) => index != omitted).ToArray();

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            MigrateWithRulesStepAsync(fixture, new TestRulesShapeStep(grants), Cancellation));

        Assert.Contains(violation, exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(DeckShapeStep.BanlistInsertViolation, exception.Message, StringComparison.Ordinal);
        foreach (var table in DeckShape.BanlistTables)
        {
            Assert.Equal(
                "SELECT=True,INSERT=False,UPDATE=False,DELETE=False,TRUNCATE=False,REFERENCES=False,TRIGGER=False",
                await PrivilegesAsync(fixture, table, Cancellation));
        }

        // The step created its tables, but every grant of the failed run was rolled back.
        foreach (var table in new[] { RulesetsTable, RuleEntriesTable })
        {
            Assert.Equal(
                "SELECT=False,INSERT=False,UPDATE=False,DELETE=False,TRUNCATE=False,REFERENCES=False,TRIGGER=False",
                await PrivilegesAsync(fixture, table, Cancellation));
        }
    }

    private static async Task ExecuteAsync(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(Cancellation);
    }
}
