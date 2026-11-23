using Grimoire.Server.Features.Catalog.Internal.Jobs;
using Grimoire.Server.Features.Operations.Internal.Retention;
using Grimoire.Server.IntegrationTests.Persistence;

namespace Grimoire.Server.IntegrationTests.Catalog.Admin;

/// <summary>Job rows and queries the administrator transport and command tests share.</summary>
internal static class CatalogAdminTestSupport
{
    public const string SnapshotArgs = """{"source_kind":"snapshot","force":false}""";

    /// <summary>Inserts one job row in <paramref name="state"/>, inserted two hours ago, and returns its id.</summary>
    public static Task<long> InsertJobAsync(PostgreSqlFixture fixture, string kind, string state, CancellationToken cancellationToken)
    {
        var queue = kind switch
        {
            CatalogJobKinds.RefreshKind => CatalogJobKinds.RefreshQueue,
            CatalogJobKinds.PricingRefreshKind => CatalogJobKinds.PricingRefreshQueue,
            JobPruneHandler.Kind => JobPruneHandler.Queue,
            _ => CatalogJobKinds.SignalQueue
        };
        var args = kind == CatalogJobKinds.RefreshKind ? SnapshotArgs : "{}";
        var available = state == "available";
        var attempted = available ? "NULL" : "now() - interval '1 hour'";
        var discardedAt = state == "discarded" ? "now() - interval '30 minutes'" : "NULL";
        return fixture.ScalarTargetAdminAsync<long>(
            $"""
            INSERT INTO grimoire_operations.jobs
                (kind, queue, args, args_version, state, attempt, max_attempts, errors, inserted_at, scheduled_at,
                 attempted_at, discarded_at)
            VALUES ('{kind}', '{queue}', '{args}'::jsonb, 1, '{state}', {(available ? 0 : 1)}, 1,
                    '[]'::jsonb, now() - interval '2 hours', now() - interval '2 hours', {attempted}, {discardedAt})
            RETURNING id;
            """,
            cancellationToken);
    }

    public static Task<long> RefreshJobCountAsync(PostgreSqlFixture fixture, CancellationToken cancellationToken) =>
        fixture.ScalarTargetAdminAsync<long>(
            $"SELECT count(*) FROM grimoire_operations.jobs WHERE kind = '{CatalogJobKinds.RefreshKind}'",
            cancellationToken);

    /// <summary>The whole job row as JSON, so a test can prove an action left it unchanged.</summary>
    public static Task<string> RowAsync(PostgreSqlFixture fixture, long id, CancellationToken cancellationToken) =>
        fixture.ScalarTargetAdminAsync<string>(
            $"SELECT row_to_json(job)::text FROM grimoire_operations.jobs AS job WHERE id = {id}",
            cancellationToken);

    public static Task<long> PricingJobCountAsync(PostgreSqlFixture fixture, CancellationToken cancellationToken) =>
        fixture.ScalarTargetAdminAsync<long>(
            $"SELECT count(*) FROM grimoire_operations.jobs WHERE kind = '{CatalogJobKinds.PricingRefreshKind}'",
            cancellationToken);

    public static Task<string> ArgsAsync(PostgreSqlFixture fixture, long id, CancellationToken cancellationToken) =>
        fixture.ScalarTargetAdminAsync<string>($"SELECT args::text FROM grimoire_operations.jobs WHERE id = {id}", cancellationToken);
}
