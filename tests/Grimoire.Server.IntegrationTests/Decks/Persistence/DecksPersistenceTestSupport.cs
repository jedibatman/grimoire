using System.Collections.Concurrent;
using System.Data.Common;
using System.Text;
using Grimoire.Server.Features.Decks.Internal.Persistence;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.Database;
using Grimoire.Server.IntegrationTests.Diagnostics;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using NpgsqlTypes;

namespace Grimoire.Server.IntegrationTests.Decks.Persistence;

/// <summary>
/// The deck persistence PostgreSQL collection: one fixture container shared by the shape,
/// availability, and banlist reader tests, each of which resets the database first.
/// </summary>
[CollectionDefinition(Name)]
public sealed class DecksPersistencePostgreSqlTestGroup : ICollectionFixture<PostgreSqlFixture>
{
    public const string Name = "decks-persistence-postgresql";
}

/// <summary>Arrangements the deck persistence tests share.</summary>
internal static class DecksPersistenceTestSupport
{
    public const string RulesetsTable = "public.mtg_rulesets";
    public const string RuleEntriesTable = "public.mtg_rule_entries";

    private static readonly Lazy<string> BanlistsSql = new(static () =>
        File.ReadAllText(PostgreSqlFixture.FixturePath("decks", "banlists.sql"), Encoding.UTF8));

    /// <summary>
    /// Loads the catalog read fixture and then the banlist fixture as the migration role, into
    /// a database <c>migrate</c> has given the catalog and deck shapes.
    /// </summary>
    public static async Task LoadBanlistsAsync(PostgreSqlFixture fixture, CancellationToken cancellationToken)
    {
        await fixture.LoadCatalogDataAsync(cancellationToken);
        await fixture.ExecuteMigratorAsync(BanlistsSql.Value, cancellationToken);
    }

    /// <summary>
    /// Rewrites the <c>decks</c> shape-version row as the migration role: a null version
    /// deletes it, any other version replaces it.
    /// </summary>
    public static async Task SetDecksRowAsync(PostgreSqlFixture fixture, string? version, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(fixture.MigratorConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            version is null
                ? "DELETE FROM grimoire_platform.shape_versions WHERE shape = 'decks';"
                : """
                  INSERT INTO grimoire_platform.shape_versions (shape, manifest_version, stamped_at)
                  VALUES ('decks', @version, now())
                  ON CONFLICT (shape) DO UPDATE SET manifest_version = excluded.manifest_version;
                  """,
            connection);
        if (version is not null)
        {
            command.Parameters.AddWithValue("version", NpgsqlDbType.Text, version);
        }

        Assert.Equal(1, await command.ExecuteNonQueryAsync(cancellationToken));
    }

    /// <summary>
    /// Runs the full <c>migrate</c> with <paramref name="rulesStep"/> registered beside the
    /// production steps, and the two ruleset tables registered as owned, as the Commander
    /// rules shape step will be.
    /// </summary>
    public static async Task MigrateWithRulesStepAsync(
        PostgreSqlFixture fixture,
        TestRulesShapeStep rulesStep,
        CancellationToken cancellationToken,
        TestLogCollectorProvider? logs = null)
    {
        await using var services = ServerServices.Create(
            RuntimeMode.Migrate,
            fixture.ServerSettings(),
            logs,
            configure: services =>
            {
                services.AddSingleton<IMigrationStep>(rulesStep);
                services.AddSingleton(new OwnedTable("public", "mtg_rulesets"));
                services.AddSingleton(new OwnedTable("public", "mtg_rule_entries"));
            });
        await services
            .GetRequiredService<IPlatformMigrationRunner>()
            .RunAsync(MigrationArguments.None, cancellationToken);
    }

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

    /// <summary>A digest of every row of the five deck tables, read as the cluster administrator.</summary>
    public static Task<string> DeckRowDigestAsync(PostgreSqlFixture fixture, CancellationToken cancellationToken) =>
        fixture.ScalarAdminAsync<string>(
            """
            SELECT md5(concat_ws('|',
                (SELECT coalesce(string_agg(t::text, ',' ORDER BY t.id), '') FROM public.decks AS t),
                (SELECT coalesce(string_agg(t::text, ',' ORDER BY t.id), '') FROM public.deck_entries AS t),
                (SELECT coalesce(string_agg(t::text, ',' ORDER BY t.id), '') FROM public.deck_commanders AS t),
                (SELECT coalesce(string_agg(t::text, ',' ORDER BY t.id), '') FROM public.mtg_banlist_snapshots AS t),
                (SELECT coalesce(string_agg(t::text, ',' ORDER BY t.id), '') FROM public.mtg_banlist_entries AS t)))
            """,
            cancellationToken);

