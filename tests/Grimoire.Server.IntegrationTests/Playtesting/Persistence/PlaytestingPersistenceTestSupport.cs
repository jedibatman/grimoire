using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.Database;
using Grimoire.Server.IntegrationTests.Diagnostics;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using NpgsqlTypes;

namespace Grimoire.Server.IntegrationTests.Playtesting.Persistence;

/// <summary>
/// The playtesting persistence PostgreSQL collection: one fixture container shared by the
/// rules shape, availability, reader, and context tests, each of which resets the database
/// first.
/// </summary>
[CollectionDefinition(Name)]
public sealed class PlaytestingPersistencePostgreSqlTestGroup : ICollectionFixture<PostgreSqlFixture>
{
    public const string Name = "playtesting-persistence-postgresql";
}

/// <summary>
/// Arrangements the playtesting persistence tests share. Every host here is the production
/// registration, in which the feature registers the rules shape step, so every test proves
/// the step as production runs it.
/// </summary>
internal static class PlaytestingPersistenceTestSupport
{
    public static readonly Guid OlderRuleset = Guid.Parse("c1000000-0000-4000-8000-000000000001");
    public static readonly Guid LatestRuleset = Guid.Parse("c1000000-0000-4000-8000-000000000002");
    public static readonly Guid FailedRuleset = Guid.Parse("c1000000-0000-4000-8000-000000000003");

    /// <summary>A text value only the seeded rows carry, so a test can prove no event repeats it.</summary>
    public const string SentinelTitle = "Sentinel Playtest Heading";

    public const string SentinelSourceUri = "https://rules.example.test/sentinel-rules.txt";

    /// <summary>Synthetic rule text only the seeded text rows carry, so a test can prove no event repeats it.</summary>
    public const string SentinelRuleBody = "Sentinel placeholder rule body";

    /// <summary>A synthetic example only the seeded text rows carry.</summary>
    public const string SentinelExample = "Example: Sentinel placeholder example";

    /// <summary>The production provider for <paramref name="mode"/>.</summary>
    public static ServiceProvider CreateServices(
        PostgreSqlFixture fixture,
        RuntimeMode mode,
        TestLogCollectorProvider? logs = null) =>
        ServerServices.Create(mode, fixture.ServerSettings(), logs);

    /// <summary>Runs the full production <c>migrate</c>.</summary>
    public static async Task MigrateAsync(
        PostgreSqlFixture fixture,
        CancellationToken cancellationToken,
        TestLogCollectorProvider? logs = null)
    {
        await using var services = CreateServices(fixture, RuntimeMode.Migrate, logs);
        await services
            .GetRequiredService<IPlatformMigrationRunner>()
            .RunAsync(MigrationArguments.None, cancellationToken);
    }

    /// <summary>
    /// A production provider for the guarded web-role one-shot mode, after its one-shot guard
    /// opened the readiness gate.
    /// </summary>
    public static async Task<ServiceProvider> CreateGuardedAsync(
        PostgreSqlFixture fixture,
        CancellationToken cancellationToken)
    {
        var services = CreateServices(fixture, RuntimeMode.PromoteAdmin);
        try
        {
            await services.GetRequiredService<OneShotGuard>().RunAsync(cancellationToken);
            return services;
        }
        catch
        {
            await services.DisposeAsync();
            throw;
        }
    }

    /// <summary>
    /// Rewrites the <paramref name="shape"/> shape-version row as the migration role: a null
    /// version deletes it, any other version replaces it.
    /// </summary>
    public static async Task SetShapeRowAsync(
        PostgreSqlFixture fixture,
        string shape,
        string? version,
        CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(fixture.MigratorConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            version is null
                ? "DELETE FROM grimoire_platform.shape_versions WHERE shape = @shape;"
                : """
                  INSERT INTO grimoire_platform.shape_versions (shape, manifest_version, stamped_at)
                  VALUES (@shape, @version, now())
                  ON CONFLICT (shape) DO UPDATE SET manifest_version = excluded.manifest_version;
                  """,
            connection);
        command.Parameters.AddWithValue("shape", NpgsqlDbType.Text, shape);
        if (version is not null)
        {
            command.Parameters.AddWithValue("version", NpgsqlDbType.Text, version);
        }

        Assert.Equal(1, await command.ExecuteNonQueryAsync(cancellationToken));
    }

