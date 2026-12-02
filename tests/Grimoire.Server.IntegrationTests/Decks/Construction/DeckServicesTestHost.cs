using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Decks.Contracts;
using Grimoire.Server.Features.Decks.Internal.Construction;
using Grimoire.Server.Features.Decks.Internal.Import.Preview;
using Grimoire.Server.Features.Decks.Internal.Persistence;
using Grimoire.Server.Features.Decks.Internal.Reporting;
using Grimoire.Server.Features.Decks.Internal.Validation;
using Grimoire.Server.IntegrationTests.Diagnostics;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;

namespace Grimoire.Server.IntegrationTests.Decks.Construction;

/// <summary>The construction service, reader, and default-validation tests' own PostgreSQL container.</summary>
[CollectionDefinition(Name)]
public sealed class DeckConstructionPostgreSqlTestGroup : ICollectionFixture<PostgreSqlFixture>
{
    public const string Name = "deck-construction-postgresql";
}

/// <summary>The import preview and apply tests' own PostgreSQL container.</summary>
[CollectionDefinition(Name)]
public sealed class DeckImportPostgreSqlTestGroup : ICollectionFixture<PostgreSqlFixture>
{
    public const string Name = "deck-import-postgresql";
}

/// <summary>
/// The multi-connection concurrency tests' own PostgreSQL container, so the lock-wait probes
/// see no other suite's sessions.
/// </summary>
[CollectionDefinition(Name)]
public sealed class DeckConcurrencyPostgreSqlTestGroup : ICollectionFixture<PostgreSqlFixture>
{
    public const string Name = "deck-concurrency-postgresql";
}

/// <summary>Oracle card and print identifiers of the catalog fixture and the deck supplement.</summary>
internal static class DeckCards
{
    public static readonly Guid LightningBolt = Guid.Parse("4457ed35-7c10-48c8-9776-456485fdf070");
    public static readonly Guid SolRing = Guid.Parse("6ad8011d-3471-4369-9d68-b264cc027487");
    public static readonly Guid Counterspell = Guid.Parse("cc187110-1148-4090-bbb8-e205694a39f5");
    public static readonly Guid BlackLotus = Guid.Parse("5089ec1a-f881-4d55-af14-5d996171203b");
    public static readonly Guid Atraxa = Guid.Parse("7e6b9b59-cd68-4e3c-827b-38833c92d6eb");
    public static readonly Guid Krenko = Guid.Parse("68418069-f615-40ef-ae0d-764192acae00");
    public static readonly Guid Thrasios = Guid.Parse("3d867016-2601-4a37-a73d-308898d3bd37");
    public static readonly Guid Tymna = Guid.Parse("d15642e4-e61c-4d29-af48-de837991245e");
    public static readonly Guid CommandTower = Guid.Parse("0895c9b7-ae7d-4bb3-af17-3b75deb50a25");
    public static readonly Guid ArcaneSignet = Guid.Parse("0bc7f093-bef0-4f1a-852c-4b75ebf54838");
    public static readonly Guid WearTear = Guid.Parse("9842734c-1eac-4509-a731-4c22017ae586");
    public static readonly Guid Plains = Guid.Parse("bc71ebf6-2056-41f7-be35-b2e5c34afa99");
    public static readonly Guid Island = Guid.Parse("b2c6aa39-2d2a-459c-a555-fb48ba993373");
    public static readonly Guid Mountain = Guid.Parse("a3fb7228-e76b-4e96-a40e-20b5fed75685");
    public static readonly Guid Forest = Guid.Parse("b34bb2dc-c1af-4d77-b0b3-a0fb342a5fc6");
    public static readonly Guid HollowLantern = Guid.Parse("d0000000-0000-4000-8000-000000000031");
    public static readonly Guid NewmoonHerald = Guid.Parse("d0000000-0000-4000-8000-000000000041");

    /// <summary>Atraxa, Commander 2016 #28.</summary>
    public static readonly Guid AtraxaC16 = Guid.Parse("c34ae834-775e-447a-a330-0270c227c667");

    /// <summary>Atraxa, Double Masters #190, its featured print.</summary>
    public static readonly Guid Atraxa2Xm = Guid.Parse("d0d33d52-3d28-4635-b985-51e126289259");

    /// <summary>Thrasios, Commander 2016 #46.</summary>
    public static readonly Guid ThrasiosC16 = Guid.Parse("21e27b91-c7f1-4709-aa0d-8b5d81b22a0a");

