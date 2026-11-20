using System.Text.Json;
using Grimoire.Server.IntegrationTests.Persistence;
using Npgsql;

namespace Grimoire.Server.IntegrationTests.Operations;

/// <summary>A job row as the suite reads it.</summary>
internal sealed record TestJobRow(
    long Id,
    string Kind,
    string State,
    int Attempt,
    int MaxAttempts,
    IReadOnlyList<string> Errors,
    IReadOnlyList<DateTimeOffset> ErrorTimes,
    DateTimeOffset ScheduledAt,
    DateTimeOffset? AttemptedAt,
    string? AttemptedBy,
    string? FireInstanceId);

/// <summary>
/// The suite's database steps: the business-effect and audit tables in schema
/// <c>ops_test</c>, and reads of the job record and the Quartz.NET store.
/// </summary>
internal static class OperationsTestDatabase
{
    public const string FinalStates = "('completed', 'cancelled', 'discarded')";

    /// <summary>Creates <c>ops_test.effects</c> and <c>ops_test.audits</c> and grants the web role.</summary>
    public static Task CreateAsync(PostgreSqlFixture fixture, CancellationToken cancellationToken)
    {
        return ExecuteAsync(
            fixture.TargetAdminConnectionString,
            $"""
            CREATE SCHEMA ops_test;
            CREATE TABLE ops_test.effects (
                job_id bigint NOT NULL,
                kind text NOT NULL,
                attempt integer NOT NULL,
                node text NOT NULL,
                label text NOT NULL);
            CREATE TABLE ops_test.audits (
                id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
                job_id bigint REFERENCES grimoire_operations.jobs (id) ON DELETE SET NULL,
                label text NOT NULL);
            GRANT USAGE ON SCHEMA ops_test TO {PostgreSqlFixture.TargetWeb};
            GRANT SELECT, INSERT ON ops_test.effects, ops_test.audits TO {PostgreSqlFixture.TargetWeb};
            """,
            cancellationToken);
    }

