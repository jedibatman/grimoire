using System.Collections.Concurrent;
using System.Data;
using System.Data.Common;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.DeckSupport;
using Grimoire.Server.Features.Catalog.Internal.Persistence;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using NpgsqlTypes;

namespace Grimoire.Server.IntegrationTests.Catalog.DeckSupport;

/// <summary>
/// The deck catalog tests' own PostgreSQL collection: one container holding the catalog
/// read fixture plus the deck supplement. Tests that change the decisive import (its set
/// count, selection, or source time) restore it in <c>finally</c>.
/// </summary>
[CollectionDefinition(Name)]
public sealed class DeckCatalogPostgreSqlTestGroup : ICollectionFixture<PostgreSqlFixture>
{
    public const string Name = "deck-catalog-postgresql";
}

/// <summary>
/// The resolver and the deck card reader over a migrated, guarded database holding the
/// catalog fixture and the deck supplement, read as the web role, with a fixed clock, the
/// production readiness, and a statement capture on the card reader's context.
/// </summary>
internal sealed class DeckCatalogTestHost : IAsyncDisposable
{
    /// <summary>The fixed clock: 2026-11-24 12:00 UTC.</summary>
    public static readonly DateTimeOffset FixedNow = new(2026, 11, 24, 12, 0, 0, TimeSpan.Zero);

    /// <summary>The decisive completed import of the catalog fixture.</summary>
    public static readonly Guid DecisiveImportId = Guid.Parse("10000000-0000-0000-0000-000000000002");

    private static readonly ConditionalWeakTable<PostgreSqlFixture, object> Prepared = new();
    private static readonly SemaphoreSlim PrepareGate = new(1, 1);

    private static readonly Lazy<string> SupplementSql = new(static () =>
        File.ReadAllText(PostgreSqlFixture.FixturePath("decks", "deck-catalog.supplement.sql"), Encoding.UTF8));

    private readonly ServiceProvider _services;

    private DeckCatalogTestHost(
        PostgreSqlFixture fixture,
        ServiceProvider services,
        NpgsqlDataSource dataSource,
        ManualTimeProvider clock,
        ICatalogReadiness? readiness)
    {
        Fixture = fixture;
        _services = services;
        DataSource = dataSource;
        Clock = clock;
        Readiness = readiness ?? services.GetRequiredService<ICatalogReadiness>();
        Statements = new StatementCapture();
        Invalidations = new RecordingReadinessInvalidation();
        Resolver = new CatalogImportResolver(Readiness);
        Cards = new CatalogDeckCards(new CapturingContextFactory(dataSource, Statements), Readiness, Invalidations, clock);
    }

    public PostgreSqlFixture Fixture { get; }

    public NpgsqlDataSource DataSource { get; }

    public ManualTimeProvider Clock { get; }

    public ICatalogReadiness Readiness { get; }

    public StatementCapture Statements { get; }

    public RecordingReadinessInvalidation Invalidations { get; }

    public CatalogImportResolver Resolver { get; }

    public CatalogDeckCards Cards { get; }

    /// <summary>
    /// A host over the fixture's database, which it first resets, migrates, and loads with
    /// the catalog fixture and the deck supplement, once per fixture container.
    /// </summary>
    public static async Task<DeckCatalogTestHost> CreateAsync(
        PostgreSqlFixture fixture,
        ICatalogReadiness? readiness = null,
        DateTimeOffset? now = null)
    {
        ArgumentNullException.ThrowIfNull(fixture);
        var cancellationToken = TestContext.Current.CancellationToken;
        await PrepareAsync(fixture, cancellationToken);

        var clock = new ManualTimeProvider(now ?? FixedNow);
        var services = await ServerServices.CreateGuardedAsync(fixture.ServerSettings(), cancellationToken, timeProvider: clock);
        return new DeckCatalogTestHost(fixture, services, NpgsqlDataSource.Create(fixture.WebConnectionString), clock, readiness);
    }

    /// <summary>Resolves rows on a fresh read-only repeatable-read transaction, as a preview does.</summary>
    public async Task<DeckCatalogResolutionResult> ResolveAsync(params DeckCatalogImportRow[] rows)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var connection = await DataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        await using (var readOnly = new NpgsqlCommand("SET TRANSACTION READ ONLY", connection, transaction))
        {
            await readOnly.ExecuteNonQueryAsync(cancellationToken);
        }

