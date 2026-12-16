using System.Collections.Concurrent;
using System.Data.Common;
using System.Text;
using System.Text.Json.Nodes;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.Ingestion;
using Grimoire.Server.Features.Collection.Contracts;
using Grimoire.Server.Features.Collection.Internal.Backup;
using Grimoire.Server.Features.Collection.Internal.Mutation;
using Grimoire.Server.Features.Collection.Internal.Persistence;
using Grimoire.Server.Features.Collection.Internal.Portability;
using Grimoire.Server.Features.Collection.Internal.Reading;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.IntegrationTests.Catalog.Ingestion;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;
using static Grimoire.Server.IntegrationTests.Catalog.Ingestion.IngestionTestSupport;

namespace Grimoire.Server.IntegrationTests.Collection.Backup;

/// <summary>
/// A migrated database for the backup import: the catalog seeded from the shared fixtures'
/// <c>catalog.json</c> (or not seeded at all), the fixtures' owner and other owner as users
/// with their fixed ids, collection contexts that record each command's text, scripted faults,
/// observers, and the import pipeline with the <c>grimoire-backup</c> provider on a clock set to
/// the fixtures' <c>now</c>. Copies are seeded and read back through plain SQL, so a provider
/// defect cannot hide on both sides of a comparison.
/// </summary>
internal sealed class CollectionBackupDatabase : IAsyncDisposable
{
    public static readonly Guid Owner = Guid.Parse(CollectionBackupContractFixtures.CasesJson.GetProperty("owner").GetString()!);

    public static readonly Guid OtherOwner = Guid.Parse(CollectionBackupContractFixtures.CasesJson.GetProperty("otherOwner").GetString()!);

    public static readonly DateTime Now = CollectionBackupStates.Instant(CollectionBackupContractFixtures.CasesJson.GetProperty("now").GetString()!);

    private readonly ConcurrentQueue<string> _statements = new();
    private readonly ConcurrentQueue<Guid[]> _insertedIdBatches = new();

    private CollectionBackupDatabase(PostgreSqlFixture fixture, CatalogImportDatabase catalog)
    {
        Fixture = fixture;
        Catalog = catalog;
        Contexts = new RecordingContextFactory(
            fixture.WebConnectionString,
            catalog.Services.GetRequiredService<ReadOnlyCommandInterceptor>(),
            _statements,
            _insertedIdBatches);
    }

    public PostgreSqlFixture Fixture { get; }

    public CatalogImportDatabase Catalog { get; }

    public IDbContextFactory<CollectionDbContext> Contexts { get; }

    public ScriptedFaults Faults { get; } = new();

    public List<ICollectionMutationObserver> Observers { get; } = [];

    public MutableClock Clock { get; } = new(new DateTimeOffset(Now, TimeSpan.Zero));

    /// <summary>The text of every command the collection contexts ran, in order.</summary>
    public IReadOnlyList<string> Statements => [.. _statements];

    /// <summary>The <c>ids</c> array of every <c>INSERT INTO public.cards</c> the collection contexts ran, in order.</summary>
    public IReadOnlyList<Guid[]> InsertedIdBatches => [.. _insertedIdBatches];

    public ICollectionStateProbe Probe => Catalog.Services.GetRequiredService<ICollectionStateProbe>();

    /// <summary>A database with the fixtures' catalog (unless <paramref name="seedCatalog"/> is false) and both fixture owners.</summary>
    public static async Task<CollectionBackupDatabase> CreateAsync(
        PostgreSqlFixture fixture,
        CancellationToken cancellationToken,
        bool seedCatalog = true)
    {
        var catalog = await CatalogImportDatabase.CreateAsync(fixture, cancellationToken);
        try
        {
            if (seedCatalog)
            {
                catalog.WriteSeedBundle(JsonArray(CatalogCards()), CatalogSets());
                await catalog.SeedAsync(cancellationToken);
            }

            var database = new CollectionBackupDatabase(fixture, catalog);
            await database.AddUserAsync(Owner, cancellationToken);
            await database.AddUserAsync(OtherOwner, cancellationToken);
            return database;
        }
        catch
        {
            await catalog.DisposeAsync();
            throw;
        }
    }

