using System.Text.Json;
using Grimoire.Server.Features.Operations.Internal.Persistence;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.IntegrationTests.Accounts;
using Grimoire.Server.IntegrationTests.Persistence;
using Grimoire.Server.OperationsSpikeHost;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Quartz;

namespace Grimoire.Server.IntegrationTests.Operations;

/// <summary>
/// Shared steps for the Quartz.NET entry spike (migrate-catalog-ingestion-operations
/// design Decision 2): a migrated target database, test job rows, the per-queue runner's
/// job and attempt triggers, and reads of the job store.
/// </summary>
internal static class OperationsSpikeDatabase
{
    public const string SpikeGroup = "spike";

    /// <summary>A fresh target database after a full <c>migrate</c>, which grants the web role.</summary>
    public static async Task ResetAndMigrateAsync(PostgreSqlFixture fixture, CancellationToken cancellationToken)
    {
        await fixture.ResetAsync(LegacySchemaVariant.Absent, cancellationToken);
        await fixture.MigrateAsync(cancellationToken);
    }

    /// <summary>Inserts an <c>available</c> job row, on <paramref name="transaction"/> when given.</summary>
    /// <summary>
    /// The Operations context as a web or command mode builds it: the production options
    /// on the given role's connection, behind the gate-aware interceptor with the gate open.
    /// </summary>
    public static OperationsDbContext CreateContext(string connectionString)
    {
        var options = new DbContextOptionsBuilder<OperationsDbContext>();
        OperationsDbContextOptions.Configure(options, connectionString);
        options.AddInterceptors(ReadOnlyCommandInterceptor.ForGate(OpenTestReadinessGate.Instance));
        return new OperationsDbContext(options.Options);
    }

    /// <summary>An available job row with the entity's own defaults.</summary>
    public static OperationsJob NewJob(string kind)
    {
        var now = DateTimeOffset.UtcNow;
        return new OperationsJob
        {
            Kind = kind,
            Queue = SpikeGroup,
            ArgsVersion = 1,
            InsertedAt = now,
            ScheduledAt = now
        };
    }

    public static async Task<long> InsertJobAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction? transaction,
        string kind,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO grimoire_operations.jobs
                (kind, queue, args, args_version, state, inserted_at, scheduled_at)
            VALUES (@kind, 'spike', '{}'::jsonb, 1, 'available', now(), now())
            RETURNING id
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("kind", kind);
        return (long)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    public static async Task<long> InsertJobAsync(
        string connectionString,
        string kind,
        CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        return await InsertJobAsync(connection, null, kind, cancellationToken);
    }