    /// <summary>
    /// Three rulesets and their entries, as the migration role: an older completed one, the
    /// latest completed one, and a failed one ingested after both.
    /// </summary>
    public static Task InsertRulesetRowsAsync(PostgreSqlFixture fixture, CancellationToken cancellationToken) =>
        fixture.ExecuteMigratorAsync(
            $"""
            INSERT INTO public.mtg_rulesets (
                id, rules_version, effective_date, source_kind, source_uri, source_sha256, parser_version, status,
                rule_count, heading_count, error_summary, ingested_at, inserted_at, updated_at)
            VALUES
                ('{OlderRuleset}', 'rules-older', '2026-04-17', 'file', 'older-rules.txt', repeat('a', 64), 'structural-v1',
                 'completed', 3, 1, NULL, '2026-11-01 10:00:00', '2026-11-01 10:00:00', '2026-11-01 10:00:00'),
                ('{LatestRuleset}', 'rules-latest', '2026-11-14', 'url', '{SentinelSourceUri}', repeat('b', 64), 'structural-v1',
                 'completed', 5, 2, NULL, '2026-11-20 10:00:00', '2026-11-20 10:00:01', '2026-11-20 10:00:01'),
                ('{FailedRuleset}', 'rules-failed', NULL, 'file', 'failed-rules.txt', repeat('c', 64), 'structural-v1',
                 'failed', 0, 0, 'no_rule_entries', '2026-11-24 10:00:00', '2026-11-24 10:00:00', '2026-11-24 10:00:00');
            INSERT INTO public.mtg_rule_entries (
                id, ruleset_id, number, parent_number, title, depth, order_index, entry_digest, inserted_at, updated_at)
            VALUES
                ('c2000000-0000-4000-8000-000000000001', '{LatestRuleset}', '100', NULL, '{SentinelTitle}', 0, 0,
                 repeat('d', 64), '2026-11-20 10:00:01', '2026-11-20 10:00:01'),
                ('c2000000-0000-4000-8000-000000000002', '{LatestRuleset}', '100.1', '100', NULL, 1, 1,
                 repeat('e', 64), '2026-11-20 10:00:01', '2026-11-20 10:00:01'),
                ('c2000000-0000-4000-8000-000000000003', '{OlderRuleset}', '100', NULL, 'General', 0, 0,
                 repeat('f', 64), '2026-11-01 10:00:00', '2026-11-01 10:00:00');
            """,
            cancellationToken);

    /// <summary>
    /// Text rows for the latest ruleset's two entries, as the migration role, with synthetic
    /// placeholder text only.
    /// </summary>
    public static Task InsertRuleTextRowsAsync(PostgreSqlFixture fixture, CancellationToken cancellationToken) =>
        fixture.ExecuteMigratorAsync(
            $"""
            INSERT INTO public.mtg_rule_texts (id, ruleset_id, number, body, examples, inserted_at)
            VALUES
                ('c5000000-0000-4000-8000-000000000001', '{LatestRuleset}', '100', '{SentinelTitle}', '[]',
                 '2026-11-20 10:00:01'),
                ('c5000000-0000-4000-8000-000000000002', '{LatestRuleset}', '100.1', '{SentinelRuleBody}',
                 '["{SentinelExample}"]', '2026-11-20 10:00:01');
            """,
            cancellationToken);