    /// <summary><c>catalog.json</c>'s prints as Scryfall cards, each in its own set.</summary>
    public static IEnumerable<JsonObject> CatalogCards() =>
        CollectionBackupContractFixtures.CatalogPrints.Select(static print => Card(
            print.Id.ToString(),
            print.OracleCardId.ToString(),
            print.Name,
            print.SetCode.ToLowerInvariant(),
            print.CollectorNumber,
            new Dictionary<string, JsonNode?>
            {
                ["finishes"] = new JsonArray([.. print.Finishes.Select(static finish => (JsonNode)JsonValue.Create(finish))]),
                ["prices"] = new JsonObject { ["usd"] = "1.00", ["usd_foil"] = "2.00", ["usd_etched"] = "3.00" }
            }));

    public static byte[] CatalogSets() =>
        Encoding.UTF8.GetBytes(new JsonObject
        {
            ["object"] = "list",
            ["data"] = new JsonArray(
            [
                .. CollectionBackupContractFixtures.CatalogPrints
                    .Select(static print => print.SetCode.ToLowerInvariant())
                    .Distinct(StringComparer.Ordinal)
                    .Select(static code => (JsonNode)Set(code))
            ])
        }.ToJsonString());

    /// <summary>The import pipeline and the backup provider over this database.</summary>
    public (CollectionImportPipeline Pipeline, GrimoireBackupImportProvider Provider) Imports(
        IDbContextFactory<CollectionDbContext>? contexts = null) =>
        (
            new CollectionImportPipeline(
                contexts ?? Contexts,
                Catalog.Services.GetRequiredService<ICatalogImportResolver>(),
                Probe,
                new CollectionMutationNotifier(Observers, Logger<CollectionMutationNotifier>()),
                Faults,
                Clock,
                Logger<CollectionImportPipeline>()),
            new GrimoireBackupImportProvider(
                Catalog.Services.GetRequiredService<ICatalogPrintLookup>(),
                Logger<GrimoireBackupImportProvider>()));

    /// <summary>The collection's read service over this database, for valuation checks.</summary>
    public CollectionReadService Reads()
    {
        var prints = Catalog.Services.GetRequiredService<ICatalogPrintLookup>();
        return new CollectionReadService(
            Contexts,
            new CollectionSummaries(prints, Catalog.Services.GetRequiredService<ICatalogDisplayFormatting>()),
            Catalog.Services.GetRequiredService<ICatalogPricingFreshness>());
    }

    /// <summary>Runs a snapshot import from files holding only <paramref name="cards"/>: the catalog replacement.</summary>
    public Task<CatalogImportResult> ReplaceCatalogAsync(CancellationToken cancellationToken, params JsonObject[] cards)
    {
        Catalog.Clock.Now = Catalog.Clock.Now.AddMinutes(1);
        var cardFile = Catalog.WriteImportFile($"cards-{Guid.NewGuid():N}.json", JsonArray(cards));
        var setsFile = Catalog.WriteImportFile($"sets-{Guid.NewGuid():N}.json", CatalogSets());
        return Catalog.SnapshotAsync(cancellationToken, fromFile: cardFile, setsFromFile: setsFile);
    }

