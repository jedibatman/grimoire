using Grimoire.Server.Features.Decks.Internal.Persistence;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.Database;
using Grimoire.Server.IntegrationTests.Diagnostics;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Grimoire.Server.IntegrationTests.Playtesting.Persistence;

/// <summary>
/// What the production registration of the rules shape step changes, through the app's own
/// service collection and <c>migrate</c> with no test registration at all: the web role's
/// exact grants on the four tables after a fresh run, a second run that changes nothing, and
/// the runner's own fact choice with the deck step's rules exception.
/// </summary>
[Collection(PlaytestingPersistencePostgreSqlTestGroup.Name)]
public sealed class RulesShapeRegistrationPostgreSqlTests(PostgreSqlFixture fixture)
{
    /// <summary>
    /// The web role's table grants on the four tables, from their access lists: exactly
    /// <c>SELECT</c> and <c>INSERT</c> on each, the banlist <c>SELECT</c> from the deck step and
    /// every other entry from the rules step's one list.
    /// </summary>
    private const string FourEntryGrants =
        "grimoire_web:mtg_banlist_entries:INSERT,grimoire_web:mtg_banlist_entries:SELECT," +
        "grimoire_web:mtg_banlist_snapshots:INSERT,grimoire_web:mtg_banlist_snapshots:SELECT," +
        "grimoire_web:mtg_rule_entries:INSERT,grimoire_web:mtg_rule_entries:SELECT," +
        "grimoire_web:mtg_rulesets:INSERT,grimoire_web:mtg_rulesets:SELECT";

    /// <summary>
    /// Every table-level grant on the four tables to a role other than their owner, PUBLIC
    /// included, as <c>grantee:table:privilege</c>.
    /// </summary>
    private const string TableGrantsSql = """
        SELECT coalesce(string_agg(grantee || ':' || relname || ':' || privilege_type, ',' ORDER BY grantee, relname, privilege_type), '')
        FROM (
            SELECT CASE WHEN acl.grantee = 0 THEN 'PUBLIC' ELSE pg_catalog.pg_get_userbyid(acl.grantee) END AS grantee,
                   relation.relname,
                   acl.privilege_type
            FROM pg_catalog.pg_class AS relation
            JOIN pg_catalog.pg_namespace AS namespace ON namespace.oid = relation.relnamespace
            CROSS JOIN LATERAL pg_catalog.aclexplode(relation.relacl) AS acl
            WHERE namespace.nspname = 'public'
              AND relation.relname IN ('mtg_rulesets', 'mtg_rule_entries', 'mtg_banlist_snapshots', 'mtg_banlist_entries')
              AND acl.grantee <> relation.relowner) AS grants
        """;

    /// <summary>Column-level grants on the four tables, which no step makes.</summary>
    private const string ColumnGrantsSql = """
        SELECT count(*)
        FROM pg_catalog.pg_attribute AS attribute
        JOIN pg_catalog.pg_class AS relation ON relation.oid = attribute.attrelid
        JOIN pg_catalog.pg_namespace AS namespace ON namespace.oid = relation.relnamespace
        WHERE namespace.nspname = 'public'
          AND relation.relname IN ('mtg_rulesets', 'mtg_rule_entries', 'mtg_banlist_snapshots', 'mtg_banlist_entries')
          AND attribute.attacl IS NOT NULL
        """;

    private const string RulesRowSql =
        "SELECT manifest_version || '@' || stamped_at::text FROM grimoire_platform.shape_versions WHERE shape = 'rules'";

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    /// <summary>
    /// A fresh <c>migrate</c> creates the two ruleset tables, records the <c>rules</c> row, and
    /// leaves the web role exactly the four-entry list on top of the deck step's banlist
    /// <c>SELECT</c>, with no column grant and no grant to PUBLIC, and the runner's whole fact
    /// check passes. A second run verifies, writes no row, and changes no grant.
    /// </summary>
    [Fact]
    public async Task AFreshMigrateGrantsExactlyTheFourEntryListAndASecondChangesNothing()
    {
        await fixture.ResetAsync(Cancellation);
        using var createLogs = new TestLogCollectorProvider();

        await fixture.MigrateAsync(Cancellation, logs: createLogs);

        Assert.Single(createLogs.Entries, static entry => entry.EventId.Id == 2170);
        Assert.True(await fixture.ScalarAdminAsync<bool>(
            "SELECT to_regclass('public.mtg_rulesets') IS NOT NULL AND to_regclass('public.mtg_rule_entries') IS NOT NULL",
            Cancellation));
        var row = await fixture.ScalarAdminAsync<string>(RulesRowSql, Cancellation);
        Assert.StartsWith("v1@", row, StringComparison.Ordinal);
        Assert.Equal(FourEntryGrants, await fixture.ScalarAdminAsync<string>(TableGrantsSql, Cancellation));
        Assert.Equal(0L, await fixture.ScalarAdminAsync<long>(ColumnGrantsSql, Cancellation));
        Assert.Empty(await ProductionViolationsAsync());
        var security = await fixture.CaptureSecuritySnapshotAsync(Cancellation);

        using var verifyLogs = new TestLogCollectorProvider();
        await fixture.MigrateAsync(Cancellation, logs: verifyLogs);

        Assert.Single(verifyLogs.Entries, static entry => entry.EventId.Id == 2171);
        Assert.DoesNotContain(verifyLogs.Entries, static entry => entry.EventId.Id is 2170 or 2172 or 2173);
        Assert.Equal(row, await fixture.ScalarAdminAsync<string>(RulesRowSql, Cancellation));
        Assert.Equal(FourEntryGrants, await fixture.ScalarAdminAsync<string>(TableGrantsSql, Cancellation));
        Assert.Equal(security, await fixture.CaptureSecuritySnapshotAsync(Cancellation));
    }

