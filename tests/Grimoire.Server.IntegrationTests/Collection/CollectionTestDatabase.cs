using System.Collections.Concurrent;
using System.Data.Common;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.Ingestion;
using Grimoire.Server.Features.Collection.Contracts;
using Grimoire.Server.Features.Collection.Internal.Mutation;
using Grimoire.Server.Features.Collection.Internal.Persistence;
using Grimoire.Server.Features.Collection.Internal.Reading;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.TargetDatabase;
using Grimoire.Server.IntegrationTests.Catalog.Ingestion;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
using static Grimoire.Server.IntegrationTests.Catalog.Ingestion.IngestionTestSupport;

namespace Grimoire.Server.IntegrationTests.Collection;

/// <summary>The collection domain's PostgreSQL collection: one container, each test resetting first.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class CollectionDomainPostgreSqlTestGroup : ICollectionFixture<PostgreSqlFixture>
{
    public const string Name = "collection-domain-postgresql";
}

/// <summary>One stored copy as the domain tests compare it.</summary>
internal sealed record StoredCopy(
    Guid Id,
    Guid UserId,
    string Game,
    string Name,
    string? SetCode,
    string? CollectorNumber,
    int Quantity,
    string Finish,
    string Condition,
    string? Notes,
    Guid? CatalogPrintId,
    DateTime InsertedAt,
    DateTime UpdatedAt);

/// <summary>
/// A migrated, guarded target database (the web role behind an open write gate) with a
/// seeded catalog, and the collection services built directly over it: a context factory
/// that records every collection statement, the production catalog contracts, the test
/// clock, scripted fault points, and recording observers.
/// </summary>
internal sealed class CollectionTestDatabase : IAsyncDisposable
{
    public static readonly Guid OracleA = Guid.Parse("0a000000-0000-4000-8000-00000000000a");
    public static readonly Guid OracleB = Guid.Parse("0b000000-0000-4000-8000-00000000000b");

    /// <summary>Oracle A; nonfoil and foil; USD 1.50, foil 3.00.</summary>
    public static readonly Guid P1 = Guid.Parse("a1000000-0000-4000-8000-000000000001");

    /// <summary>Oracle A; nonfoil only; USD 2.00.</summary>
    public static readonly Guid P2 = Guid.Parse("a2000000-0000-4000-8000-000000000002");

    /// <summary>Oracle B; no advertised finish and no price.</summary>
    public static readonly Guid P3 = Guid.Parse("a3000000-0000-4000-8000-000000000003");

    private readonly ConcurrentQueue<string> _statements = new();

    private CollectionTestDatabase(PostgreSqlFixture fixture, CatalogImportDatabase catalog)
    {
        Fixture = fixture;
        Catalog = catalog;
        Contexts = new RecordingContextFactory(
            fixture.TargetWebConnectionString,
            catalog.Services.GetRequiredService<ReadOnlyCommandInterceptor>(),
            _statements);
    }

    public PostgreSqlFixture Fixture { get; }

    public CatalogImportDatabase Catalog { get; }

    public IDbContextFactory<CollectionDbContext> Contexts { get; }

    public ScriptedFaults Faults { get; } = new();

    public List<ICollectionMutationObserver> Observers { get; } = [];

    public IReadOnlyList<string> Statements => [.. _statements];

    public ICatalogPrintLookup Prints => Catalog.Services.GetRequiredService<ICatalogPrintLookup>();

    public ICatalogPricingFreshness Pricing => Catalog.Services.GetRequiredService<ICatalogPricingFreshness>();

    public ICollectionStateProbe Probe => Catalog.Services.GetRequiredService<ICollectionStateProbe>();

    public CollectionSummaries Summaries => new(Prints, Catalog.Services.GetRequiredService<ICatalogDisplayFormatting>());

    public static JsonObject PrintA1 => Card(P1.ToString(), OracleA.ToString(), "Lightning Bolt", "ldg", "161", Extra(["nonfoil", "foil"], "1.50", "3.00"));

    public static JsonObject PrintA2 => Card(P2.ToString(), OracleA.ToString(), "Lightning Bolt", "ldg", "162", Extra(["nonfoil"], "2.00", null));

    public static JsonObject PrintB3 => Card(P3.ToString(), OracleB.ToString(), "Counterspell", "ldg", "55", Extra([], null, null));

    public static async Task<CollectionTestDatabase> CreateAsync(PostgreSqlFixture fixture, CancellationToken cancellationToken)
    {
        var catalog = await CatalogImportDatabase.CreateAsync(fixture, cancellationToken);
        try
        {
            catalog.WriteSeedBundle(JsonArray([PrintA1, PrintA2, PrintB3]), SetsBody());
            await catalog.SeedAsync(cancellationToken);
            return new CollectionTestDatabase(fixture, catalog);
        }
        catch
        {
            await catalog.DisposeAsync();
            throw;
        }
    }