    /// <summary>Tymna, Commander 2016 #48.</summary>
    public static readonly Guid TymnaC16 = Guid.Parse("bc7cbe9b-324e-42b8-94e2-36e91cb32163");

    /// <summary>Command Tower, Commander 2011 #269.</summary>
    public static readonly Guid CommandTowerCmd = Guid.Parse("46982091-cc78-4171-8b3d-d07592684728");

    /// <summary>Arcane Signet, Throne of Eldraine #331.</summary>
    public static readonly Guid ArcaneSignetEld = Guid.Parse("84128e98-87d6-4c2f-909b-9435a7833e63");

    /// <summary>A Plains print, Alpha.</summary>
    public static readonly Guid PlainsLea = Guid.Parse("b1623d57-4729-4796-b3f7-f1837a05c6ed");
}

/// <summary>
/// The lane S services over a migrated, guarded database holding the catalog fixture, the
/// deck supplement, and the banlist fixture, run as the web role with a manual clock, a log
/// collector, a scripted fault seam, and a report service stand-in. Each test makes its own
/// users and decks, so tests in one collection share the prepared database.
/// </summary>
internal sealed class DeckServicesTestHost : IAsyncDisposable
{
    /// <summary>The default clock: 2026-11-24 12:00 UTC.</summary>
    public static readonly DateTimeOffset FixedNow = new(2026, 11, 24, 12, 0, 0, TimeSpan.Zero);

    /// <summary>The decisive completed import of the catalog fixture.</summary>
    public static readonly Guid DecisiveImportId = Guid.Parse("10000000-0000-0000-0000-000000000002");

    private static readonly ConditionalWeakTable<PostgreSqlFixture, object> Prepared = new();
    private static readonly SemaphoreSlim PrepareGate = new(1, 1);

    private static readonly Lazy<string> SupplementSql = new(static () =>
        File.ReadAllText(PostgreSqlFixture.FixturePath("decks", "deck-catalog.supplement.sql"), Encoding.UTF8));

    private static readonly Lazy<string> BanlistsSql = new(static () =>
        File.ReadAllText(PostgreSqlFixture.FixturePath("decks", "banlists.sql"), Encoding.UTF8));

    private readonly ServiceProvider _services;

    private DeckServicesTestHost(PostgreSqlFixture fixture, ServiceProvider services, ManualTimeProvider clock, TestLogCollectorProvider logs)
    {
        Fixture = fixture;
        _services = services;
        Clock = clock;
        Logs = logs;
        Contexts = services.GetRequiredService<IDbContextFactory<DecksDbContext>>();
        Resolver = services.GetRequiredService<ICatalogImportResolver>();
        Cards = services.GetRequiredService<ICatalogDeckCards>();
        Gate = services.GetRequiredService<IDecksAvailabilityGate>();
        Readiness = services.GetRequiredService<ICatalogReadiness>();
        Faults = new ScriptedDeckConstructionFaults();
        Reports = new FakeDeckReportService(Cards);
        Runner = new DeckMutationRunner(Contexts, Faults);
        Builder = new DeckImportPreviewBuilder(Resolver);
        Workspaces = new DeckWorkspaceReader(Contexts, Reports);
        Construction = new DeckConstructionService(
            Runner,
            Builder,
            Resolver,
            Cards,
            Workspaces,
            clock,
            services.GetRequiredService<ILogger<DeckConstructionService>>());
        Import = new DeckImportService(
            Contexts,
            Runner,
            Builder,
            Resolver,
            Workspaces,
            clock,
            services.GetRequiredService<ILogger<DeckImportService>>());
        Reader = new DeckConstructionReader(Gate, Contexts);
        Validation = new DeckCommanderValidationService(
            Gate,
            Contexts,
            services.GetRequiredService<IDeckCommanderBanlistReader>(),
            Readiness,
            Cards,
            services.GetRequiredService<DeckCommanderValidator>());
    }

    public static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    /// <summary>The app's own service container, for resolving the registered services.</summary>
    public IServiceProvider Services => _services;

    public PostgreSqlFixture Fixture { get; }

    public ManualTimeProvider Clock { get; }

    public TestLogCollectorProvider Logs { get; }

    public IDbContextFactory<DecksDbContext> Contexts { get; }

    public ICatalogImportResolver Resolver { get; }

    public ICatalogDeckCards Cards { get; }

    public IDecksAvailabilityGate Gate { get; }

