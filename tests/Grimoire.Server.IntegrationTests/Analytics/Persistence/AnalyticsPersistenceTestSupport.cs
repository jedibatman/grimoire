using Grimoire.Server.Features.Analytics.Internal.Persistence;
using Grimoire.Server.Features.Contracts;
using Grimoire.Server.Features.Decks.Internal.Persistence;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.Database;
using Grimoire.Server.IntegrationTests.Diagnostics;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;

namespace Grimoire.Server.IntegrationTests.Analytics.Persistence;

/// <summary>
/// The analytics persistence PostgreSQL collection: one fixture container shared by the
/// shape, gate, lock, and context tests, each of which resets the database first.
/// </summary>
[CollectionDefinition(Name)]
public sealed class AnalyticsPersistencePostgreSqlTestGroup : ICollectionFixture<PostgreSqlFixture>
{
    public const string Name = "analytics-persistence-postgresql";
}

/// <summary>
/// Arrangements the analytics persistence tests share. Every host here registers the
/// analytics persistence itself, so the tests hold whether or not the feature module does.
/// </summary>
internal static class AnalyticsPersistenceTestSupport
{
    public static readonly Guid Owner = Guid.Parse("a0000000-0000-4000-8000-000000000001");
    public static readonly Guid Snapshot = Guid.Parse("a1000000-0000-4000-8000-000000000001");

    /// <summary>A text value only the seeded rows carry, so a test can prove no event repeats it.</summary>
    public const string SentinelName = "Sentinel Analytics Card";

    public const string SentinelNotes = "sentinel analytics notes";

    /// <summary>The provider for <paramref name="mode"/> with the analytics persistence registered.</summary>
    public static ServiceProvider CreateServices(
        PostgreSqlFixture fixture,
        RuntimeMode mode,
        TestLogCollectorProvider? logs = null) =>
        ServerServices.Create(
            mode,
            fixture.ServerSettings(),
            logs,
            configure: static services => services.AddAnalyticsPersistence());

    /// <summary>Runs the full <c>migrate</c> with the analytics step registered.</summary>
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
    /// Runs the full <c>migrate</c> with the analytics step registered and the deck shape step
    /// removed. The deck step checks <c>users</c> on every run and runs first, so only without
    /// it can the analytics step's own create-time check on <c>users</c> be observed.
    /// </summary>
    public static async Task MigrateWithoutDeckStepAsync(
        PostgreSqlFixture fixture,
        CancellationToken cancellationToken,
        TestLogCollectorProvider? logs = null)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(fixture.ServerSettings()).Build();
        var services = new ServiceCollection();
        if (logs is null)
        {
            services.AddLogging();
        }
        else
        {
            services.AddLogging(logging => logging.AddProvider(logs));
        }

        services.AddSingleton<IConfiguration>(configuration);
        services.AddSingleton<IHostApplicationLifetime, ApplicationLifetime>();
        services.AddAnalyticsPersistence();
        services.AddPersistence(configuration, RuntimeMode.Migrate);
        services.AddFeatureModules();
        var deckStep = services.Single(static descriptor => descriptor.ImplementationType == typeof(DeckShapeStep));
        services.Remove(deckStep);