    /// <summary>
    /// The same database on the adopted path: the target database Phoenix's own migrations
    /// build, adopted through the production <c>migrate</c> (identity marker <c>adopted</c>,
    /// collection shape verified and stamped <c>adopted</c>), then seeded with the same catalog.
    /// </summary>
    public static async Task<CollectionTestDatabase> CreateAdoptedAsync(PostgreSqlFixture fixture, CancellationToken cancellationToken)
    {
        await fixture.ResetAsync(cancellationToken);
        await fixture.LoadPhoenixMigratedSchemaAsync(cancellationToken);
        await fixture.MigrateAsync(
            cancellationToken,
            new TargetMigrationArguments(false, await fixture.ReadTargetIdentityAsync(cancellationToken), null));
        var catalog = await CatalogImportDatabase.ConnectAsync(fixture, cancellationToken);
        try
        {
            catalog.WriteSeedBundle(JsonArray([PrintA1, PrintA2, PrintB3]), SetsBody());
            await catalog.SeedAsync(cancellationToken);
            return new CollectionTestDatabase(fixture, catalog);
        }
        catch
        {
            await catalog.DisposeAsync();
            throw;
        }
    }

    public CollectionMutationService Mutations(IDbContextFactory<CollectionDbContext>? contexts = null, ICollectionStateProbe? probe = null) =>
        new(
            contexts ?? Contexts,
            Prints,
            Summaries,
            probe ?? Probe,
            new CollectionMutationNotifier(Observers, Logger<CollectionMutationNotifier>()),
            Faults,
            Catalog.Clock,
            Logger<CollectionMutationService>());

    public CollectionReadService Reads() => new(Contexts, Summaries, Pricing);

    public CollectionReader Reader(ICollectionStateProbe? probe = null) => new(probe ?? Probe, Contexts, Summaries);

    public CollectionOwnedCopyCounts Counts(ICollectionStateProbe? probe = null) => new(probe ?? Probe, Contexts, Prints);

    public ILogger<T> Logger<T>() => Catalog.Services.GetRequiredService<ILoggerFactory>().CreateLogger<T>();

    public void ClearStatements() => _statements.Clear();

    public int EventCount(int id) => Catalog.Logs.Entries.Count(entry => entry.EventId.Id == id);

    public async Task<Guid> AddOwnerAsync(CancellationToken cancellationToken)
    {
        var id = Guid.NewGuid();
        await Catalog.ExecuteAsync(
            $"""
            INSERT INTO public.users (id, email, confirmed_at, inserted_at, updated_at)
            VALUES ('{id}', 'owner-{id:N}@example.test', now(), now(), now())
            """,
            cancellationToken);
        return id;
    }

