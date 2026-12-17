using System.Buffers;
using System.Collections.Concurrent;
using System.Data;
using System.Data.Common;
using System.Text;
using System.Text.Json;
using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.Ingestion;
using Grimoire.Server.Features.Collection.Internal.Backup;
using Grimoire.Server.Features.Collection.Internal.Persistence;
using Grimoire.Server.Features.Collection.Internal.Portability;
using Grimoire.Server.Infrastructure.Diagnostics;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.IntegrationTests.Catalog;
using Grimoire.Server.IntegrationTests.Catalog.Ingestion;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using static Grimoire.Server.Features.Collection.Internal.Backup.CollectionBackupFormat;

namespace Grimoire.Server.IntegrationTests.Collection.Backup;

/// <summary>
/// The Grimoire backup export through <see cref="CollectionExportPipeline"/> and
/// <see cref="GrimoireBackupExportProvider"/> over a migrated database (design Decision 11 and
/// Field Mapping, Export): the exact bytes of a <c>states/</c> fixture, the owner predicate,
/// the empty file, the flush cadence, <c>exported_at</c>, the three abort reasons with
/// <c>1751</c>, stored values the create rules refuse written exactly as stored, and, through
/// the whole web host, the headers and the query parameters that change no byte.
/// </summary>
[Collection(CollectionDomainPostgreSqlTestGroup.Name)]
public sealed class CollectionBackupExportPostgreSqlTests(PostgreSqlFixture fixture)
{
    private const string CrossAccountExport = "states/cross-account-export.grimoirebackup";

    private const string Empty = "states/empty.grimoirebackup";

    private static readonly Guid BoltPrint = Guid.Parse("b14fae63-2e82-49c1-8e62-d84a65f27479");