    public ICatalogReadiness Readiness { get; }

    public ScriptedDeckConstructionFaults Faults { get; }

    public FakeDeckReportService Reports { get; }

    public DeckMutationRunner Runner { get; }

    public DeckImportPreviewBuilder Builder { get; }

    public DeckWorkspaceReader Workspaces { get; }

    public DeckConstructionService Construction { get; }

    public DeckImportService Import { get; }

    public DeckConstructionReader Reader { get; }

    public DeckCommanderValidationService Validation { get; }

    /// <summary>
    /// The deck services over <paramref name="fixture"/>; <paramref name="afterProduction"/> may
    /// replace a production registration.
    /// </summary>
    public static async Task<DeckServicesTestHost> CreateAsync(
        PostgreSqlFixture fixture,
        DateTimeOffset? now = null,
        Action<IServiceCollection>? afterProduction = null)
    {
        ArgumentNullException.ThrowIfNull(fixture);
        await PrepareAsync(fixture, Cancellation);
        var clock = new ManualTimeProvider(now ?? FixedNow);
        var logs = new TestLogCollectorProvider();
        var services = await ServerServices.CreateGuardedAsync(fixture.ServerSettings(), Cancellation, logs, clock, afterProduction);
        return new DeckServicesTestHost(fixture, services, clock, logs);
    }

