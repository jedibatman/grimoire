using System.Text.Json;
using Grimoire.Server.Features.Analytics.Internal.Capture;
using Grimoire.Server.Features.Analytics.Internal.Jobs;
using Grimoire.Server.Features.Analytics.Internal.Persistence;
using Grimoire.Server.Features.Analytics.Internal.Rules;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Collection.Contracts;
using Grimoire.Server.Features.Collection.Internal.Mutation;
using Grimoire.Server.Features.Operations.Contracts;
using Grimoire.Server.Infrastructure.Diagnostics;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.Database;
using Grimoire.Server.IntegrationTests.Collection;
using Grimoire.Server.IntegrationTests.Diagnostics;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Npgsql;

namespace Grimoire.Server.IntegrationTests.Analytics.Capture;

/// <summary>
/// The analytics capture PostgreSQL collection: one fixture container shared by the capture,
/// subscriber, retry, and redaction tests, each of which resets the database first.
/// </summary>
[CollectionDefinition(Name)]
public sealed class AnalyticsCapturePostgreSqlTestGroup : ICollectionFixture<PostgreSqlFixture>
{
    public const string Name = "analytics-capture-postgresql";
}

/// <summary>One stored snapshot header.</summary>
internal sealed record StoredSnapshot(
    Guid Id,
    DateOnly SnapshotDate,
    string CaptureSource,
    decimal TotalValueUsd,
    int TotalCopies,
    int UniqueCards,
    int PricedGroups,
    int MissingFinishGroups,
    int MissingPriceGroups,
    DateTime InsertedAt,
    DateTime UpdatedAt);

/// <summary>One stored snapshot position, without its random identifier.</summary>
internal sealed record StoredPosition(
    string PositionKey,
    string Game,
    string Name,
    string? SetCode,
    string? CollectorNumber,
    Guid? CatalogPrintId,
    string Finish,
    string Condition,
    string? Notes,
    int CopyCount,
    string ValuationStatus,
    decimal? UnitPriceUsd,
    decimal? EstimatedValueUsd,
    DateTime InsertedAt);

/// <summary>One stored retry job, as the database holds it.</summary>
internal sealed record StoredRetryJob(long Id, string State, int Attempt, string Queue, string Args, string? UniqueKey, int MaxAttempts);

/// <summary>Reads the analytics rows and the retry jobs as the administrator, bypassing every view.</summary>
internal static class AnalyticsCaptureRows
{
    public static async Task<StoredSnapshot?> SnapshotAsync(
        PostgreSqlFixture fixture,
        Guid owner,
        DateOnly snapshotDate,
        CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(fixture.AdminConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            SELECT id, snapshot_date, capture_source, total_value_usd, total_copies, unique_cards, priced_groups,
                   missing_finish_groups, missing_price_groups, inserted_at, updated_at
            FROM public.collection_value_snapshots
            WHERE user_id = @owner AND snapshot_date = @date
            """,
            connection);
        command.Parameters.AddWithValue("owner", owner);
        command.Parameters.AddWithValue("date", NpgsqlTypes.NpgsqlDbType.Date, snapshotDate);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        return new StoredSnapshot(
            reader.GetGuid(0),
            reader.GetFieldValue<DateOnly>(1),
            reader.GetString(2),
            reader.GetDecimal(3),
            reader.GetInt32(4),
            reader.GetInt32(5),
            reader.GetInt32(6),
            reader.GetInt32(7),
            reader.GetInt32(8),
            reader.GetDateTime(9),
            reader.GetDateTime(10));
    }

    /// <summary>The owner's positions for the date, by position key.</summary>
    public static async Task<IReadOnlyList<StoredPosition>> PositionsAsync(
        PostgreSqlFixture fixture,
        Guid owner,
        DateOnly snapshotDate,
        CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(fixture.AdminConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            SELECT p.position_key, p.game, p.name, p.set_code, p.collector_number, p.catalog_print_id, p.finish,
                   p.condition, p.notes, p.copy_count, p.valuation_status, p.unit_price_usd, p.estimated_value_usd,
                   p.inserted_at
            FROM public.collection_value_snapshot_positions AS p
            JOIN public.collection_value_snapshots AS s ON s.id = p.snapshot_id
            WHERE s.user_id = @owner AND s.snapshot_date = @date
            ORDER BY p.position_key COLLATE "C"
            """,
            connection);
        command.Parameters.AddWithValue("owner", owner);
        command.Parameters.AddWithValue("date", NpgsqlTypes.NpgsqlDbType.Date, snapshotDate);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var positions = new List<StoredPosition>();
        while (await reader.ReadAsync(cancellationToken))
        {
            positions.Add(new StoredPosition(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.IsDBNull(3) ? null : reader.GetString(3),
                reader.IsDBNull(4) ? null : reader.GetString(4),
                reader.IsDBNull(5) ? null : reader.GetGuid(5),
                reader.GetString(6),
                reader.GetString(7),
                reader.IsDBNull(8) ? null : reader.GetString(8),
                reader.GetInt32(9),
                reader.GetString(10),
                reader.IsDBNull(11) ? null : reader.GetDecimal(11),
                reader.IsDBNull(12) ? null : reader.GetDecimal(12),
                reader.GetDateTime(13)));
        }

        return positions;
    }

