using Grimoire.Server.Features.Decks.Internal.Persistence;
using Grimoire.Server.IntegrationTests.Persistence;
using Npgsql;
using static Grimoire.Server.IntegrationTests.Decks.Persistence.DecksPersistenceTestSupport;

namespace Grimoire.Server.IntegrationTests.Decks.Persistence;

/// <summary>
/// The deck fact check's Commander rules exception through the production <c>migrate</c>,
/// with the real rules shape step the playtesting feature registers at
/// <c>MigrationStepOrder.RulesShape</c>: the check passes on exactly that step's four-entry
/// grant list and fails on an extra privilege, by object class. Without that step, which a
/// test takes back out of the production registrations, no ruleset table is evaluated and the
/// banlist tables stay read-only. A missing entry is proven by the playtesting registration
/// tests.
/// </summary>
[Collection(DecksPersistencePostgreSqlTestGroup.Name)]
public sealed class DeckRulesStepPostgreSqlTests(PostgreSqlFixture fixture)
{
    private const string BanlistReadAndInsert =
        "SELECT=True,INSERT=True,UPDATE=False,DELETE=False,TRUNCATE=False,REFERENCES=False,TRIGGER=False";

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private const string BanlistReadOnly =
        "SELECT=True,INSERT=False,UPDATE=False,DELETE=False,TRUNCATE=False,REFERENCES=False,TRIGGER=False";

    /// <summary>
    /// With no rules step registered the ruleset tables do not exist and <c>migrate</c> still
    /// passes: no fact names them. The web role holds only <c>SELECT</c> on both banlist
    /// tables, so PostgreSQL refuses its banlist inserts and no row changes.
    /// </summary>
    [Fact]
    public async Task WithoutTheRulesStepNoRulesetTableIsEvaluated()
    {
        await fixture.ResetAsync(Cancellation);

        await MigrateWithoutRulesStepAsync(fixture, Cancellation);

        Assert.True(await fixture.ScalarAdminAsync<bool>(
            "SELECT to_regclass('public.mtg_rulesets') IS NULL AND to_regclass('public.mtg_rule_entries') IS NULL",
            Cancellation));
        foreach (var table in DeckShape.BanlistTables)
        {
            Assert.Equal(BanlistReadOnly, await PrivilegesAsync(fixture, table, Cancellation));
        }

        var digest = await DeckRowDigestAsync(fixture, Cancellation);
        await using var connection = new NpgsqlConnection(fixture.WebConnectionString);
        await connection.OpenAsync(Cancellation);
        foreach (var sql in new[]
                 {
                     """
                     INSERT INTO public.mtg_banlist_snapshots (id, format, source_kind, source_uri, source_version,
                         source_sha256, status, ingested_at, inserted_at, updated_at)
                     VALUES ('b9000000-0000-4000-8000-000000000001', 'commander', 'manual', 'manual', 'v', 'sha',
                         'completed', now(), now(), now())
                     """,
                     """
                     INSERT INTO public.mtg_banlist_entries (id, banlist_snapshot_id, format, source_name,
                         normalized_name, restriction_kind, resolution_status, inserted_at, updated_at)
                     VALUES ('b9000000-0000-4000-8000-000000000002', 'b9000000-0000-4000-8000-000000000001',
                         'commander', 'Sol Ring', 'sol ring', 'banned', 'unresolved', now(), now())
                     """
                 })
        {
            var denied = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(connection, sql));
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, denied.SqlState);
        }

        Assert.Equal(digest, await DeckRowDigestAsync(fixture, Cancellation));
    }

    public static TheoryData<string> BanlistInsertGrants() => new()
    {
        "GRANT INSERT ON TABLE public.mtg_banlist_entries TO PUBLIC;",
        "GRANT INSERT ON TABLE public.mtg_banlist_snapshots TO PUBLIC;",
        "GRANT INSERT (source_name) ON TABLE public.mtg_banlist_entries TO PUBLIC;"
    };

    /// <summary>
    /// With no rules step registered, a banlist <c>INSERT</c> grant, table or column level,
    /// fails the check by object class and rolls the grants back.
    /// </summary>
    [Theory]
    [MemberData(nameof(BanlistInsertGrants))]
    public async Task ABanlistInsertFailsTheCheckWithoutTheRulesStep(string tamperSql)
    {
        await fixture.ResetAsync(Cancellation);
        await MigrateWithoutRulesStepAsync(fixture, Cancellation);
        await fixture.ExecuteAdminAsync(tamperSql, Cancellation);
        var before = await fixture.CaptureSecuritySnapshotAsync(Cancellation);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            MigrateWithoutRulesStepAsync(fixture, Cancellation));

        Assert.Contains(DeckShapeStep.BanlistInsertViolation, exception.Message, StringComparison.Ordinal);
        Assert.Equal(before, await fixture.CaptureSecuritySnapshotAsync(Cancellation));
    }

    /// <summary>
    /// With the rules step and its four-entry list the check passes, and the web role holds
    /// exactly <c>SELECT</c> and <c>INSERT</c> on both ruleset and both banlist tables.
    /// </summary>
    [Fact]
    public async Task TheRulesStepWithItsFourEntryListPasses()
    {
        await fixture.ResetAsync(Cancellation);

        await fixture.MigrateAsync(Cancellation);

        foreach (var table in new[] { DeckShapeStep.RulesetsTable, DeckShapeStep.RuleEntriesTable, DeckShape.BanlistSnapshots, DeckShape.BanlistEntries })
        {
            Assert.Equal(BanlistReadAndInsert, await PrivilegesAsync(fixture, table, Cancellation));
        }

        // A second run converges on the same privileges.
        await fixture.MigrateAsync(Cancellation);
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
        await fixture.MigrateAsync(Cancellation);
        await fixture.ExecuteAdminAsync(tamperSql, Cancellation);
        var before = await fixture.CaptureSecuritySnapshotAsync(Cancellation);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.MigrateAsync(Cancellation));

        Assert.Contains(violation, exception.Message, StringComparison.Ordinal);
        Assert.Equal(before, await fixture.CaptureSecuritySnapshotAsync(Cancellation));
    }

    private static async Task ExecuteAsync(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(Cancellation);
    }
}