    /// <summary>A new confirmed user, as the migration role.</summary>
    public async Task<Guid> NewUserAsync()
    {
        var id = Guid.NewGuid();
        await using var connection = new NpgsqlConnection(Fixture.MigratorConnectionString);
        await connection.OpenAsync(Cancellation);
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO public.users (id, email, confirmed_at, inserted_at, updated_at)
            VALUES (@id, @email, now(), now(), now())
            """,
            connection);
        command.Parameters.AddWithValue("id", NpgsqlDbType.Uuid, id);
        command.Parameters.AddWithValue("email", NpgsqlDbType.Text, $"deck-{id:N}@example.test");
        await command.ExecuteNonQueryAsync(Cancellation);
        return id;
    }

    /// <summary>Creates a deck and answers its identifier.</summary>
    public async Task<Guid> CreateDeckAsync(Guid ownerId, string name = "Deck", string? format = "commander", string? importText = null)
    {
        var outcome = await Construction.CreateAsync(ownerId, new DeckCreateRequest(name, format, null, importText), Cancellation);
        return Assert.IsType<DeckConstructionOutcome.Created>(outcome).Workspace.Deck.Id;
    }

    public async Task<DeckWorkspace> PutEntryAsync(Guid ownerId, Guid deckId, string section, Guid oracle, int quantity, Guid? print = null)
    {
        var outcome = await Construction.PutEntryAsync(ownerId, deckId, new DeckEntryPut(section, oracle, print, quantity), Cancellation);
        return Assert.IsType<DeckConstructionOutcome.Succeeded>(outcome).Workspace;
    }

    public async Task<DeckWorkspace> DesignateAsync(Guid ownerId, Guid deckId, Guid oracle, Guid? print = null, string? role = null)
    {
        var outcome = await Construction.DesignateCommanderAsync(ownerId, deckId, new DeckCommanderDesignation(oracle, print, role), Cancellation);
        return Assert.IsType<DeckConstructionOutcome.Succeeded>(outcome).Workspace;
    }

    /// <summary>The owner's construction, read without the gate.</summary>
    public async Task<DeckConstruction> ConstructionAsync(Guid ownerId, Guid deckId)
    {
        var construction = await DeckConstructionReader.LoadAsync(Contexts, ownerId, deckId, Cancellation);
        Assert.NotNull(construction);
        return construction;
    }

    /// <summary>A preview of pasted text that must succeed.</summary>
    public async Task<DeckImportPreview> PreviewAsync(Guid ownerId, Guid deckId, DeckImportMode mode, string text, DeckImportSource source = DeckImportSource.Text)
    {
        var outcome = await Import.PreviewAsync(ownerId, deckId, mode, Encoding.UTF8.GetBytes(text), source, Cancellation);
        return Assert.IsType<DeckImportPreviewOutcome.Previewed>(outcome).Preview;
    }

    /// <summary>Applies a preview as the browser would: its mode, source text, and both fingerprints.</summary>
    public Task<DeckImportApplyOutcome> ApplyAsync(Guid ownerId, Guid deckId, DeckImportPreview preview, DeckImportMode? mode = null)
    {
        return Import.ApplyAsync(
            ownerId,
            deckId,
            new DeckImportApplyRequest(mode ?? preview.Mode, preview.SourceText!, preview.DeckFingerprint, preview.PreviewFingerprint),
            Cancellation);
    }

    /// <summary>The construction as one text of sorted entry tuples and positioned commanders, for whole-construction comparisons.</summary>
    public static string Shape(DeckConstruction construction)
    {
        ArgumentNullException.ThrowIfNull(construction);
        var entries = construction.Entries
            .Select(static entry => $"{entry.Section}|{entry.OracleCardId}|{entry.CatalogPrintId?.ToString() ?? "-"}|{entry.Quantity}")
            .Order(StringComparer.Ordinal);
        var commanders = construction.Commanders
            .OrderBy(static commander => commander.Position)
            .Select(static commander => $"{commander.Position}|{commander.Role}|{commander.OracleCardId}|{commander.CatalogPrintId?.ToString() ?? "-"}");
        return string.Join(";", entries) + " || " + string.Join(";", commanders);
    }

    /// <summary>A marker into the collected log, for reading the events after it.</summary>
    public int Mark() => Logs.Entries.Count;

    /// <summary>The properties of every event with <paramref name="eventId"/> logged after <paramref name="mark"/>.</summary>
    public IReadOnlyList<IReadOnlyDictionary<string, object?>> Events(int eventId, int mark = 0) =>
        [.. Logs.Entries.Skip(mark).Where(entry => entry.EventId.Id == eventId).Select(static entry => entry.Properties)];

    /// <summary>The single event with <paramref name="eventId"/> after <paramref name="mark"/>.</summary>
    public IReadOnlyDictionary<string, object?> Event(int eventId, int mark = 0) => Assert.Single(Events(eventId, mark));

    /// <summary>Every decks construction and import event id logged after <paramref name="mark"/>, in order.</summary>
    public IReadOnlyList<int> EventIds(int mark = 0) =>
        [.. Logs.Entries.Skip(mark).Select(static entry => entry.EventId.Id).Where(static id => id is >= 1820 and <= 1879)];

    /// <summary>
    /// Waits until <paramref name="count"/> backends wait on a heavyweight lock while running a
    /// statement containing <paramref name="statementFragment"/>.
    /// </summary>
    public async Task WaitForLockWaitersAsync(string statementFragment, int count = 1)
    {
        await using var connection = new NpgsqlConnection(Fixture.AdminConnectionString);
        await connection.OpenAsync(Cancellation);
        var stopwatch = Stopwatch.StartNew();
        while (stopwatch.Elapsed < TimeSpan.FromSeconds(30))
        {
            await using var command = new NpgsqlCommand(
                """
                SELECT count(*)
                FROM pg_catalog.pg_stat_activity
                WHERE wait_event_type = 'Lock' AND position(@fragment IN query) > 0
                """,
                connection);
            command.Parameters.AddWithValue("fragment", NpgsqlDbType.Text, statementFragment);
            if ((long)(await command.ExecuteScalarAsync(Cancellation))! >= count)
            {
                return;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(10), Cancellation);
        }

        Assert.Fail($"No backend waited on a lock running '{statementFragment}'.");
    }

    /// <summary>The lock modes the web role's open transactions hold on a table, as the administrator sees them.</summary>
    public async Task<IReadOnlyList<string>> RelationLockModesAsync(string table)
    {
        await using var connection = new NpgsqlConnection(Fixture.AdminConnectionString);
        await connection.OpenAsync(Cancellation);
        await using var command = new NpgsqlCommand(
            """
            SELECT DISTINCT l.mode
            FROM pg_catalog.pg_locks AS l
            JOIN pg_catalog.pg_stat_activity AS a ON a.pid = l.pid
            WHERE l.locktype = 'relation' AND l.relation = @table::regclass AND a.usename = 'grimoire_web'
            ORDER BY l.mode
            """,
            connection);
        command.Parameters.AddWithValue("table", NpgsqlDbType.Text, table);
        var modes = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(Cancellation);
        while (await reader.ReadAsync(Cancellation))
        {
            modes.Add(reader.GetString(0));
        }

        return modes;
    }

    /// <summary>Whether a catalog row can be locked <c>FOR UPDATE NOWAIT</c> right now, as the migration role.</summary>
    public async Task<bool> CanLockForUpdateNowAsync(string table, Guid id)
    {
        await using var connection = new NpgsqlConnection(Fixture.MigratorConnectionString);
        await connection.OpenAsync(Cancellation);
        await using var transaction = await connection.BeginTransactionAsync(Cancellation);
        await using var command = new NpgsqlCommand($"SELECT id FROM {table} WHERE id = @id FOR UPDATE NOWAIT", connection, transaction);
        command.Parameters.AddWithValue("id", NpgsqlDbType.Uuid, id);
        try
        {
            await command.ExecuteScalarAsync(Cancellation);
            return true;
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.LockNotAvailable)
        {
            return false;
        }
        finally
        {
            await transaction.RollbackAsync(Cancellation);
        }
    }

    /// <summary>
    /// Inserts printless synthetic Oracle cards with the given identifiers and names as the
    /// migration role; the name path resolves them like any nonspecial card.
    /// </summary>
    public async Task InsertSyntheticCardsAsync(params (Guid Id, string Name)[] cards)
    {
        ArgumentNullException.ThrowIfNull(cards);
        await using var connection = new NpgsqlConnection(Fixture.MigratorConnectionString);
        await connection.OpenAsync(Cancellation);
        foreach (var (id, name) in cards)
        {
            await using var command = new NpgsqlCommand(
                """
                INSERT INTO public.catalog_oracle_cards
                    (id, game, provider, name, search_text, payload, inserted_at, updated_at)
                VALUES (@id, 'mtg', 'scryfall', @name, lower(@name),
                        jsonb_build_object('layout', 'normal', 'name', @name, 'type_line', 'Artifact', 'cmc', 1.0,
                                           'color_identity', '[]'::jsonb, 'legalities', jsonb_build_object('commander', 'legal')),
                        TIMESTAMP '2026-01-15 00:00:00', TIMESTAMP '2026-01-15 00:00:00')
                """,
                connection);
            command.Parameters.AddWithValue("id", NpgsqlDbType.Uuid, id);
            command.Parameters.AddWithValue("name", NpgsqlDbType.Text, name);
            await command.ExecuteNonQueryAsync(Cancellation);
        }
    }

    /// <summary>Sets the decisive import's source time as the migration role; tests restore it to null.</summary>
    public Task SetCatalogDataTimeAsync(DateTime? sourceUpdatedAt) =>
        Fixture.SetImportSourceUpdatedAtAsync(DecisiveImportId, sourceUpdatedAt, Cancellation);

    public async ValueTask DisposeAsync()
    {
        Faults.ReleaseAll();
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
            await fixture.ExecuteMigratorAsync(BanlistsSql.Value, cancellationToken);
            Prepared.Add(fixture, new object());
        }
        finally
        {
            PrepareGate.Release();
        }
    }
}

/// <summary>
/// The test-only fault seam: records every fault point each attempt reaches and runs the first
/// matching scripted action once, so a test can fail an attempt with <c>40P01</c> or hold it at
/// a point while another connection runs.
/// </summary>
internal sealed class ScriptedDeckConstructionFaults : IDeckConstructionFaults
{
    private readonly ConcurrentQueue<(DeckConstructionFaultPoint Point, DeckMutationKind Kind, int Attempt)> _visits = new();
    private readonly List<Rule> _rules = [];
    private readonly Lock _gate = new();

    public IReadOnlyList<(DeckConstructionFaultPoint Point, DeckMutationKind Kind, int Attempt)> Visits => [.. _visits];

    /// <summary>The fault points reached by mutations of <paramref name="kind"/>, in order.</summary>
    public IReadOnlyList<(DeckConstructionFaultPoint Point, int Attempt)> VisitsOf(DeckMutationKind kind) =>
        [.. _visits.Where(visit => visit.Kind == kind).Select(static visit => (visit.Point, visit.Attempt))];

    /// <summary>Throws a <c>40P01</c> the next time <paramref name="kind"/> reaches <paramref name="point"/> on <paramref name="attempt"/>.</summary>
    public void Deadlock(DeckConstructionFaultPoint point, DeckMutationKind kind, int attempt)
    {
        Add(new Rule(point, kind, attempt, static _ => throw new PostgresException("deadlock detected", "ERROR", "ERROR", "40P01")));
    }

    /// <summary>Holds the next mutation of <paramref name="kind"/> that reaches <paramref name="point"/> until the gate opens.</summary>
    public FaultGate Hold(DeckConstructionFaultPoint point, DeckMutationKind kind, int? attempt = null)
    {
        var gate = new FaultGate();
        Add(new Rule(point, kind, attempt, gate.WaitAsync));
        return gate;
    }

    /// <summary>Runs <paramref name="action"/> the next time <paramref name="kind"/> reaches <paramref name="point"/>.</summary>
    public void Run(DeckConstructionFaultPoint point, DeckMutationKind kind, int? attempt, Func<CancellationToken, Task> action)
    {
        Add(new Rule(point, kind, attempt, async token => await action(token)));
    }

    public void ReleaseAll()
    {
        lock (_gate)
        {
            _rules.Clear();
        }
    }

    public async ValueTask AtAsync(
        DeckConstructionFaultPoint point,
        DeckMutationKind kind,
        int attempt,
        CancellationToken cancellationToken)
    {
        _visits.Enqueue((point, kind, attempt));
        Rule? match;
        lock (_gate)
        {
            match = _rules.FirstOrDefault(rule =>
                rule.Point == point && rule.Kind == kind && (rule.Attempt is null || rule.Attempt == attempt));
            if (match is not null)
            {
                _rules.Remove(match);
            }
        }

        if (match is not null)
        {
            await match.Action(cancellationToken);
        }
    }

    private void Add(Rule rule)
    {
        lock (_gate)
        {
            _rules.Add(rule);
        }
    }

    private sealed record Rule(
        DeckConstructionFaultPoint Point,
        DeckMutationKind Kind,
        int? Attempt,
        Func<CancellationToken, ValueTask> Action);
}

/// <summary>A held fault point: <see cref="Reached"/> completes when a mutation arrives; <see cref="Open"/> lets it go on.</summary>
internal sealed class FaultGate
{
    private readonly TaskCompletionSource _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _open = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task Reached => _reached.Task.WaitAsync(TimeSpan.FromSeconds(30));

    public void Open() => _open.TrySetResult();

    public async ValueTask WaitAsync(CancellationToken cancellationToken)
    {
        _reached.TrySetResult();
        await _open.Task.WaitAsync(TimeSpan.FromSeconds(60), cancellationToken);
    }
}

/// <summary>
/// Stands in for lane R's report service: one catalog card read through
/// <see cref="ICatalogDeckCards"/> for every entry and commander, a report built by the
/// calculator from those facts with no prices or ownership, or the catalog state when the cards cannot be read.
/// </summary>
internal sealed class FakeDeckReportService(ICatalogDeckCards cards) : IDeckReportService
{
    private int _calls;

    public int Calls => Volatile.Read(ref _calls);

    /// <summary>When set, every build answers this catalog state.</summary>
    public CatalogState? Unavailable { get; set; }

    public DeckReportRequest? LastRequest { get; private set; }

    public async Task<DeckReportResult> BuildAsync(DeckReportRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        Interlocked.Increment(ref _calls);
        LastRequest = request;
        if (Unavailable is { } state)
        {
            return new DeckReportResult.CatalogUnavailable(state);
        }

        var result = await cards.GetAsync(
            [.. request.Entries.Select(static entry => entry.OracleCardId).Concat(request.Commanders.Select(static commander => commander.OracleCardId)).Distinct()],
            [.. request.Entries.Select(static entry => entry.CatalogPrintId).Concat(request.Commanders.Select(static commander => commander.CatalogPrintId)).OfType<Guid>().Distinct()],
            cancellationToken);
        return result switch
        {
            DeckCatalogCardsResult.Available available => new DeckReportResult.Built(
                DeckReportCalculator.Build(new DeckReportInput(
                    request.Format,
                    [.. request.Entries.Where(entry => available.Cards.ContainsKey(entry.OracleCardId))],
                    available.Cards.ToDictionary(
                        static pair => pair.Key,
                        static pair => new DeckCardFacts(
                            pair.Key,
                            pair.Value.Facts.Name,
                            pair.Value.Facts.ColorIdentity is { } colors ? colors : null,
                            pair.Value.Facts.Cmc,
                            pair.Value.Facts.Legalities)),
                    new Dictionary<Guid, DeckPrintAnchor>(),
                    new Dictionary<Guid, DeckPrintAnchor>(),
                    null)),
                available.Cards,
                available.Prints),
            DeckCatalogCardsResult.Unavailable unavailable => new DeckReportResult.CatalogUnavailable(unavailable.State),
            _ => throw new InvalidOperationException("Unknown deck card result.")
        };
    }
}