    public async Task<IReadOnlyList<StoredCopy>> CopiesAsync(CancellationToken cancellationToken, Guid? owner = null)
    {
        await using var connection = await Catalog.OpenAdminAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            SELECT id, user_id, game, name, set_code, collector_number, quantity, finish, condition,
                   notes, catalog_print_id, inserted_at, updated_at
            FROM public.cards
            WHERE @owner::uuid IS NULL OR user_id = @owner::uuid
            ORDER BY user_id, inserted_at, id
            """,
            connection);
        command.Parameters.AddWithValue("owner", NpgsqlTypes.NpgsqlDbType.Uuid, (object?)owner ?? DBNull.Value);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var copies = new List<StoredCopy>();
        while (await reader.ReadAsync(cancellationToken))
        {
            copies.Add(new StoredCopy(
                reader.GetGuid(0),
                reader.GetGuid(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.IsDBNull(4) ? null : reader.GetString(4),
                reader.IsDBNull(5) ? null : reader.GetString(5),
                reader.GetInt32(6),
                reader.GetString(7),
                reader.GetString(8),
                reader.IsDBNull(9) ? null : reader.GetString(9),
                reader.IsDBNull(10) ? null : reader.GetGuid(10),
                reader.GetDateTime(11),
                reader.GetDateTime(12)));
        }

        return copies;
    }

    /// <summary>Inserts <paramref name="count"/> copies directly, one second apart from <paramref name="insertedAt"/>.</summary>
    public async Task<IReadOnlyList<Guid>> InsertCopiesAsync(
        Guid owner,
        int count,
        CancellationToken cancellationToken,
        string game = "mtg",
        string name = "Lightning Bolt",
        string? setCode = "LDG",
        string? collectorNumber = "161",
        Guid? printId = null,
        string finish = "nonfoil",
        string condition = "near_mint",
        string? notes = null,
        DateTime? insertedAt = null)
    {
        var start = insertedAt ?? new DateTime(2026, 1, 1, 0, 0, 0);
        var ids = new List<Guid>();
        await using var connection = await Catalog.OpenAdminAsync(cancellationToken);
        for (var index = 0; index < count; index++)
        {
            var id = Guid.NewGuid();
            await using var command = new NpgsqlCommand(
                """
                INSERT INTO public.cards (id, game, name, set_code, collector_number, quantity, finish, condition,
                                          notes, catalog_print_id, user_id, inserted_at, updated_at)
                VALUES (@id, @game, @name, @set_code, @collector_number, 1, @finish, @condition,
                        @notes, @print, @owner, @at, @at)
                """,
                connection);
            command.Parameters.AddWithValue("id", id);
            command.Parameters.AddWithValue("game", game);
            command.Parameters.AddWithValue("name", name);
            command.Parameters.AddWithValue("set_code", NpgsqlTypes.NpgsqlDbType.Varchar, (object?)setCode ?? DBNull.Value);
            command.Parameters.AddWithValue("collector_number", NpgsqlTypes.NpgsqlDbType.Varchar, (object?)collectorNumber ?? DBNull.Value);
            command.Parameters.AddWithValue("finish", finish);
            command.Parameters.AddWithValue("condition", condition);
            command.Parameters.AddWithValue("notes", NpgsqlTypes.NpgsqlDbType.Varchar, (object?)notes ?? DBNull.Value);
            command.Parameters.AddWithValue("print", NpgsqlTypes.NpgsqlDbType.Uuid, (object?)printId ?? DBNull.Value);
            command.Parameters.AddWithValue("owner", owner);
            command.Parameters.AddWithValue("at", NpgsqlTypes.NpgsqlDbType.Timestamp, start.AddSeconds(index));
            await command.ExecuteNonQueryAsync(cancellationToken);
            ids.Add(id);
        }

        return ids;
    }

    /// <summary>
    /// Waits until at least <paramref name="count"/> backends of this test database wait on a
    /// row or table lock of <paramref name="relation"/>. A backend waiting on a row holds the
    /// row's tuple lock on that relation while it waits for the holder's transaction.
    /// </summary>
    public Task WaitForLockWaitersAsync(int count, string relation, CancellationToken cancellationToken) =>
        WaitForWaitersAsync(
            count,
            $"l.relation = '{relation}'::pg_catalog.regclass AND (l.locktype = 'tuple' OR NOT l.granted)",
            cancellationToken);

    /// <summary>Waits until at least <paramref name="count"/> backends of this test database wait on a collection owner lock.</summary>
    public Task WaitForOwnerLockWaitersAsync(int count, CancellationToken cancellationToken) =>
        WaitForWaitersAsync(
            count,
            $"l.locktype = 'advisory' AND NOT l.granted AND l.classid = {CollectionLocks.Namespace} AND l.objsubid = 2",
            cancellationToken);

    private async Task WaitForWaitersAsync(int count, string lockPredicate, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(TimeSpan.FromSeconds(60));
        var sql = $"""
            SELECT count(DISTINCT a.pid)
            FROM pg_catalog.pg_stat_activity AS a
            JOIN pg_catalog.pg_locks AS l ON l.pid = a.pid
            WHERE a.datname = pg_catalog.current_database()
              AND a.wait_event_type = 'Lock'
              AND l.database = (SELECT d.oid FROM pg_catalog.pg_database AS d WHERE d.datname = pg_catalog.current_database())
              AND {lockPredicate}
            """;
        while (await Catalog.ScalarAsync<long>(sql, limit.Token) < count)
        {
            await Task.Delay(25, limit.Token);
        }
    }

    /// <summary>Runs a snapshot import from files holding only <paramref name="cards"/>: the catalog replacement.</summary>
    public Task<CatalogImportResult> ReplaceCatalogAsync(CancellationToken cancellationToken, params JsonObject[] cards)
    {
        Catalog.Clock.Now = Catalog.Clock.Now.AddMinutes(1);
        var cardFile = Catalog.WriteImportFile($"cards-{Guid.NewGuid():N}.json", JsonArray(cards));
        var setsFile = Catalog.WriteImportFile($"sets-{Guid.NewGuid():N}.json", SetsBody());
        return Catalog.SnapshotAsync(cancellationToken, fromFile: cardFile, setsFromFile: setsFile);
    }

    /// <summary>Runs <paramref name="work"/> on the thread pool under the test's cancellation.</summary>
    public static Task<T> Background<T>(Func<Task<T>> work) => Task.Run(work, TestContext.Current.CancellationToken);

    public static Task Background(Func<Task> work) => Task.Run(work, TestContext.Current.CancellationToken);

    public static JsonElement Json(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    public static byte[] SetsBody() =>
        Encoding.UTF8.GetBytes(new JsonObject { ["object"] = "list", ["data"] = new JsonArray(Set("ldg", name: "Legends")) }.ToJsonString());

    private static Dictionary<string, JsonNode?> Extra(string[] finishes, string? usd, string? foil) => new()
    {
        ["finishes"] = new JsonArray([.. finishes.Select(static finish => (JsonNode)JsonValue.Create(finish))]),
        ["prices"] = new JsonObject { ["usd"] = usd, ["usd_foil"] = foil, ["usd_etched"] = null }
    };

    public async ValueTask DisposeAsync() => await Catalog.DisposeAsync();

    /// <summary>A context factory over the web role whose contexts record each command's text.</summary>
    private sealed class RecordingContextFactory(
        string connectionString,
        ReadOnlyCommandInterceptor gate,
        ConcurrentQueue<string> statements) : IDbContextFactory<CollectionDbContext>
    {
        private readonly DbContextOptions<CollectionDbContext> _options = Build(connectionString, gate, statements);

        public CollectionDbContext CreateDbContext() => new(_options);

        private static DbContextOptions<CollectionDbContext> Build(
            string connectionString,
            ReadOnlyCommandInterceptor gate,
            ConcurrentQueue<string> statements)
        {
            var builder = new DbContextOptionsBuilder<CollectionDbContext>();
            CollectionDbContextOptions.Configure(builder, connectionString);
            builder.AddInterceptors(gate, new RecordingInterceptor(statements));
            return builder.Options;
        }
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

/// <summary>Fault points a test scripts per point and attempt.</summary>
internal sealed class ScriptedFaults : ICollectionFaults
{
    private readonly ConcurrentDictionary<(CollectionFaultPoint, int), Func<CancellationToken, ValueTask>> _handlers = new();

    public void At(CollectionFaultPoint point, int attempt, Func<CancellationToken, ValueTask> handler) =>
        _handlers[(point, attempt)] = handler;

    public void Throw(CollectionFaultPoint point, int attempt, Exception exception) =>
        At(point, attempt, _ => ValueTask.FromException(exception));

    /// <summary>Holds the mutation at <paramref name="point"/> until the returned gate opens.</summary>
    public FaultGate Hold(CollectionFaultPoint point, int attempt = 1)
    {
        var gate = new FaultGate();
        At(point, attempt, async cancellationToken =>
        {
            gate.Reached.TrySetResult();
            await gate.Release.Task.WaitAsync(cancellationToken);
        });
        return gate;
    }

    public void Clear() => _handlers.Clear();

    public ValueTask AtAsync(CollectionFaultPoint point, int attempt, CancellationToken cancellationToken) =>
        _handlers.TryGetValue((point, attempt), out var handler) ? handler(cancellationToken) : ValueTask.CompletedTask;

    public static PostgresException Deadlock() =>
        new("deadlock detected", "ERROR", "ERROR", "40P01");

    public static PostgresException ForeignKey(string constraint) =>
        new("foreign key violation", "ERROR", "ERROR", "23503", constraintName: constraint);
}

internal sealed class FaultGate
{
    public TaskCompletionSource Reached { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task WaitReachedAsync(CancellationToken cancellationToken) =>
        Reached.Task.WaitAsync(TimeSpan.FromSeconds(60), cancellationToken);

    public void Open() => Release.TrySetResult();
}

internal sealed class RecordingObserver(Func<CollectionMutationKind, Task>? onCommitted = null) : ICollectionMutationObserver
{
    public ConcurrentQueue<(Guid Owner, CollectionMutationKind Kind)> Calls { get; } = new();

    public async Task OnCommittedAsync(Guid ownerId, CollectionMutationKind kind, CancellationToken cancellationToken)
    {
        Calls.Enqueue((ownerId, kind));
        if (onCommitted is not null)
        {
            await onCommitted(kind);
        }
    }
}

internal sealed class FixedStateProbe(CollectionState state) : ICollectionStateProbe
{
    public Task<CollectionStateResult> ObserveAsync(CancellationToken cancellationToken) =>
        Task.FromResult(new CollectionStateResult(state, "test"));
}

internal sealed class ClosedReadinessGate : ITargetReadinessGate
{
    public bool IsOpen => false;

    public Task WhenOpenAsync(CancellationToken cancellationToken) => Task.Delay(Timeout.Infinite, cancellationToken);
}