    public static async Task InsertEffectAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction? transaction,
        TestJobCall call,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            "INSERT INTO ops_test.effects (job_id, kind, attempt, node, label) VALUES (@job, @kind, @attempt, @node, @label)",
            connection,
            transaction);
        command.Parameters.AddWithValue("job", call.JobId);
        command.Parameters.AddWithValue("kind", call.Kind);
        command.Parameters.AddWithValue("attempt", call.Attempt);
        command.Parameters.AddWithValue("node", call.Node);
        command.Parameters.AddWithValue("label", call.Label);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public static Task<long> EffectCountAsync(PostgreSqlFixture fixture, long jobId, CancellationToken cancellationToken) =>
        ScalarAsync<long>(fixture, "SELECT count(*) FROM ops_test.effects WHERE job_id = @id", cancellationToken, ("id", jobId));

    public static Task<long> EffectCountAsync(PostgreSqlFixture fixture, string label, CancellationToken cancellationToken) =>
        ScalarAsync<long>(fixture, "SELECT count(*) FROM ops_test.effects WHERE label = @label", cancellationToken, ("label", label));

    public static async Task<IReadOnlyList<string>> EffectNodesAsync(PostgreSqlFixture fixture, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(fixture.TargetAdminConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand("SELECT DISTINCT node FROM ops_test.effects ORDER BY node", connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var nodes = new List<string>();
        while (await reader.ReadAsync(cancellationToken))
        {
            nodes.Add(reader.GetString(0));
        }

        return nodes;
    }

    public static Task<long> JobCountAsync(PostgreSqlFixture fixture, CancellationToken cancellationToken, string? kind = null) =>
        kind is null
            ? ScalarAsync<long>(fixture, "SELECT count(*) FROM grimoire_operations.jobs", cancellationToken)
            : ScalarAsync<long>(fixture, "SELECT count(*) FROM grimoire_operations.jobs WHERE kind = @kind", cancellationToken, ("kind", kind));

    public static async Task<IReadOnlyList<long>> JobIdsAsync(PostgreSqlFixture fixture, string kind, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(fixture.TargetAdminConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand("SELECT id FROM grimoire_operations.jobs WHERE kind = @kind ORDER BY id", connection);
        command.Parameters.AddWithValue("kind", kind);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var ids = new List<long>();
        while (await reader.ReadAsync(cancellationToken))
        {
            ids.Add(reader.GetInt64(0));
        }

        return ids;
    }

    public static async Task<TestJobRow?> ReadJobAsync(PostgreSqlFixture fixture, long jobId, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(fixture.TargetAdminConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            SELECT id, kind, state, attempt, max_attempts, errors::text, scheduled_at, attempted_at,
                   attempted_by, fire_instance_id
            FROM grimoire_operations.jobs WHERE id = @id
            """,
            connection);
        command.Parameters.AddWithValue("id", jobId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        using var errors = JsonDocument.Parse(reader.GetString(5));
        var entries = errors.RootElement.EnumerateArray().ToList();
        return new TestJobRow(
            reader.GetInt64(0),
            reader.GetString(1),
            reader.GetString(2),
            reader.GetInt32(3),
            reader.GetInt32(4),
            [.. entries.Select(static entry => entry.GetProperty("error").GetString()!)],
            [.. entries.Select(static entry => entry.GetProperty("at").GetDateTimeOffset())],
            reader.GetFieldValue<DateTimeOffset>(6),
            reader.IsDBNull(7) ? null : reader.GetFieldValue<DateTimeOffset>(7),
            reader.IsDBNull(8) ? null : reader.GetString(8),
            reader.IsDBNull(9) ? null : reader.GetString(9));
    }

    /// <summary>The job's attempt triggers and fired entries, by name.</summary>
    public static async Task<IReadOnlyList<string>> AttemptTriggersAsync(PostgreSqlFixture fixture, long jobId, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(fixture.TargetAdminConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            SELECT 'trigger:' || trigger_name FROM grimoire_operations.qrtz_triggers
            WHERE sched_name = 'grimoire' AND trigger_group = 'jobs' AND trigger_name LIKE @pattern
            UNION ALL
            SELECT 'fired:' || trigger_name FROM grimoire_operations.qrtz_fired_triggers
            WHERE sched_name = 'grimoire' AND trigger_group = 'jobs' AND trigger_name LIKE @pattern
            ORDER BY 1
            """,
            connection);
        command.Parameters.AddWithValue("pattern", $"job-{jobId}-%");
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var names = new List<string>();
        while (await reader.ReadAsync(cancellationToken))
        {
            names.Add(reader.GetString(0));
        }

        return names;
    }

    /// <summary>Pending Quartz recovery triggers and fired entries in group <c>RECOVERING_JOBS</c>.</summary>
    public static Task<long> RecoveryTriggerCountAsync(PostgreSqlFixture fixture, CancellationToken cancellationToken) =>
        ScalarAsync<long>(
            fixture,
            """
            SELECT (SELECT count(*) FROM grimoire_operations.qrtz_triggers
                    WHERE sched_name = 'grimoire' AND trigger_group = 'RECOVERING_JOBS')
                 + (SELECT count(*) FROM grimoire_operations.qrtz_fired_triggers
                    WHERE sched_name = 'grimoire' AND trigger_group = 'RECOVERING_JOBS')
            """,
            cancellationToken);

    public static async Task<T> ScalarAsync<T>(
        PostgreSqlFixture fixture,
        string sql,
        CancellationToken cancellationToken,
        params (string Name, object Value)[] parameters)
    {
        await using var connection = new NpgsqlConnection(fixture.TargetAdminConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        return (T)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    public static async Task ExecuteAsync(
        string connectionString,
        string sql,
        CancellationToken cancellationToken,
        params (string Name, object Value)[] parameters)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