    public static TheoryData<string, string> ListEntries() => new()
    {
        { $"REVOKE INSERT ON TABLE public.mtg_rulesets FROM {PostgreSqlFixture.WebRole};", DeckShapeStep.LacksRulesetGrantViolation },
        { $"REVOKE SELECT ON TABLE public.mtg_rule_entries FROM {PostgreSqlFixture.WebRole};", DeckShapeStep.LacksRulesetGrantViolation },
        { $"REVOKE INSERT ON TABLE public.mtg_banlist_snapshots FROM {PostgreSqlFixture.WebRole};", DeckShapeStep.LacksBanlistInsertViolation },
        { $"REVOKE INSERT ON TABLE public.mtg_banlist_entries FROM {PostgreSqlFixture.WebRole};", DeckShapeStep.LacksBanlistInsertViolation }
    };

    /// <summary>
    /// The production runner chooses the deck step's rules-step facts, because the real step is
    /// registered: a missing entry of the four-entry list, the banlist <c>INSERT</c> included, is
    /// the one violation of the whole fact check, and the next <c>migrate</c> restores it.
    /// </summary>
    [Theory]
    [MemberData(nameof(ListEntries))]
    public async Task TheProductionFactCheckRequiresEachEntryOfTheList(string revokeSql, string violation)
    {
        await fixture.ResetAsync(Cancellation);
        await fixture.MigrateAsync(Cancellation);
        await fixture.ExecuteAdminAsync(revokeSql, Cancellation);

        Assert.Equal([violation], await ProductionViolationsAsync());

        await fixture.MigrateAsync(Cancellation);
        Assert.Empty(await ProductionViolationsAsync());
        Assert.Equal(FourEntryGrants, await fixture.ScalarAdminAsync<string>(TableGrantsSql, Cancellation));
    }

    /// <summary>
    /// The deck facts the production runner evaluates are the rules-step set: they require the
    /// banlist <c>INSERT</c> and no longer forbid it.
    /// </summary>
    [Fact]
    public async Task TheProductionRunnerChoosesTheDeckRulesException()
    {
        await using var services = ServerServices.Create(RuntimeMode.Migrate, fixture.ServerSettings());
        var runner = (PlatformMigrationRunner)services.GetRequiredService<IPlatformMigrationRunner>();
        var deck = Assert.Single(runner.Steps, static step => step is DeckShapeStep);

        var facts = runner.StepPrivilegeFacts([deck]);

        Assert.Equal(
            deck.PrivilegeFactsFor(new HashSet<int> { MigrationStepOrder.DeckShape, MigrationStepOrder.RulesShape }),
            facts);
        Assert.DoesNotContain(facts, static fact => fact.Violation == DeckShapeStep.BanlistInsertViolation);
        Assert.Equal(2, facts.Count(static fact => fact.Violation == DeckShapeStep.LacksBanlistInsertViolation));
        Assert.Equal(2, facts.Count(static fact => fact.Violation == DeckShapeStep.LacksRulesetGrantViolation));
    }

    /// <summary>Every platform and step fact the production runner evaluates that the web role violates.</summary>
    private async Task<IReadOnlyList<string>> ProductionViolationsAsync()
    {
        await using var services = ServerServices.Create(RuntimeMode.Migrate, fixture.ServerSettings());
        var runner = (PlatformMigrationRunner)services.GetRequiredService<IPlatformMigrationRunner>();
        await using var connection = new NpgsqlConnection(fixture.MigratorConnectionString);
        await connection.OpenAsync(Cancellation);
        return await runner.FindViolationsAsync(connection, null, PostgreSqlFixture.WebRole, runner.Steps, Cancellation);
    }
}