    /// <summary>The credential and connection fragments no deck event may carry.</summary>
    public static string[] ForbiddenLogText(PostgreSqlFixture fixture)
    {
        var migrator = new NpgsqlConnectionStringBuilder(fixture.MigratorConnectionString);
        var web = new NpgsqlConnectionStringBuilder(fixture.WebConnectionString);
        return [migrator.Password!, web.Password!, "Host=", "Password=", migrator.Host + ":" + migrator.Port];
    }

    public static void AssertNoCredentials(PostgreSqlFixture fixture, CapturedLogEntry entry)
    {
        foreach (var text in ForbiddenLogText(fixture))
        {
            Assert.DoesNotContain(text, entry.SearchableText, StringComparison.OrdinalIgnoreCase);
        }
    }
}

/// <summary>
/// A stand-in for the Commander rules shape step at <see cref="MigrationStepOrder.RulesShape"/>:
/// it creates the two ruleset tables and grants the web role <paramref name="grants"/>, by
/// default the step's four-entry list.
/// </summary>
internal sealed class TestRulesShapeStep(IReadOnlyList<string>? grants = null) : IMigrationStep
{
    public static IReadOnlyList<string> FourEntryList { get; } =
    [
        $"GRANT SELECT, INSERT ON TABLE {DecksPersistenceTestSupport.RulesetsTable} TO {{0}}",
        $"GRANT SELECT, INSERT ON TABLE {DecksPersistenceTestSupport.RuleEntriesTable} TO {{0}}",
        $"GRANT INSERT ON TABLE {DeckShape.BanlistSnapshots} TO {{0}}",
        $"GRANT INSERT ON TABLE {DeckShape.BanlistEntries} TO {{0}}"
    ];

    public int Order => MigrationStepOrder.RulesShape;

    public IReadOnlyList<PrivilegeFact> PrivilegeFacts { get; } = [];

    public Task PreflightAsync(MigrationRun run, CancellationToken cancellationToken) => Task.CompletedTask;

    public async Task RunAsync(MigrationRun run, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);

        await using var command = new NpgsqlCommand(
            """
            CREATE TABLE IF NOT EXISTS public.mtg_rulesets (id uuid PRIMARY KEY);
            CREATE TABLE IF NOT EXISTS public.mtg_rule_entries (
                id uuid PRIMARY KEY,
                ruleset_id uuid NOT NULL REFERENCES public.mtg_rulesets (id) ON DELETE CASCADE);
            """,
            run.LockConnection);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public IReadOnlyList<string> GrantStatements(string quotedWebRole) =>
    [
        $"REVOKE ALL ON TABLE {DecksPersistenceTestSupport.RulesetsTable}, {DecksPersistenceTestSupport.RuleEntriesTable} FROM {quotedWebRole}",
        .. (grants ?? FourEntryList).Select(grant => string.Format(System.Globalization.CultureInfo.InvariantCulture, grant, quotedWebRole))
    ];
}

/// <summary>A Decks context factory over the web role whose contexts record each command's text.</summary>
internal sealed class RecordingDecksContextFactory(string connectionString) : IDbContextFactory<DecksDbContext>
{
    private readonly ConcurrentQueue<string> _statements = new();

    public IReadOnlyList<string> Statements => [.. _statements];

    public DecksDbContext CreateDbContext()
    {
        var builder = new DbContextOptionsBuilder<DecksDbContext>();
        DecksDbContextOptions.Configure(builder, connectionString);
        builder.AddInterceptors(ReadOnlyCommandInterceptor.Instance, new RecordingInterceptor(_statements));
        return new DecksDbContext(builder.Options);
    }

    private sealed class RecordingInterceptor(ConcurrentQueue<string> statements) : DbCommandInterceptor
    {
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            statements.Enqueue(command.CommandText);
            return ValueTask.FromResult(result);
        }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            statements.Enqueue(command.CommandText);
            return ValueTask.FromResult(result);
        }

        public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<object> result,
            CancellationToken cancellationToken = default)
        {
            statements.Enqueue(command.CommandText);
            return ValueTask.FromResult(result);
        }
    }
}