        var result = await Resolver.ResolveAsync(rows, transaction, cancellationToken);
        await transaction.RollbackAsync(cancellationToken);
        return result;
    }

    /// <summary>The rows of a resolution the catalog was ready for.</summary>
    public async Task<IReadOnlyList<DeckCatalogRowResolution>> ResolvedRowsAsync(params DeckCatalogImportRow[] rows)
    {
        return Assert.IsType<DeckCatalogResolutionResult.Resolved>(await ResolveAsync(rows)).Rows;
    }

    public async Task<DeckCatalogCardsResult.Available> CardsAsync(
        IReadOnlyCollection<Guid> oracleCardIds,
        IReadOnlyCollection<Guid>? printIds = null)
    {
        return Assert.IsType<DeckCatalogCardsResult.Available>(
            await Cards.GetAsync(oracleCardIds, printIds ?? [], TestContext.Current.CancellationToken));
    }

    /// <summary>Sets the decisive import's source time as the migration role; tests restore it to null.</summary>
    public Task SetCatalogDataTimeAsync(DateTime? sourceUpdatedAt)
    {
        return Fixture.SetImportSourceUpdatedAtAsync(DecisiveImportId, sourceUpdatedAt, TestContext.Current.CancellationToken);
    }

    /// <summary>Sets the decisive import's selection as the migration role.</summary>
    public async Task SetDecisiveSelectionAsync(string selection)
    {
        await using var connection = new NpgsqlConnection(Fixture.MigratorConnectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = new NpgsqlCommand(
            "UPDATE public.catalog_imports SET selection = @selection WHERE id = @id",
            connection);
        command.Parameters.AddWithValue("selection", NpgsqlDbType.Text, selection);
        command.Parameters.AddWithValue("id", NpgsqlDbType.Uuid, DecisiveImportId);
        Assert.Equal(1, await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken));
    }

    public static DeckCatalogImportRow Row(string name, string? setCode = null, string? collectorNumber = null)
    {
        return new DeckCatalogImportRow(name, setCode, collectorNumber);
    }

    public async ValueTask DisposeAsync()
    {
        await DataSource.DisposeAsync();
        await _services.DisposeAsync();
    }

    private static async Task PrepareAsync(PostgreSqlFixture fixture, CancellationToken cancellationToken)
    {
        await PrepareGate.WaitAsync(cancellationToken);
        try
        {
            if (Prepared.TryGetValue(fixture, out _))
            {
                return;
            }

            await fixture.ResetWithCatalogDataAsync(cancellationToken);
            await fixture.ExecuteMigratorAsync(SupplementSql.Value, cancellationToken);
            Prepared.Add(fixture, new object());
        }
        finally
        {
            PrepareGate.Release();
        }
    }

    /// <summary>
    /// Records every command text the card reader's context sends and, when asked, the
    /// transaction isolation and read-only setting each one runs under.
    /// </summary>
    internal sealed class StatementCapture : DbCommandInterceptor
    {
        private const string TransactionModeSql =
            "SELECT current_setting('transaction_isolation'), current_setting('transaction_read_only'), now()::text";

        private readonly ConcurrentQueue<string> _statements = new();
        private readonly ConcurrentQueue<(string Isolation, string ReadOnly, string TransactionStart)> _transactionModes = new();

        public IReadOnlyList<string> All => [.. _statements];

        /// <summary>The isolation, read-only setting, and transaction start time observed just before each recorded statement.</summary>
        public IReadOnlyList<(string Isolation, string ReadOnly, string TransactionStart)> TransactionModes => [.. _transactionModes];

        public bool RecordTransactionModes { get; set; }

        public void Clear()
        {
            _statements.Clear();
            _transactionModes.Clear();
        }

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            _statements.Enqueue(command.CommandText);
            if (RecordTransactionModes)
            {
                await using var probe = TransactionModeProbe(command);
                await using var reader = await probe.ExecuteReaderAsync(cancellationToken);
                Assert.True(await reader.ReadAsync(cancellationToken));
                _transactionModes.Enqueue((reader.GetString(0), reader.GetString(1), reader.GetString(2)));
            }

            return result;
        }

        public override InterceptionResult<DbDataReader> ReaderExecuting(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result)
        {
            _statements.Enqueue(command.CommandText);
            if (RecordTransactionModes)
            {
                using var probe = TransactionModeProbe(command);
                using var reader = probe.ExecuteReader();
                Assert.True(reader.Read());
                _transactionModes.Enqueue((reader.GetString(0), reader.GetString(1), reader.GetString(2)));
            }

            return result;
        }

        /// <summary>A probe on the intercepted command's own connection and transaction.</summary>
        private static NpgsqlCommand TransactionModeProbe(DbCommand command)
        {
            return new NpgsqlCommand(
                TransactionModeSql,
                (NpgsqlConnection)command.Connection!,
                (NpgsqlTransaction?)command.Transaction);
        }
    }

    /// <summary>The production catalog context options, with the capture registered before the read-only interceptor.</summary>
    private sealed class CapturingContextFactory(NpgsqlDataSource dataSource, StatementCapture capture)
        : IDbContextFactory<CatalogDbContext>
    {
        public CatalogDbContext CreateDbContext()
        {
            var options = new DbContextOptionsBuilder<CatalogDbContext>();
            options.UseNpgsql(dataSource);
            options.UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking);
            options.AddInterceptors(capture, ReadOnlyCommandInterceptor.Instance);
            return new CatalogDbContext(options.Options);
        }
    }
}

/// <summary>
/// Counts the PostgreSQL commands Npgsql runs inside one counted region, by the trace of an
/// activity the region starts, so commands from tests running in parallel are not counted.
/// </summary>
internal sealed class NpgsqlCommandCounter : IDisposable
{
    private readonly ActivityListener _listener;
    private readonly Activity? _previous;
    private readonly Activity _region;
    private readonly ActivityTraceId _traceId;
    private int _count;

    public NpgsqlCommandCounter()
    {
        // A new root trace for the region, whatever activity the test runs under.
        _previous = Activity.Current;
        Activity.Current = null;
        _region = new Activity("counted-region").SetIdFormat(ActivityIdFormat.W3C).Start();
        _traceId = _region.TraceId;

        _listener = new ActivityListener
        {
            ShouldListenTo = static source => source.Name is "Npgsql",
            Sample = static (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStarted = activity =>
            {
                if (activity.TraceId == _traceId)
                {
                    Interlocked.Increment(ref _count);
                }
            }
        };
        ActivitySource.AddActivityListener(_listener);
    }

    public int Count => Volatile.Read(ref _count);

    public void Dispose()
    {
        _listener.Dispose();
        _region.Stop();
        Activity.Current = _previous;
    }
}