    private static readonly DateTimeOffset StateInstant = new(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    /// <summary>
    /// An owner with a linked MTG copy, a non-MTG copy, and an unlinked MTG copy of finish
    /// <c>unknown</c> exports the fixture's exact bytes, with the format's headers and one
    /// flush, and logs <c>1750</c>; another owner's copies never appear.
    /// </summary>
    [Fact]
    public async Task AnOwnersCopiesExportExactlyTheStateFilesBytes()
    {
        await using var database = await CollectionTestDatabase.CreateAsync(fixture, Cancellation);
        var import = await database.ReplaceCatalogAsync(
            Cancellation,
            CollectionTestDatabase.PrintA1,
            CollectionTestDatabase.PrintA2,
            CollectionTestDatabase.PrintB3,
            IngestionTestSupport.Card(BoltPrint.ToString(), Guid.NewGuid().ToString(), "Lightning Bolt", "ldg", "105"));
        Assert.Equal(CatalogImportOutcome.Completed, import.Outcome);
        var owner = await database.AddOwnerAsync(Cancellation);
        var other = await database.AddOwnerAsync(Cancellation);
        await InsertAsync(database, owner, CollectionBackupStates.Copies(CrossAccountExport));
        await database.InsertCopiesAsync(other, 2, Cancellation, printId: CollectionTestDatabase.P1);
        await database.InsertCopiesAsync(other, 1, Cancellation, game: "pokemon", name: "Other Owner", setCode: null);
        database.ClearStatements();

        // 400 ms past the fixture's instant: exported_at keeps whole seconds.
        var response = new RecordingResponse();
        await Pipeline(database, new FakeTimeProvider(StateInstant.AddMilliseconds(400)))
            .ExportAsync(Provider, owner, DiagnosticEvents.CollectionPublicTransport, response, Cancellation);

        AssertBytes(
            CollectionBackupStates.WithAccount(CollectionBackupContractFixtures.Bytes(CrossAccountExport), CollectionBackupAccount.Marker(owner)),
            response.Bytes);
        Assert.Equal((MediaType, "grimoire-2026-12-08.grimoirebackup"), response.Started.Single());
        Assert.False(response.Aborted);
        Assert.Equal(1, response.Body.Flushes);
        Assert.Contains(database.Statements, static statement => statement.Contains("user_id = @owner", StringComparison.Ordinal));
        var exported = Assert.Single(database.Catalog.Logs.Entries, static entry => entry.EventId.Id == 1750);
        Assert.Contains(
            "format=grimoire-backup transport=api_v1 copiesWritten=3 copiesLeftOut=0",
            exported.Message,
            StringComparison.Ordinal);
        Assert.Equal(0, database.EventCount(1751));
    }

    /// <summary>
    /// An owner with no copies exports the empty state file; the summary counts every copy
    /// included and no reason, for an empty and a full collection alike.
    /// </summary>
    [Fact]
    public async Task AnEmptyCollectionExportsTheEmptyStateFile()
    {
        await using var database = await CollectionTestDatabase.CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        var other = await database.AddOwnerAsync(Cancellation);
        await database.InsertCopiesAsync(other, 4, Cancellation);
        var pipeline = Pipeline(database, new FakeTimeProvider(StateInstant));

        var response = new RecordingResponse();
        await pipeline.ExportAsync(Provider, owner, DiagnosticEvents.CollectionBrowserTransport, response, Cancellation);

        AssertBytes(CollectionBackupStates.WithAccount(CollectionBackupContractFixtures.Bytes(Empty), CollectionBackupAccount.Marker(owner)), response.Bytes);
        Assert.Equal(new CollectionExportSummary(0, 0, []), await pipeline.SummarizeAsync(Provider, owner, Cancellation), SummaryComparer.Instance);
        Assert.Equal(new CollectionExportSummary(4, 4, []), await pipeline.SummarizeAsync(Provider, other, Cancellation), SummaryComparer.Instance);
        Assert.Contains("copiesWritten=0 copiesLeftOut=0", Assert.Single(database.Catalog.Logs.Entries, static entry => entry.EventId.Id == 1750).Message, StringComparison.Ordinal);
    }

    /// <summary>2,500 copies stream in three flushes of at most 1,000 copies each, in id order.</summary>
    [Fact]
    public async Task TwoThousandFiveHundredCopiesStreamInThreeFlushes()
    {
        await using var database = await CollectionTestDatabase.CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        await InsertManyAsync(database, owner, 2_500);

        var response = new RecordingResponse();
        await Pipeline(database, new FakeTimeProvider(StateInstant))
            .ExportAsync(Provider, owner, DiagnosticEvents.CollectionPublicTransport, response, Cancellation);

        Assert.Equal(3, response.Body.Flushes);
        Assert.Equal([1_000, 1_000, 500], response.Body.CopiesPerFlush);
        var document = CollectionBackupReader.Read(response.Bytes);
        Assert.Null(document.FileIssue);
        Assert.Equal(2_500, document.Rows.Count);
        Assert.All(document.Rows, static row => Assert.Null(row.Error));
        var ids = document.Rows.Select(static row => row.CopyId!.Value).ToList();
        Assert.Equal(ids.Order(IdOrder), ids);
        Assert.Contains("copiesWritten=2500", Assert.Single(database.Catalog.Logs.Entries, static entry => entry.EventId.Id == 1750).Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// <c>exported_at</c> and the file name come from the one clock reading at the start of
    /// the read transaction, truncated to whole seconds: a clock that moves a second on every
    /// later reading changes neither, even across midnight.
    /// </summary>
    [Fact]
    public async Task ExportedAtIsTheTransactionStartInWholeSeconds()
    {
        await using var database = await CollectionTestDatabase.CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        await database.InsertCopiesAsync(owner, 2, Cancellation);
        var clock = new SteppingClock(new DateTimeOffset(2026, 12, 8, 23, 59, 59, 900, TimeSpan.Zero), TimeSpan.FromSeconds(1));

        var response = new RecordingResponse();
        await Pipeline(database, clock).ExportAsync(Provider, owner, DiagnosticEvents.CollectionPublicTransport, response, Cancellation);

        using var document = JsonDocument.Parse(response.Bytes);
        Assert.Equal("2026-12-08T23:59:59Z", document.RootElement.GetProperty(Members.ExportedAt).GetString());
        Assert.Equal("grimoire-2026-12-08.grimoirebackup", response.Started.Single().FileName);
        Assert.Equal(1, clock.Readings);
    }

    /// <summary>
    /// A database fault after the first flush aborts the response, writes no closing
    /// <c>]}</c>, logs <c>1751</c> with reason <c>database</c> and the copies already flushed,
    /// and leaves no transaction open.
    /// </summary>
    [Fact]
    public async Task ADatabaseFaultAfterTheFirstFlushAborts()
    {
        await using var database = await CollectionTestDatabase.CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        await InsertManyAsync(database, owner, 2_500);
        var contexts = new FaultingContextFactory(database, failAfterRows: 1_500);

        var response = new RecordingResponse();
        await Pipeline(database, new FakeTimeProvider(StateInstant), contexts)
            .ExportAsync(Provider, owner, DiagnosticEvents.CollectionBrowserTransport, response, Cancellation);

        Assert.Equal(1, contexts.Faults);
        Assert.True(response.Aborted);
        Assert.Equal(1, response.Body.Flushes);
        Assert.StartsWith("{\"format\":\"grimoire-collection-backup\"", Encoding.UTF8.GetString(response.Bytes), StringComparison.Ordinal);
        Assert.DoesNotContain("]}", Encoding.UTF8.GetString(response.Bytes), StringComparison.Ordinal);
        Assert.Equal("malformed_json", CollectionBackupReader.Read(response.Bytes).FileIssue?.Code);
        var aborted = Assert.Single(database.Catalog.Logs.Entries, static entry => entry.EventId.Id == 1751);
        Assert.Contains(
            "format=grimoire-backup transport=app_api reason=database copiesWritten=1000",
            aborted.Message,
            StringComparison.Ordinal);
        Assert.Equal(0, database.EventCount(1750));
        Assert.Equal(0, await TransactionsOpenAsync(database));
    }

    /// <summary>
    /// A flush that blocks for the 60-second write timeout (a stalled stream and a fake clock)
    /// aborts, rolls back, returns the connection to the pool, and logs <c>write_timeout</c>;
    /// the next export reuses the pooled connection.
    /// </summary>
    [Fact]
    public async Task AFlushBlockedPastTheWriteTimeoutAbortsAndReturnsTheConnection()
    {
        await using var database = await CollectionTestDatabase.CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        await InsertManyAsync(database, owner, 1_500);
        var clock = new FakeTimeProvider(StateInstant);
        var pipeline = Pipeline(database, clock);
        await pipeline.ExportAsync(Provider, owner, DiagnosticEvents.CollectionPublicTransport, new RecordingResponse(), Cancellation);
        var idleBefore = await IdleWebConnectionsAsync(database);
        Assert.True(idleBefore >= 1, "The first export's connection is idle in the pool.");

        var response = new RecordingResponse(stallFlush: 1);
        var export = Task.Run(
            () => pipeline.ExportAsync(Provider, owner, DiagnosticEvents.CollectionPublicTransport, response, Cancellation),
            Cancellation);
        await response.Body.Stalled.Task.WaitAsync(TimeSpan.FromSeconds(60), Cancellation);
        Assert.Equal(1, await TransactionsOpenAsync(database));
        clock.Advance(TimeSpan.FromSeconds(59));
        Assert.False(export.IsCompleted);
        clock.Advance(TimeSpan.FromSeconds(1));
        await export.WaitAsync(TimeSpan.FromSeconds(60), Cancellation);

        Assert.True(response.Aborted);
        Assert.Equal(0, response.Body.Flushes);
        Assert.Contains(
            "format=grimoire-backup transport=api_v1 reason=write_timeout copiesWritten=0",
            Assert.Single(database.Catalog.Logs.Entries, static entry => entry.EventId.Id == 1751).Message,
            StringComparison.Ordinal);
        Assert.Equal(0, await TransactionsOpenAsync(database));
        Assert.Equal(idleBefore, await IdleWebConnectionsAsync(database));

        await pipeline.ExportAsync(Provider, owner, DiagnosticEvents.CollectionPublicTransport, new RecordingResponse(), Cancellation);
        Assert.Equal(idleBefore, await IdleWebConnectionsAsync(database));
    }

    /// <summary>A client that disconnects during a flush aborts the export with reason <c>client_disconnected</c>.</summary>
    [Fact]
    public async Task AClientAbortLogsClientDisconnected()
    {
        await using var database = await CollectionTestDatabase.CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        await InsertManyAsync(database, owner, 2_500);
        using var client = CancellationTokenSource.CreateLinkedTokenSource(Cancellation);

        var response = new RecordingResponse(stallFlush: 2);
        var export = Task.Run(
            () => Pipeline(database, new FakeTimeProvider(StateInstant))
                .ExportAsync(Provider, owner, DiagnosticEvents.CollectionBrowserTransport, response, client.Token),
            Cancellation);
        await response.Body.Stalled.Task.WaitAsync(TimeSpan.FromSeconds(60), Cancellation);
        await client.CancelAsync();
        await export.WaitAsync(TimeSpan.FromSeconds(60), Cancellation);

        Assert.True(response.Aborted);
        Assert.Equal(1, response.Body.Flushes);
        Assert.Contains(
            "transport=app_api reason=client_disconnected copiesWritten=1000",
            Assert.Single(database.Catalog.Logs.Entries, static entry => entry.EventId.Id == 1751).Message,
            StringComparison.Ordinal);
        Assert.Equal(0, database.EventCount(1750));
        Assert.Equal(0, await TransactionsOpenAsync(database));
    }

    /// <summary>
    /// Copies seeded by SQL in shapes the create rules refuse export exactly as stored, and
    /// reading and planning that export names each one's row error and accepts the untrimmed
    /// name trimmed: merge skips the first two and replace refuses the file.
    /// </summary>
    [Fact]
    public async Task StoredValuesTheRulesRefuseExportAsStored()
    {
        await using var database = await CollectionTestDatabase.CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        var at = new DateTime(2026, 6, 1, 10, 0, 0, DateTimeKind.Utc);
        CollectionBackupCopy[] stored =
        [
            new(Guid.Parse("0f000000-0000-4000-8000-000000000001"), "mtg", "Shiny Card", "LDG", "1", null, "shiny", "near_mint", null, at, at),
            new(Guid.Parse("0f000000-0000-4000-8000-000000000002"), "mtg", "Backwards Card", "LDG", "2", null, "nonfoil", "near_mint", null, at, at.AddDays(-1)),
            new(Guid.Parse("0f000000-0000-4000-8000-000000000003"), "mtg", "  Leading Spaces", "LDG", "3", null, "nonfoil", "near_mint", null, at, at)
        ];
        await InsertAsync(database, owner, stored);

        var response = new RecordingResponse();
        await Pipeline(database, new FakeTimeProvider(StateInstant))
            .ExportAsync(Provider, owner, DiagnosticEvents.CollectionPublicTransport, response, Cancellation);

        using (var json = JsonDocument.Parse(response.Bytes))
        {
            var copies = json.RootElement.GetProperty(Members.Copies).EnumerateArray().ToList();
            Assert.Equal("shiny", copies[0].GetProperty("finish").GetString());
            Assert.Equal("2026-06-01T10:00:00Z", copies[1].GetProperty("inserted_at").GetString());
            Assert.Equal("2026-05-31T10:00:00Z", copies[1].GetProperty("updated_at").GetString());
            Assert.Equal("  Leading Spaces", copies[2].GetProperty("name").GetString());
        }

        var document = CollectionBackupReader.Read(response.Bytes);
        Assert.Null(document.FileIssue);
        Assert.Equal([Codes.InvalidFinish, Codes.InvalidTimestamp, null], document.Rows.Select(static row => row.Error));
        Assert.Equal("Leading Spaces", document.Rows[2].Copy!.Name);

        var importer = Guid.NewGuid();
        var now = new DateTime(2026, 12, 8, 12, 0, 0, DateTimeKind.Utc);
        var merge = CollectionBackupPlanner.Plan(document, CollectionBackupMode.Merge, CollectionBackupNoAccountIds.Use, true, new Dictionary<Guid, CatalogPrintReference>(), [], importer, now);
        Assert.Equal(
            [CollectionBackupTokens.Skipped, CollectionBackupTokens.Skipped, CollectionBackupTokens.Create],
            merge.Rows.Select(static row => row.Action));
        var replace = CollectionBackupPlanner.Plan(document, CollectionBackupMode.Replace, CollectionBackupNoAccountIds.Use, true, new Dictionary<Guid, CatalogPrintReference>(), [], importer, now);
        Assert.False(replace.Complete);
        Assert.Equal(Codes.RowErrorsBlockReplace, replace.FileIssue?.Code);
    }

    /// <summary>
    /// Through the whole web host and the real pipeline: each transport exports only its own
    /// caller's copies with the format's headers, a query (<c>?game=mtg&amp;sort=name</c>)
    /// changes no byte, and the summary counts every copy included.
    /// </summary>
    [Fact]
    public async Task ThroughTheWebHostQueryParametersChangeNoByte()
    {
        using var world = await PostgreSqlCollectionTransportWorld.CreateAsync(fixture, Cancellation);
        await world.SeedGroupAsync(world.SessionOwner, "Seeded Card", 2, Cancellation);
        var browser = await world.CreateBrowserAsync(Cancellation);
        var token = TestBearerHandler.Token(ApiScopes.CardsRead);

        var (session, sessionQueried) = await PlainAndQueriedAsync(async path =>
        {
            using var response = await browser.SendAsync(new HttpRequestMessage(HttpMethod.Get, $"/app-api{path}"), Cancellation);
            return await FileAsync(response);
        });
        var (bearer, bearerQueried) = await PlainAndQueriedAsync(async path =>
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/v1{path}");
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
            using var response = await world.Client.SendAsync(request, Cancellation);
            return await FileAsync(response);
        });

        AssertBytes(session, sessionQueried);
        AssertBytes(bearer, bearerQueried);
        Assert.Equal(2, CollectionBackupReader.Read(session).Rows.Count);
        Assert.Empty(CollectionBackupReader.Read(bearer).Rows);

        using var summary = await browser.SendAsync(
            new HttpRequestMessage(HttpMethod.Get, "/app-api/collection/export/grimoire-backup/summary?game=mtg"),
            Cancellation);
        Assert.Equal(System.Net.HttpStatusCode.OK, summary.StatusCode);
        Assert.Equal(
            "{\"format\":\"grimoire-backup\",\"copies\":2,\"copiesIncluded\":2,\"leftOut\":[]}",
            await summary.Content.ReadAsStringAsync(Cancellation));
    }

    // Exports without and with a query, again when the two straddle a second, so their exported_at agree.
    private static async Task<(byte[] Plain, byte[] Queried)> PlainAndQueriedAsync(Func<string, Task<byte[]>> export)
    {
        const string Path = "/collection/export/grimoire-backup";
        for (var attempt = 1; ; attempt++)
        {
            var plain = await export(Path);
            var queried = await export($"{Path}?game=mtg&sort=name");
            if (attempt == 3 || ExportedAt(plain) == ExportedAt(queried))
            {
                return (plain, queried);
            }
        }
    }

    private static string? ExportedAt(byte[] file)
    {
        using var document = JsonDocument.Parse(file);
        return document.RootElement.GetProperty(Members.ExportedAt).GetString();
    }

    private static async Task<byte[]> FileAsync(HttpResponseMessage response)
    {
        var bytes = await response.Content.ReadAsByteArrayAsync(Cancellation);
        Assert.True(response.StatusCode == System.Net.HttpStatusCode.OK, $"{response.StatusCode}: {Encoding.UTF8.GetString(bytes)}");
        Assert.Equal(MediaType, response.Content.Headers.ContentType?.ToString());
        Assert.Matches(
            "^attachment; filename=\"grimoire-[0-9]{4}-[0-9]{2}-[0-9]{2}\\.grimoirebackup\"$",
            Assert.Single(response.Content.Headers.GetValues("Content-Disposition")));
        Assert.Equal("no-store", Assert.Single(response.Headers.GetValues("Cache-Control")));
        Assert.Null(response.Headers.ETag);
        return bytes;
    }

    private static GrimoireBackupExportProvider Provider { get; } = new();

    private static CollectionExportPipeline Pipeline(
        CollectionTestDatabase database,
        TimeProvider clock,
        IDbContextFactory<CollectionDbContext>? contexts = null) =>
        new(contexts ?? database.Contexts, new CollectionExportActivity(), clock, database.Logger<CollectionExportPipeline>());

    private static void AssertBytes(byte[] expected, byte[] actual) =>
        Assert.True(expected.AsSpan().SequenceEqual(actual), $"Expected:\n{Encoding.UTF8.GetString(expected)}\nActual:\n{Encoding.UTF8.GetString(actual)}");

    private static async Task InsertAsync(CollectionTestDatabase database, Guid owner, IEnumerable<CollectionBackupCopy> copies)
    {
        await using var connection = await database.Catalog.OpenAdminAsync(Cancellation);
        foreach (var copy in copies)
        {
            await using var command = new NpgsqlCommand(
                """
                INSERT INTO public.cards (id, game, name, set_code, collector_number, quantity, finish, condition,
                                          notes, catalog_print_id, user_id, inserted_at, updated_at)
                VALUES (@id, @game, @name, @set_code, @collector_number, 1, @finish, @condition,
                        @notes, @print, @owner, @inserted_at, @updated_at)
                """,
                connection);
            command.Parameters.AddWithValue("id", copy.Id);
            command.Parameters.AddWithValue("game", copy.Game);
            command.Parameters.AddWithValue("name", copy.Name);
            command.Parameters.AddWithValue("set_code", NpgsqlTypes.NpgsqlDbType.Varchar, (object?)copy.SetCode ?? DBNull.Value);
            command.Parameters.AddWithValue("collector_number", NpgsqlTypes.NpgsqlDbType.Varchar, (object?)copy.CollectorNumber ?? DBNull.Value);
            command.Parameters.AddWithValue("finish", copy.Finish);
            command.Parameters.AddWithValue("condition", copy.Condition);
            command.Parameters.AddWithValue("notes", NpgsqlTypes.NpgsqlDbType.Varchar, (object?)copy.Notes ?? DBNull.Value);
            command.Parameters.AddWithValue("print", NpgsqlTypes.NpgsqlDbType.Uuid, (object?)copy.CatalogPrintId ?? DBNull.Value);
            command.Parameters.AddWithValue("owner", owner);
            command.Parameters.AddWithValue("inserted_at", NpgsqlTypes.NpgsqlDbType.Timestamp, DateTime.SpecifyKind(copy.InsertedAt, DateTimeKind.Unspecified));
            command.Parameters.AddWithValue("updated_at", NpgsqlTypes.NpgsqlDbType.Timestamp, DateTime.SpecifyKind(copy.UpdatedAt, DateTimeKind.Unspecified));
            await command.ExecuteNonQueryAsync(Cancellation);
        }
    }

    private static Task InsertManyAsync(CollectionTestDatabase database, Guid owner, int count) =>
        database.Catalog.ExecuteAsync(
            $"""
            INSERT INTO public.cards (id, game, name, set_code, collector_number, quantity, finish, condition,
                                      notes, catalog_print_id, user_id, inserted_at, updated_at)
            SELECT gen_random_uuid(), 'mtg', 'Copy ' || n, 'LDG', n::text, 1, 'nonfoil', 'near_mint',
                   NULL, NULL, '{owner}', TIMESTAMP '2026-06-01 10:00:00', TIMESTAMP '2026-06-01 10:00:00'
            FROM pg_catalog.generate_series(1, {count}) AS n
            """,
            Cancellation);

    // Web-role backends of this database inside a transaction (open or aborted), so a leaked export transaction shows.
    private static Task<long> TransactionsOpenAsync(CollectionTestDatabase database) =>
        database.Catalog.ScalarAsync<long>(
            $"""
            SELECT count(*) FROM pg_catalog.pg_stat_activity
            WHERE datname = pg_catalog.current_database() AND usename = '{PostgreSqlFixture.WebRole}'
              AND state IN ('active', 'idle in transaction', 'idle in transaction (aborted)')
            """,
            Cancellation);

    // Web-role backends of this database idle in a pool.
    private static Task<long> IdleWebConnectionsAsync(CollectionTestDatabase database) =>
        database.Catalog.ScalarAsync<long>(
            $"""
            SELECT count(*) FROM pg_catalog.pg_stat_activity
            WHERE datname = pg_catalog.current_database() AND usename = '{PostgreSqlFixture.WebRole}' AND state = 'idle'
            """,
            Cancellation);

    /// <summary>Compares summaries by value, the left-out list included.</summary>
    private sealed class SummaryComparer : IEqualityComparer<CollectionExportSummary>
    {
        public static SummaryComparer Instance { get; } = new();

        public bool Equals(CollectionExportSummary? x, CollectionExportSummary? y) =>
            x is not null && y is not null && x.Copies == y.Copies && x.CopiesIncluded == y.CopiesIncluded && x.LeftOut.SequenceEqual(y.LeftOut);

        public int GetHashCode(CollectionExportSummary obj) => HashCode.Combine(obj.Copies, obj.CopiesIncluded);
    }

    /// <summary>A clock that moves <paramref name="step"/> on every reading after the first.</summary>
    private sealed class SteppingClock(DateTimeOffset start, TimeSpan step) : TimeProvider
    {
        private int _readings;

        public int Readings => Volatile.Read(ref _readings);

        public override DateTimeOffset GetUtcNow() => start + (step * (Interlocked.Increment(ref _readings) - 1));
    }

    /// <summary>The export response as the pipeline sees it: the headers asked for, the body, and whether it was aborted.</summary>
    internal sealed class RecordingResponse(int stallFlush = 0) : ICollectionExportResponse
    {
        public List<(string MediaType, string FileName)> Started { get; } = [];

        public bool Aborted { get; private set; }

        public RecordingStream Body { get; } = new(stallFlush);

        Stream ICollectionExportResponse.Body => Body;

        public byte[] Bytes => Body.ToArray();

        public Task StartAsync(string mediaType, string fileName, CancellationToken cancellationToken)
        {
            Started.Add((mediaType, fileName));
            return Task.CompletedTask;
        }

        public void Abort() => Aborted = true;
    }

    /// <summary>
    /// A memory stream that counts completed flushes and the copies each one carried (the
    /// lines starting <c>{"id":</c>), and can stall its <paramref name="stallFlush"/>th flush
    /// until the flush's token is cancelled.
    /// </summary>
    internal sealed class RecordingStream(int stallFlush) : MemoryStream
    {
        private int _flushesStarted;
        private long _flushedLength;

        public int Flushes { get; private set; }

        public List<int> CopiesPerFlush { get; } = [];

        public TaskCompletionSource Stalled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async Task FlushAsync(CancellationToken cancellationToken)
        {
            if (++_flushesStarted == stallFlush)
            {
                Stalled.TrySetResult();
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }

            cancellationToken.ThrowIfCancellationRequested();
            var flushed = Encoding.UTF8.GetString(GetBuffer(), (int)_flushedLength, (int)(Length - _flushedLength));
            CopiesPerFlush.Add(flushed.Split('\n').Count(static line => line.StartsWith("{\"id\":", StringComparison.Ordinal)));
            _flushedLength = Length;
            Flushes++;
        }
    }

    /// <summary>
    /// The test database's context factory, with each data reader wrapped so that its read
    /// after <c>failAfterRows</c> rows throws a database exception.
    /// </summary>
    internal sealed class FaultingContextFactory : IDbContextFactory<CollectionDbContext>
    {
        private readonly DbContextOptions<CollectionDbContext> _options;
        private int _faults;

        public FaultingContextFactory(CollectionTestDatabase database, int failAfterRows)
        {
            var builder = new DbContextOptionsBuilder<CollectionDbContext>();
            CollectionDbContextOptions.Configure(builder, database.Fixture.WebConnectionString);
            builder.AddInterceptors(
                database.Catalog.Services.GetRequiredService<ReadOnlyCommandInterceptor>(),
                new FaultingReaderInterceptor(failAfterRows, () => Interlocked.Increment(ref _faults)));
            _options = builder.Options;
        }

        public int Faults => Volatile.Read(ref _faults);

        public CollectionDbContext CreateDbContext() => new(_options);
    }

    private sealed class FaultingReaderInterceptor(int failAfterRows, Action faulted) : DbCommandInterceptor
    {
        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<DbDataReader>(new FaultingDataReader(result, failAfterRows, faulted));
    }

    /// <summary>Delegates to <c>inner</c> until its read after <c>failAfterRows</c> rows, which throws.</summary>
    private sealed class FaultingDataReader(DbDataReader inner, int failAfterRows, Action faulted) : DbDataReader
    {
        private int _rows;

        public override int Depth => inner.Depth;

        public override int FieldCount => inner.FieldCount;

        public override bool HasRows => inner.HasRows;

        public override bool IsClosed => inner.IsClosed;

        public override int RecordsAffected => inner.RecordsAffected;

        public override object this[int ordinal] => inner[ordinal];

        public override object this[string name] => inner[name];

        public override bool Read() => Next() && inner.Read();

        public override async Task<bool> ReadAsync(CancellationToken cancellationToken) =>
            Next() && await inner.ReadAsync(cancellationToken);

        public override bool NextResult() => inner.NextResult();

        public override Task<bool> NextResultAsync(CancellationToken cancellationToken) => inner.NextResultAsync(cancellationToken);

        public override bool GetBoolean(int ordinal) => inner.GetBoolean(ordinal);

        public override byte GetByte(int ordinal) => inner.GetByte(ordinal);

        public override long GetBytes(int ordinal, long dataOffset, byte[]? buffer, int bufferOffset, int length) =>
            inner.GetBytes(ordinal, dataOffset, buffer, bufferOffset, length);

        public override char GetChar(int ordinal) => inner.GetChar(ordinal);

        public override long GetChars(int ordinal, long dataOffset, char[]? buffer, int bufferOffset, int length) =>
            inner.GetChars(ordinal, dataOffset, buffer, bufferOffset, length);

        public override string GetDataTypeName(int ordinal) => inner.GetDataTypeName(ordinal);

        public override DateTime GetDateTime(int ordinal) => inner.GetDateTime(ordinal);

        public override decimal GetDecimal(int ordinal) => inner.GetDecimal(ordinal);

        public override double GetDouble(int ordinal) => inner.GetDouble(ordinal);

        public override Type GetFieldType(int ordinal) => inner.GetFieldType(ordinal);

        public override float GetFloat(int ordinal) => inner.GetFloat(ordinal);

        public override Guid GetGuid(int ordinal) => inner.GetGuid(ordinal);

        public override short GetInt16(int ordinal) => inner.GetInt16(ordinal);

        public override int GetInt32(int ordinal) => inner.GetInt32(ordinal);

        public override long GetInt64(int ordinal) => inner.GetInt64(ordinal);

        public override string GetName(int ordinal) => inner.GetName(ordinal);

        public override int GetOrdinal(string name) => inner.GetOrdinal(name);

        public override string GetString(int ordinal) => inner.GetString(ordinal);

        public override object GetValue(int ordinal) => inner.GetValue(ordinal);

        public override int GetValues(object[] values) => inner.GetValues(values);

        public override bool IsDBNull(int ordinal) => inner.IsDBNull(ordinal);

        public override Task<bool> IsDBNullAsync(int ordinal, CancellationToken cancellationToken) => inner.IsDBNullAsync(ordinal, cancellationToken);

        public override T GetFieldValue<T>(int ordinal) => inner.GetFieldValue<T>(ordinal);

        public override Task<T> GetFieldValueAsync<T>(int ordinal, CancellationToken cancellationToken) =>
            inner.GetFieldValueAsync<T>(ordinal, cancellationToken);

        public override System.Collections.IEnumerator GetEnumerator() => ((System.Collections.IEnumerable)inner).GetEnumerator();

        public override DataTable? GetSchemaTable() => inner.GetSchemaTable();

        public override void Close() => inner.Close();

        public override async ValueTask DisposeAsync()
        {
            await inner.DisposeAsync();
            await base.DisposeAsync();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                inner.Dispose();
            }

            base.Dispose(disposing);
        }

        private bool Next()
        {
            if (++_rows > failAfterRows)
            {
                faulted();
                throw new PostgresException("terminating connection due to administrator command", "FATAL", "FATAL", "57P01");
            }

            return true;
        }
    }
}