    public static async Task<JobRow?> ReadJobAsync(
        string connectionString,
        long jobId,
        CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            SELECT state, attempt, errors::text, attempted_by, fire_instance_id
            FROM grimoire_operations.jobs
            WHERE id = @id
            """,
            connection);
        command.Parameters.AddWithValue("id", jobId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        using var errors = JsonDocument.Parse(reader.GetString(2));
        return new JobRow(
            reader.GetString(0),
            reader.GetInt32(1),
            [.. errors.RootElement.EnumerateArray().Select(static error => error.GetProperty("error").GetString()!)],
            reader.IsDBNull(3) ? null : reader.GetString(3),
            reader.IsDBNull(4) ? null : reader.GetString(4));
    }

    /// <summary>Polls the job row until <paramref name="condition"/> holds.</summary>
    public static async Task<JobRow> WaitForJobAsync(
        string connectionString,
        long jobId,
        Func<JobRow, bool> condition,
        TimeSpan timeout,
        CancellationToken cancellationToken,
        Func<string>? diagnostics = null)
    {
        var deadline = DateTimeOffset.UtcNow + timeout;
        while (true)
        {
            var row = await ReadJobAsync(connectionString, jobId, cancellationToken);
            if (row is not null && condition(row))
            {
                return row;
            }

            if (DateTimeOffset.UtcNow > deadline)
            {
                throw new TimeoutException(
                    $"Job {jobId} did not reach the expected state within {timeout}; last row: {row}. {diagnostics?.Invoke()}");
            }

            await Task.Delay(TimeSpan.FromMilliseconds(100), cancellationToken);
        }
    }

    public static async Task<T> ScalarAsync<T>(
        string connectionString,
        string sql,
        CancellationToken cancellationToken,
        params (string Name, object Value)[] parameters)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        return await ScalarAsync<T>(connection, null, sql, cancellationToken, parameters);
    }

    public static async Task<T> ScalarAsync<T>(
        NpgsqlConnection connection,
        NpgsqlTransaction? transaction,
        string sql,
        CancellationToken cancellationToken,
        params (string Name, object Value)[] parameters)
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        return (T)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    public static async Task<List<string>> ReadLinesAsync(
        string connectionString,
        string sql,
        CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var lines = new List<string>();
        while (await reader.ReadAsync(cancellationToken))
        {
            lines.Add(reader.GetString(0));
        }

        return lines;
    }

    /// <summary>Counts stored triggers whose name matches the <c>LIKE</c> pattern.</summary>
    public static Task<long> CountTriggersAsync(
        string connectionString,
        string namePattern,
        CancellationToken cancellationToken)
    {
        return ScalarAsync<long>(
            connectionString,
            "SELECT count(*) FROM grimoire_operations.qrtz_triggers WHERE sched_name = 'grimoire' AND trigger_name LIKE @pattern",
            cancellationToken,
            ("pattern", namePattern));
    }

    /// <summary>The durable per-queue job of design Decision 5, running the spike's runner.</summary>
    public static IJobDetail QueueJob(string queue)
    {
        return JobBuilder.Create<SpikeQueuedJobRunner>()
            .WithIdentity(queue, SpikeGroup)
            .StoreDurably(true)
            .RequestRecovery(true)
            .Build();
    }

    /// <summary>The attempt trigger <c>job-{id}-{attempt}</c>, with <c>FireNow</c> misfire.</summary>
    public static ITrigger AttemptTrigger(
        IJobDetail job,
        long jobId,
        int attempt,
        TimeSpan timeout,
        DateTimeOffset startAt)
    {
        return TriggerBuilder.Create()
            .WithIdentity($"job-{jobId}-{attempt}", SpikeGroup)
            .ForJob(job)
            .StartAt(startAt)
            .WithSchedule(SimpleScheduleBuilder.Create()
                .WithMisfireInstruction(SimpleTriggerMisfireInstruction.FireNow))
            .UsingJobData(SpikeQueuedJobRunner.JobIdKey, jobId)
            .UsingJobData(SpikeQueuedJobRunner.AttemptKey, attempt)
            .UsingJobData(SpikeQueuedJobRunner.TimeoutMillisecondsKey, (int)timeout.TotalMilliseconds)
            .Build();
    }

    /// <summary>A durable counting job.</summary>
    public static IJobDetail CountingJob(string name, bool disallowConcurrentExecution = false)
    {
        return JobBuilder.Create<SpikeCountingJob>()
            .WithIdentity(name, SpikeGroup)
            .StoreDurably(true)
            .DisallowConcurrentExecution(disallowConcurrentExecution)
            .Build();
    }

    /// <summary>A one-shot trigger for <paramref name="job"/> at <paramref name="startAt"/>.</summary>
    public static ITrigger OneShot(IJobDetail job, string name, DateTimeOffset startAt)
    {
        return TriggerBuilder.Create()
            .WithIdentity(name, SpikeGroup)
            .ForJob(job)
            .StartAt(startAt)
            .WithSchedule(SimpleScheduleBuilder.Create()
                .WithMisfireInstruction(SimpleTriggerMisfireInstruction.FireNow))
            .Build();
    }
}

internal sealed record JobRow(
    string State,
    int Attempt,
    IReadOnlyList<string> Errors,
    string? AttemptedBy,
    string? FireInstanceId);