    public static async Task<long> CountAsync(PostgreSqlFixture fixture, string table, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(fixture.AdminConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand($"SELECT count(*) FROM {table}", connection);
        return (long)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    public static async Task<IReadOnlyList<StoredRetryJob>> RetryJobsAsync(PostgreSqlFixture fixture, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(fixture.AdminConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            SELECT id, state, attempt, queue, args::text, unique_key, max_attempts
            FROM grimoire_operations.jobs WHERE kind = @kind ORDER BY id
            """,
            connection);
        command.Parameters.AddWithValue("kind", AnalyticsSnapshotCaptureJobs.KindName);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var jobs = new List<StoredRetryJob>();
        while (await reader.ReadAsync(cancellationToken))
        {
            jobs.Add(new StoredRetryJob(
                reader.GetInt64(0),
                reader.GetString(1),
                reader.GetInt32(2),
                reader.GetString(3),
                reader.GetString(4),
                reader.IsDBNull(5) ? null : reader.GetString(5),
                reader.GetInt32(6)));
        }

        return jobs;
    }

    /// <summary>Waits until at least <paramref name="count"/> backends wait on an analytics owner lock.</summary>
    public static async Task WaitForCaptureLockWaitersAsync(PostgreSqlFixture fixture, int count, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(TimeSpan.FromSeconds(60));
        var sql = $"""
            SELECT count(DISTINCT l.pid)
            FROM pg_catalog.pg_locks AS l
            WHERE l.locktype = 'advisory' AND NOT l.granted
              AND l.classid = {AnalyticsLocks.Namespace} AND l.objsubid = 2
              AND l.database = (SELECT d.oid FROM pg_catalog.pg_database AS d WHERE d.datname = pg_catalog.current_database())
            """;
        while (true)
        {
            await using var connection = new NpgsqlConnection(fixture.AdminConnectionString);
            await connection.OpenAsync(limit.Token);
            await using var command = new NpgsqlCommand(sql, connection);
            if ((long)(await command.ExecuteScalarAsync(limit.Token))! >= count)
            {
                return;
            }

            await Task.Delay(25, limit.Token);
        }
    }

    /// <summary>Whether any captured log line names <paramref name="owner"/> in any common form.</summary>
    public static bool AnyLogNames(TestLogCollectorProvider logs, Guid owner)
    {
        var forms = new[] { owner.ToString("D"), owner.ToString("N"), owner.ToString("D").ToUpperInvariant() };
        return logs.Entries.Any(entry => forms.Any(form => entry.SearchableText.Contains(form, StringComparison.OrdinalIgnoreCase)));
    }
}

/// <summary>
/// Capture fault points a test scripts once each, optionally for one owner. The first matching
/// script runs and is used up; an unscripted point does nothing.
/// </summary>
internal sealed class ScriptedCaptureFaults : IAnalyticsCaptureFaults
{
    private readonly Lock _gate = new();
    private readonly List<(AnalyticsCaptureFaultPoint Point, Guid? Owner, Func<CancellationToken, ValueTask> Action)> _scripts = [];

    public void Once(AnalyticsCaptureFaultPoint point, Func<CancellationToken, ValueTask> action, Guid? owner = null)
    {
        lock (_gate)
        {
            _scripts.Add((point, owner, action));
        }
    }

    public void ThrowOnce(AnalyticsCaptureFaultPoint point, Guid? owner = null) =>
        Once(point, static _ => ValueTask.FromException(new InvalidOperationException("injected capture fault")), owner);

    /// <summary>Holds the next capture reaching <paramref name="point"/> until the returned gate opens.</summary>
    public FaultGate HoldOnce(AnalyticsCaptureFaultPoint point, Guid? owner = null)
    {
        var gate = new FaultGate();
        Once(
            point,
            async cancellationToken =>
            {
                gate.Reached.TrySetResult();
                await gate.Release.Task.WaitAsync(cancellationToken);
            },
            owner);
        return gate;
    }

    public ValueTask AtAsync(AnalyticsCaptureFaultPoint point, Guid ownerId, CancellationToken cancellationToken)
    {
        Func<CancellationToken, ValueTask>? action = null;
        lock (_gate)
        {
            var index = _scripts.FindIndex(script => script.Point == point && (script.Owner is null || script.Owner == ownerId));
            if (index >= 0)
            {
                action = _scripts[index].Action;
                _scripts.RemoveAt(index);
            }
        }

        return action is null ? ValueTask.CompletedTask : action(cancellationToken);
    }
}

/// <summary>A collection reader that always answers unavailable.</summary>
internal sealed class UnavailableCollectionReader : ICollectionReader
{
    public Task<CollectionReadResult> ReadAsync(Guid ownerId, CancellationToken cancellationToken) =>
        Task.FromResult<CollectionReadResult>(new CollectionReadResult.Unavailable(CollectionState.Incompatible));
}

/// <summary>
/// A migrated, seeded database (the catalog prints of <see cref="CollectionTestDatabase"/>) and
/// a production <c>web</c> host over it that registers the capture subscriber itself, with a
/// fake clock, captured logs, and scripted capture faults. Collection mutations through
/// <see cref="Mutations"/> run the subscriber exactly as the composed app will.
/// </summary>
internal sealed class AnalyticsCaptureWorld : IAsyncDisposable
{
    /// <summary>A fixed capture instant away from midnight.</summary>
    public static readonly DateTimeOffset Start = new(2026, 11, 20, 9, 30, 15, TimeSpan.Zero);

    public const string Transport = DiagnosticEvents.CollectionBrowserTransport;
    public const string Locale = DisplayLocales.EnglishUnitedStates;

    private AnalyticsCaptureWorld(
        CollectionTestDatabase collection,
        ServiceProvider services,
        FakeTimeProvider clock,
        TestLogCollectorProvider logs,
        ScriptedCaptureFaults faults)
    {
        Collection = collection;
        Services = services;
        Clock = clock;
        Logs = logs;
        Faults = faults;
    }

    public CollectionTestDatabase Collection { get; }

    public PostgreSqlFixture Fixture => Collection.Fixture;

    public ServiceProvider Services { get; }

    public FakeTimeProvider Clock { get; }

    public TestLogCollectorProvider Logs { get; }

    public ScriptedCaptureFaults Faults { get; }

    public DateOnly Today => DateOnly.FromDateTime(Clock.GetUtcNow().UtcDateTime);

    public ICollectionMutationService Mutations => Services.GetRequiredService<ICollectionMutationService>();

    public IAnalyticsSnapshotCapture Capture => Services.GetRequiredService<IAnalyticsSnapshotCapture>();

    public ICollectionReader Reader => Services.GetRequiredService<ICollectionReader>();

    public IJobReader Jobs => Services.GetRequiredService<IJobReader>();

    public static async Task<AnalyticsCaptureWorld> CreateAsync(PostgreSqlFixture fixture, CancellationToken cancellationToken)
    {
        var collection = await CollectionTestDatabase.CreateAsync(fixture, cancellationToken);
        var clock = new FakeTimeProvider(Start);
        var logs = new TestLogCollectorProvider();
        var faults = new ScriptedCaptureFaults();
        ServiceProvider? services = null;
        try
        {
            services = ServerServices.Create(
                RuntimeMode.Web,
                fixture.ServerSettings(),
                logs,
                clock,
                configure: services =>
                {
                    services.AddSingleton<IAnalyticsCaptureFaults>(faults);
                    services.AddAnalyticsCaptureSubscriber();
                });
            var readiness = await services.GetRequiredService<ReadinessMonitor>().CheckNowAsync(cancellationToken);
            Assert.Equal(ReadinessState.Open, readiness.State);
            return new AnalyticsCaptureWorld(collection, services, clock, logs, faults);
        }
        catch
        {
            if (services is not null)
            {
                await services.DisposeAsync();
            }

            logs.Dispose();
            await collection.DisposeAsync();
            throw;
        }
    }

    public Task<Guid> AddOwnerAsync(CancellationToken cancellationToken) => Collection.AddOwnerAsync(cancellationToken);

    public Task<StoredSnapshot?> SnapshotAsync(Guid owner, CancellationToken cancellationToken) =>
        AnalyticsCaptureRows.SnapshotAsync(Fixture, owner, Today, cancellationToken);

    public Task<IReadOnlyList<StoredPosition>> PositionsAsync(Guid owner, CancellationToken cancellationToken) =>
        AnalyticsCaptureRows.PositionsAsync(Fixture, owner, Today, cancellationToken);

    public Task<IReadOnlyList<StoredRetryJob>> RetryJobsAsync(CancellationToken cancellationToken) =>
        AnalyticsCaptureRows.RetryJobsAsync(Fixture, cancellationToken);

    public int EventCount(int id) => Logs.Entries.Count(entry => entry.EventId.Id == id);

    public IReadOnlyList<CapturedLogEntry> Events(int id) => [.. Logs.Entries.Where(entry => entry.EventId.Id == id)];

    /// <summary>Creates through the collection service; the subscriber captures after the commit.</summary>
    public async Task<Guid> CreateAsync(Guid owner, string card, CancellationToken cancellationToken)
    {
        var outcome = await Mutations.CreateAsync(owner, CollectionTestDatabase.Json(card), Transport, Locale, cancellationToken);
        return Assert.IsType<CollectionMutationOutcome.Succeeded>(outcome).Card.Id;
    }

    /// <summary>The reader's view of the owner's collection right now.</summary>
    public async Task<CollectionReadResult.Available> ReadAsync(Guid owner, CancellationToken cancellationToken) =>
        Assert.IsType<CollectionReadResult.Available>(await Reader.ReadAsync(owner, cancellationToken));

    /// <summary>Asserts the stored snapshot is exactly the reader's grouped collection, merged by key.</summary>
    public async Task AssertSnapshotMatchesCollectionAsync(Guid owner, CancellationToken cancellationToken)
    {
        var read = await ReadAsync(owner, cancellationToken);
        var header = Assert.IsType<StoredSnapshot>(await SnapshotAsync(owner, cancellationToken));
        Assert.Equal(
            (read.Aggregates.TotalValueUsd, read.Aggregates.TotalCopies, read.Aggregates.UniqueCards,
                read.Aggregates.PricedGroups, read.Aggregates.MissingFinishGroups, read.Aggregates.MissingPriceGroups),
            (header.TotalValueUsd, header.TotalCopies, header.UniqueCards, header.PricedGroups,
                header.MissingFinishGroups, header.MissingPriceGroups));

        var expected = read.Groups
            .Select(group => new StoredPosition(
                AnalyticsPositionKeyProductRule.Compute(
                    AnalyticsPositionIdentity.FromGroup(group)),
                group.Game,
                group.Name,
                group.SetCode,
                group.CollectorNumber,
                group.CatalogPrintId,
                group.Finish,
                group.Condition,
                group.Notes,
                group.CopyCount,
                group.ValuationStatus,
                group.UnitPriceUsd,
                group.EstimatedValueUsd,
                header.UpdatedAt))
            .OrderBy(static position => position.PositionKey, StringComparer.Ordinal)
            .ToList();
        Assert.Equal(expected, await PositionsAsync(owner, cancellationToken));
    }

    /// <summary>The stored arguments of a retry job, parsed.</summary>
    public static (Guid UserId, string SnapshotDate, string Source) ParseArgs(string args)
    {
        using var document = JsonDocument.Parse(args);
        var root = document.RootElement;
        Assert.Equal(["snapshot_date", "source", "user_id"], root.EnumerateObject().Select(static member => member.Name).Order(StringComparer.Ordinal));
        return (root.GetProperty("user_id").GetGuid(), root.GetProperty("snapshot_date").GetString()!, root.GetProperty("source").GetString()!);
    }

    public async ValueTask DisposeAsync()
    {
        await Services.DisposeAsync();
        Logs.Dispose();
        await Collection.DisposeAsync();
    }
}