    /// <summary>Waits until at least <paramref name="count"/> backends of this database wait on a lock of <paramref name="relation"/>.</summary>
    public async Task WaitForLockWaitersAsync(int count, string relation, CancellationToken cancellationToken)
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
              AND l.relation = '{relation}'::pg_catalog.regclass AND (l.locktype = 'tuple' OR NOT l.granted)
            """;
        while (await Catalog.ScalarAsync<long>(sql, limit.Token) < count)
        {
            await Task.Delay(25, limit.Token);
        }
    }

    public ILogger<T> Logger<T>() => Catalog.Services.GetRequiredService<ILoggerFactory>().CreateLogger<T>();

    public int EventCount(int id) => Catalog.Logs.Entries.Count(entry => entry.EventId.Id == id);

    public void ClearStatements()
    {
        _statements.Clear();
        _insertedIdBatches.Clear();
    }

    public Task AddUserAsync(Guid id, CancellationToken cancellationToken) =>
        Catalog.ExecuteAsync(
            $"""
            INSERT INTO public.users (id, email, confirmed_at, inserted_at, updated_at)
            VALUES ('{id}', 'owner-{id:N}@example.test', now(), now(), now())
            """,
            cancellationToken);

    /// <summary>Adds a user with a new random id.</summary>
    public async Task<Guid> AddOwnerAsync(CancellationToken cancellationToken)
    {
        var id = Guid.NewGuid();
        await AddUserAsync(id, cancellationToken);
        return id;
    }

    /// <summary>Inserts <paramref name="copies"/> for <paramref name="owner"/> exactly as given, in one statement.</summary>
    public async Task InsertAsync(Guid owner, IReadOnlyCollection<CollectionBackupCopy> copies, CancellationToken cancellationToken)
    {
        if (copies.Count == 0)
        {
            return;
        }

        await using var connection = await Catalog.OpenAdminAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO public.cards (id, game, name, set_code, collector_number, quantity, finish, condition,
                                      notes, catalog_print_id, user_id, inserted_at, updated_at)
            SELECT copy.id, copy.game, copy.name, copy.set_code, copy.collector_number, 1, copy.finish, copy.condition,
                   copy.notes, copy.catalog_print_id, @owner, copy.inserted_at, copy.updated_at
            FROM ROWS FROM (
                    unnest(@ids), unnest(@games), unnest(@names), unnest(@set_codes), unnest(@collector_numbers),
                    unnest(@print_ids), unnest(@finishes), unnest(@conditions), unnest(@notes),
                    unnest(@inserted_at), unnest(@updated_at))
                AS copy(id, game, name, set_code, collector_number, catalog_print_id, finish, condition, notes,
                        inserted_at, updated_at)
            """,
            connection);
        command.Parameters.AddWithValue("owner", owner);
        command.Parameters.Add(Values("ids", NpgsqlDbType.Uuid, copies.Select(static copy => (Guid?)copy.Id)));
        command.Parameters.Add(Values("games", NpgsqlDbType.Varchar, copies.Select(static copy => (string?)copy.Game)));
        command.Parameters.Add(Values("names", NpgsqlDbType.Varchar, copies.Select(static copy => (string?)copy.Name)));
        command.Parameters.Add(Values("set_codes", NpgsqlDbType.Varchar, copies.Select(static copy => copy.SetCode)));
        command.Parameters.Add(Values("collector_numbers", NpgsqlDbType.Varchar, copies.Select(static copy => copy.CollectorNumber)));
        command.Parameters.Add(Values("print_ids", NpgsqlDbType.Uuid, copies.Select(static copy => copy.CatalogPrintId)));
        command.Parameters.Add(Values("finishes", NpgsqlDbType.Varchar, copies.Select(static copy => (string?)copy.Finish)));
        command.Parameters.Add(Values("conditions", NpgsqlDbType.Varchar, copies.Select(static copy => (string?)copy.Condition)));
        command.Parameters.Add(Values("notes", NpgsqlDbType.Varchar, copies.Select(static copy => copy.Notes)));
        command.Parameters.Add(Values("inserted_at", NpgsqlDbType.Timestamp, copies.Select(static copy => (DateTime?)Unzoned(copy.InsertedAt))));
        command.Parameters.Add(Values("updated_at", NpgsqlDbType.Timestamp, copies.Select(static copy => (DateTime?)Unzoned(copy.UpdatedAt))));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>The owner's copies exactly as stored, in id order, with UTC timestamps; each must hold quantity 1.</summary>
    public async Task<IReadOnlyList<CollectionBackupCopy>> CopiesAsync(Guid owner, CancellationToken cancellationToken)
    {
        await using var connection = await Catalog.OpenAdminAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            SELECT id, game, name, set_code, collector_number, catalog_print_id, finish, condition, notes,
                   inserted_at, updated_at, quantity
            FROM public.cards
            WHERE user_id = @owner
            ORDER BY id
            """,
            connection);
        command.Parameters.AddWithValue("owner", owner);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var copies = new List<CollectionBackupCopy>();
        while (await reader.ReadAsync(cancellationToken))
        {
            Assert.Equal(1, reader.GetInt32(11));
            copies.Add(new CollectionBackupCopy(
                reader.GetGuid(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.IsDBNull(3) ? null : reader.GetString(3),
                reader.IsDBNull(4) ? null : reader.GetString(4),
                reader.IsDBNull(5) ? null : reader.GetGuid(5),
                reader.GetString(6),
                reader.GetString(7),
                reader.IsDBNull(8) ? null : reader.GetString(8),
                DateTime.SpecifyKind(reader.GetDateTime(9), DateTimeKind.Utc),
                DateTime.SpecifyKind(reader.GetDateTime(10), DateTimeKind.Utc)));
        }

        return copies;
    }

    /// <summary>Every copy in the database, by owner then id, for "nothing changed" checks.</summary>
    public async Task<IReadOnlyList<(Guid Owner, CollectionBackupCopy Copy)>> AllCopiesAsync(CancellationToken cancellationToken)
    {
        await using var connection = await Catalog.OpenAdminAsync(cancellationToken);
        await using var command = new NpgsqlCommand("SELECT DISTINCT user_id FROM public.cards ORDER BY user_id", connection);
        var owners = new List<Guid>();
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                owners.Add(reader.GetGuid(0));
            }
        }

        var all = new List<(Guid, CollectionBackupCopy)>();
        foreach (var owner in owners)
        {
            all.AddRange((await CopiesAsync(owner, cancellationToken)).Select(copy => (owner, copy)));
        }

        return all;
    }

    public async ValueTask DisposeAsync() => await Catalog.DisposeAsync();

    private static DateTime Unzoned(DateTime instant) => DateTime.SpecifyKind(instant, DateTimeKind.Unspecified);

    private static NpgsqlParameter Values<T>(string name, NpgsqlDbType type, IEnumerable<T> values) =>
        new(name, NpgsqlDbType.Array | type) { Value = values.ToArray() };

    /// <summary>A context factory over the web role whose contexts record each command's text.</summary>
    private sealed class RecordingContextFactory(
        string connectionString,
        ReadOnlyCommandInterceptor gate,
        ConcurrentQueue<string> statements,
        ConcurrentQueue<Guid[]> insertedIdBatches) : IDbContextFactory<CollectionDbContext>
    {
        private readonly DbContextOptions<CollectionDbContext> _options = Build(connectionString, gate, statements, insertedIdBatches);

        public CollectionDbContext CreateDbContext() => new(_options);

        private static DbContextOptions<CollectionDbContext> Build(
            string connectionString,
            ReadOnlyCommandInterceptor gate,
            ConcurrentQueue<string> statements,
            ConcurrentQueue<Guid[]> insertedIdBatches)
        {
            var builder = new DbContextOptionsBuilder<CollectionDbContext>();
            CollectionDbContextOptions.Configure(builder, connectionString);
            builder.AddInterceptors(gate, new RecordingInterceptor(statements, insertedIdBatches));
            return builder.Options;
        }
    }

    private sealed class RecordingInterceptor(ConcurrentQueue<string> statements, ConcurrentQueue<Guid[]> insertedIdBatches) : DbCommandInterceptor
    {
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            statements.Enqueue(command.CommandText);
            if (command.CommandText.TrimStart().StartsWith("INSERT INTO public.cards", StringComparison.Ordinal) &&
                command.Parameters.Contains("ids") &&
                command.Parameters["ids"].Value is Guid[] ids)
            {
                insertedIdBatches.Enqueue([.. ids]);
            }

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