    /// <summary>A digest of every row of the rule text table, read as the cluster administrator.</summary>
    public static Task<string> RuleTextRowDigestAsync(PostgreSqlFixture fixture, CancellationToken cancellationToken) =>
        fixture.ScalarAdminAsync<string>(
            "SELECT md5(coalesce(string_agg(t::text, ',' ORDER BY t.id), '')) FROM public.mtg_rule_texts AS t",
            cancellationToken);

    /// <summary>A digest of every row of the two ruleset tables, read as the cluster administrator.</summary>
    public static Task<string> RulesRowDigestAsync(PostgreSqlFixture fixture, CancellationToken cancellationToken) =>
        fixture.ScalarAdminAsync<string>(
            """
            SELECT md5(concat_ws('|',
                (SELECT coalesce(string_agg(t::text, ',' ORDER BY t.id), '') FROM public.mtg_rulesets AS t),
                (SELECT coalesce(string_agg(t::text, ',' ORDER BY t.id), '') FROM public.mtg_rule_entries AS t)))
            """,
            cancellationToken);

    /// <summary>Every fact in <paramref name="facts"/> the web role violates, in evaluation order.</summary>
    public static async Task<IReadOnlyList<string>> ViolationsAsync(
        PostgreSqlFixture fixture,
        IReadOnlyList<PrivilegeFact> facts,
        CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(fixture.MigratorConnectionString);
        await connection.OpenAsync(cancellationToken);
        var violations = new List<string>();
        foreach (var fact in facts)
        {
            await using var command = new NpgsqlCommand($"SELECT ({fact.ViolationSql})", connection);
            command.Parameters.AddWithValue("role", NpgsqlDbType.Name, PostgreSqlFixture.WebRole);
            if (await command.ExecuteScalarAsync(cancellationToken) is not false && !violations.Contains(fact.Violation))
            {
                violations.Add(fact.Violation);
            }
        }

        return violations;
    }

    /// <summary>
    /// The web role's effective privileges on <paramref name="table"/>, as
    /// <c>PRIVILEGE=True|False</c> pairs in a fixed order.
    /// </summary>
    public static Task<string> PrivilegesAsync(PostgreSqlFixture fixture, string table, CancellationToken cancellationToken) =>
        fixture.ScalarAdminAsync<string>(
            $"""
            SELECT string_agg(privilege || '=' || initcap(has_table_privilege('{PostgreSqlFixture.WebRole}', '{table}', privilege)::text), ',' ORDER BY ordinal)
            FROM unnest(ARRAY['SELECT', 'INSERT', 'UPDATE', 'DELETE', 'TRUNCATE', 'REFERENCES', 'TRIGGER']) WITH ORDINALITY AS p (privilege, ordinal)
            """,
            cancellationToken);

    /// <summary>No rules shape event carries a credential or connection fragment.</summary>
    public static void AssertNoCredentials(PostgreSqlFixture fixture, CapturedLogEntry entry)
    {
        var migrator = new NpgsqlConnectionStringBuilder(fixture.MigratorConnectionString);
        var web = new NpgsqlConnectionStringBuilder(fixture.WebConnectionString);
        foreach (var text in new[] { migrator.Password!, web.Password!, "Host=", "Password=", migrator.Host + ":" + migrator.Port })
        {
            Assert.DoesNotContain(text, entry.SearchableText, StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>No playtesting event carries a ruleset, entry, title, source, rule text, or example value from the rows.</summary>
    public static void AssertNoRowData(TestLogCollectorProvider logs)
    {
        string[] values =
        [
            SentinelTitle, SentinelSourceUri, "rules.example.test", OlderRuleset.ToString(), LatestRuleset.ToString(),
            FailedRuleset.ToString(), "rules-latest", SentinelRuleBody, SentinelExample, "Sentinel placeholder"
        ];
        Assert.All(
            logs.Entries.Where(static entry => entry.EventId.Id is >= 2100 and <= 2199),
            entry => Assert.All(values, value => Assert.DoesNotContain(value, entry.SearchableText, StringComparison.OrdinalIgnoreCase)));
    }
}