        await using var provider = services.BuildServiceProvider(validateScopes: true);
        await provider
            .GetRequiredService<IPlatformMigrationRunner>()
            .RunAsync(MigrationArguments.None, cancellationToken);
    }

    /// <summary>
    /// A provider for the guarded web-role one-shot mode with the analytics persistence
    /// registered, after its one-shot guard opened the readiness gate.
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
    /// Rewrites the <c>analytics</c> shape-version row as the migration role: a null version
    /// deletes it, any other version replaces it.
    /// </summary>
    public static async Task SetAnalyticsRowAsync(PostgreSqlFixture fixture, string? version, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(fixture.MigratorConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            version is null
                ? "DELETE FROM grimoire_platform.shape_versions WHERE shape = 'analytics';"
                : """
                  INSERT INTO grimoire_platform.shape_versions (shape, manifest_version, stamped_at)
                  VALUES ('analytics', @version, now())
                  ON CONFLICT (shape) DO UPDATE SET manifest_version = excluded.manifest_version;
                  """,
            connection);
        if (version is not null)
        {
            command.Parameters.AddWithValue("version", NpgsqlDbType.Text, version);
        }

        Assert.Equal(1, await command.ExecuteNonQueryAsync(cancellationToken));
    }

    /// <summary>One owner with one snapshot holding two positions, and one product event.</summary>
    public static Task InsertAnalyticsRowsAsync(PostgreSqlFixture fixture, CancellationToken cancellationToken) =>
        fixture.ExecuteMigratorAsync(
            $"""
            INSERT INTO public.users (id, email, confirmed_at, inserted_at, updated_at)
            VALUES ('{Owner}', 'analytics-owner@example.test', now(), now(), now());
            INSERT INTO public.collection_value_snapshots (
                id, snapshot_date, capture_source, total_value_usd, total_copies, unique_cards, priced_groups,
                missing_finish_groups, missing_price_groups, user_id, inserted_at, updated_at)
            VALUES ('{Snapshot}', '2026-11-20', 'collection_create', 12.3400, 5, 2, 1, 0, 1, '{Owner}',
                    '2026-11-20 10:00:00', '2026-11-20 10:05:00');
            INSERT INTO public.collection_value_snapshot_positions (
                id, position_key, game, name, set_code, collector_number, catalog_print_id, finish, condition, notes,
                copy_count, valuation_status, unit_price_usd, estimated_value_usd, snapshot_id, inserted_at)
            VALUES
                ('a2000000-0000-4000-8000-000000000001', repeat('a', 64), 'mtg', '{SentinelName}', 'lea', '161',
                 'a3000000-0000-4000-8000-000000000001', 'nonfoil', 'near_mint', '{SentinelNotes}', 4, 'priced',
                 3.0850, 12.3400, '{Snapshot}', '2026-11-20 10:05:00'),
                ('a2000000-0000-4000-8000-000000000002', repeat('b', 64), 'mtg', 'Second Card', NULL, NULL,
                 NULL, 'foil', 'played', NULL, 1, 'missing_price', NULL, NULL, '{Snapshot}', '2026-11-20 10:05:00');
            INSERT INTO public.product_events (
                id, event_name, surface, device_class, acquisition_context, value_intent, metadata, user_id, inserted_at)
            VALUES ('a4000000-0000-4000-8000-000000000001', 'collection_card_created', 'card_form', 'desktop',
                    'single_card', NULL, jsonb_build_object('quantity', 4), '{Owner}', '2026-11-20 10:05:00');
            """,
            cancellationToken);

    /// <summary>A digest of every row of the three analytics tables, read as the cluster administrator.</summary>
    public static Task<string> AnalyticsRowDigestAsync(PostgreSqlFixture fixture, CancellationToken cancellationToken) =>
        fixture.ScalarAdminAsync<string>(
            """
            SELECT md5(concat_ws('|',
                (SELECT coalesce(string_agg(t::text, ',' ORDER BY t.id), '') FROM public.collection_value_snapshots AS t),
                (SELECT coalesce(string_agg(t::text, ',' ORDER BY t.id), '') FROM public.collection_value_snapshot_positions AS t),
                (SELECT coalesce(string_agg(t::text, ',' ORDER BY t.id), '') FROM public.product_events AS t)))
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

    /// <summary>No analytics event carries a credential or connection fragment.</summary>
    public static void AssertNoCredentials(PostgreSqlFixture fixture, CapturedLogEntry entry)
    {
        var migrator = new NpgsqlConnectionStringBuilder(fixture.MigratorConnectionString);
        var web = new NpgsqlConnectionStringBuilder(fixture.WebConnectionString);
        foreach (var text in new[] { migrator.Password!, web.Password!, "Host=", "Password=", migrator.Host + ":" + migrator.Port })
        {
            Assert.DoesNotContain(text, entry.SearchableText, StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>No analytics event carries an owner, snapshot, card, or note value from the rows.</summary>
    public static void AssertNoRowData(TestLogCollectorProvider logs)
    {
        string[] values = [SentinelName, SentinelNotes, Owner.ToString(), Snapshot.ToString(), "analytics-owner@example.test"];
        Assert.All(
            logs.Entries.Where(static entry => entry.EventId.Id is >= 2000 and <= 2099),
            entry => Assert.All(values, value => Assert.DoesNotContain(value, entry.SearchableText, StringComparison.OrdinalIgnoreCase)));
    }
}
