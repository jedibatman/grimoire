using System.Text.Json;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Collection.Internal.Backup;
using Grimoire.Server.Features.Collection.Internal.Mutation;
using Grimoire.Server.Features.Collection.Internal.Persistence;
using Grimoire.Server.Features.Collection.Internal.Portability;
using Grimoire.Server.Features.Collection.Internal.Reading;
using Grimoire.Server.Infrastructure.Diagnostics;
using Grimoire.Server.IntegrationTests.Collection.Backup;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace Grimoire.Server.IntegrationTests.Collection.Portability;

/// <summary>
/// When an export counts as running (design, Decision 21 and Global Constraints, Export In
/// Progress Notice), through <see cref="CollectionExportPipeline"/> with the Grimoire backup
/// export over a migrated database, for both transport tokens: from before the headers and
/// the first write, through a stalled flush, until <c>ExportAsync</c> returns, however it ends;
/// and a change the owner makes meanwhile commits without waiting and is not in that export.
/// </summary>
[Collection(CollectionDomainPostgreSqlTestGroup.Name)]
public sealed class CollectionExportActivityPostgreSqlTests(PostgreSqlFixture fixture)
{
    private static readonly DateTimeOffset Now = new(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);

    private static readonly GrimoireBackupExportProvider Provider = new();

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public static TheoryData<string> Transports =>
        [DiagnosticEvents.CollectionPublicTransport, DiagnosticEvents.CollectionBrowserTransport];

    /// <summary>Running at the headers, at the first write, and through a stalled flush; not running once the whole file is written.</summary>
    [Theory]
    [MemberData(nameof(Transports))]
    public async Task AnExportRunsFromBeforeItsHeadersUntilItsLastFlush(string transport)
    {
        await using var database = await CollectionTestDatabase.CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        await InsertAsync(database, owner, 1_500);
        var activity = new CollectionExportActivity();
        var response = new ObservingResponse(activity, owner, stallFlush: 1);

        var export = Task.Run(() => Pipeline(database, activity).ExportAsync(Provider, owner, transport, response, Cancellation), Cancellation);
        await response.Body.Stalled.Task.WaitAsync(TimeSpan.FromSeconds(60), Cancellation);
        Assert.True(activity.IsRunning(owner));
        response.Body.Release.SetResult();
        await export.WaitAsync(TimeSpan.FromSeconds(60), Cancellation);

        Assert.True(response.RunningAtStart);
        Assert.True(response.Body.RunningAtFirstWrite);
        Assert.False(response.Aborted);
        Assert.Equal(2, response.Body.Flushes);
        Assert.False(activity.IsRunning(owner));
    }

    [Theory]
    [MemberData(nameof(Transports))]
    public async Task AFaultAfterTheFirstFlushEndsTheExport(string transport)
    {
        await using var database = await CollectionTestDatabase.CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        await InsertAsync(database, owner, 2_500);
        var contexts = new CollectionBackupExportPostgreSqlTests.FaultingContextFactory(database, failAfterRows: 1_500);
        var activity = new CollectionExportActivity();
        var response = new ObservingResponse(activity, owner);

        await Pipeline(database, activity, contexts: contexts).ExportAsync(Provider, owner, transport, response, Cancellation);

        Assert.Equal(1, contexts.Faults);
        Assert.True(response.Aborted);
        Assert.Contains("reason=database", Aborted(database), StringComparison.Ordinal);
        Assert.True(response.RunningAtStart);
        Assert.False(activity.IsRunning(owner));
    }

    [Theory]
    [MemberData(nameof(Transports))]
    public async Task TheFlushTimeoutEndsTheExport(string transport)
    {
        await using var database = await CollectionTestDatabase.CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        await InsertAsync(database, owner, 1_500);
        var clock = new FakeTimeProvider(Now);
        var activity = new CollectionExportActivity();
        var response = new ObservingResponse(activity, owner, stallFlush: 1);

        var export = Task.Run(() => Pipeline(database, activity, clock).ExportAsync(Provider, owner, transport, response, Cancellation), Cancellation);
        await response.Body.Stalled.Task.WaitAsync(TimeSpan.FromSeconds(60), Cancellation);
        Assert.True(activity.IsRunning(owner));
        clock.Advance(CollectionExportPipeline.FlushTimeout);
        await export.WaitAsync(TimeSpan.FromSeconds(60), Cancellation);

        Assert.True(response.Aborted);
        Assert.Contains("reason=write_timeout", Aborted(database), StringComparison.Ordinal);
        Assert.False(activity.IsRunning(owner));
    }

    [Theory]
    [MemberData(nameof(Transports))]
    public async Task AClientAbortEndsTheExport(string transport)
    {
        await using var database = await CollectionTestDatabase.CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        await InsertAsync(database, owner, 1_500);
        using var client = CancellationTokenSource.CreateLinkedTokenSource(Cancellation);
        var activity = new CollectionExportActivity();
        var response = new ObservingResponse(activity, owner, stallFlush: 1);

        var export = Task.Run(() => Pipeline(database, activity).ExportAsync(Provider, owner, transport, response, client.Token), Cancellation);
        await response.Body.Stalled.Task.WaitAsync(TimeSpan.FromSeconds(60), Cancellation);
        Assert.True(activity.IsRunning(owner));
        await client.CancelAsync();
        await export.WaitAsync(TimeSpan.FromSeconds(60), Cancellation);

        Assert.True(response.Aborted);
        Assert.Contains("reason=client_disconnected", Aborted(database), StringComparison.Ordinal);
        Assert.False(activity.IsRunning(owner));
    }

    [Theory]
    [MemberData(nameof(Transports))]
    public async Task AFailureBeforeTheHeadersEndsTheExport(string transport)
    {
        await using var database = await CollectionTestDatabase.CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        var activity = new CollectionExportActivity();
        var contexts = new ThrowingContextFactory(activity, owner);
        var response = new ObservingResponse(activity, owner);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => Pipeline(database, activity, contexts: contexts).ExportAsync(Provider, owner, transport, response, Cancellation));

        Assert.True(contexts.RunningWhenCalled);
        Assert.Null(response.RunningAtStart);
        Assert.False(activity.IsRunning(owner));
    }

    [Theory]
    [MemberData(nameof(Transports))]
    public async Task AnotherOwnersExportNeverMakesTheOwnerRunning(string transport)
    {
        await using var database = await CollectionTestDatabase.CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        var other = await database.AddOwnerAsync(Cancellation);
        await InsertAsync(database, other, 1_500);
        var activity = new CollectionExportActivity();
        var response = new ObservingResponse(activity, owner, stallFlush: 1);

        var export = Task.Run(() => Pipeline(database, activity).ExportAsync(Provider, other, transport, response, Cancellation), Cancellation);
        await response.Body.Stalled.Task.WaitAsync(TimeSpan.FromSeconds(60), Cancellation);
        Assert.True(activity.IsRunning(other));
        Assert.False(activity.IsRunning(owner));
        response.Body.Release.SetResult();
        await export.WaitAsync(TimeSpan.FromSeconds(60), Cancellation);

        Assert.False(response.RunningAtStart);
        Assert.False(response.Body.RunningAtFirstWrite);
        Assert.False(activity.IsRunning(other));
    }

    /// <summary>
    /// While the first flush of 1,000 copies is stalled, the owner creates a copy and deletes a
    /// group, both sorting after that chunk: each commits without waiting, the export once
    /// released holds the deleted copy and not the created one, and an export started after
    /// both holds the created copy and not the deleted one.
    /// </summary>
    [Theory]
    [MemberData(nameof(Transports))]
    public async Task ChangesDuringAnExportCommitAtOnceAndAreNotInIt(string transport)
    {
        await using var database = await CollectionTestDatabase.CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        await InsertAsync(database, owner, 1_000);
        var deleted = Guid.Parse("00000000-0000-4000-8000-000000001001");
        await database.Catalog.ExecuteAsync(
            $"""
            INSERT INTO public.cards (id, game, name, set_code, collector_number, quantity, finish, condition,
                                      notes, catalog_print_id, user_id, inserted_at, updated_at)
            VALUES ('{deleted}', 'other', 'Deleted Card', NULL, NULL, 1, 'nonfoil', 'near_mint',
                    NULL, NULL, '{owner}', TIMESTAMP '2026-06-01 10:00:00', TIMESTAMP '2026-06-01 10:00:00')
            """,
            Cancellation);
        var activity = new CollectionExportActivity();
        var pipeline = Pipeline(database, activity);
        var response = new ObservingResponse(activity, owner, stallFlush: 1);

        var export = Task.Run(() => pipeline.ExportAsync(Provider, owner, transport, response, Cancellation), Cancellation);
        await response.Body.Stalled.Task.WaitAsync(TimeSpan.FromSeconds(60), Cancellation);
        var mutations = database.Mutations();
        var created = Assert.IsType<CollectionMutationOutcome.Succeeded>(await mutations.CreateAsync(
            owner,
            JsonElement.Parse("""{"game":"other","name":"Created Card","quantity":1,"finish":"nonfoil"}"""),
            DiagnosticEvents.CollectionBrowserTransport,
            DisplayLocales.EnglishUnitedStates,
            Cancellation).WaitAsync(TimeSpan.FromSeconds(30), Cancellation));
        var createdId = Assert.Single(created.AddedCopyIds);
        Assert.True(CollectionBackupFormat.IdOrder.Compare(createdId, Guid.Parse("00000000-0000-4000-8000-000000001000")) > 0);
        Assert.IsType<CollectionMutationOutcome.Deleted>(await mutations.DeleteAsync(
            owner,
            deleted,
            DiagnosticEvents.CollectionBrowserTransport,
            Cancellation).WaitAsync(TimeSpan.FromSeconds(30), Cancellation));
        Assert.False(export.IsCompleted);
        response.Body.Release.SetResult();
        await export.WaitAsync(TimeSpan.FromSeconds(60), Cancellation);

        var during = Ids(response.Body.ToArray());
        Assert.Equal(1_001, during.Count);
        Assert.Contains(deleted, during);
        Assert.DoesNotContain(createdId, during);

        var after = new ObservingResponse(activity, owner);
        await pipeline.ExportAsync(Provider, owner, transport, after, Cancellation);
        var later = Ids(after.Body.ToArray());
        Assert.Equal(1_001, later.Count);
        Assert.Contains(createdId, later);
        Assert.DoesNotContain(deleted, later);
    }

    private static CollectionExportPipeline Pipeline(
        CollectionTestDatabase database,
        CollectionExportActivity activity,
        TimeProvider? clock = null,
        IDbContextFactory<CollectionDbContext>? contexts = null) =>
        new(contexts ?? database.Contexts, activity, clock ?? new FakeTimeProvider(Now), database.Logger<CollectionExportPipeline>());

    /// <summary>Seeds <paramref name="count"/> copies whose ids sort in number order, <c>…000000000001</c> first.</summary>
    private static Task InsertAsync(CollectionTestDatabase database, Guid owner, int count) =>
        database.Catalog.ExecuteAsync(
            $"""
            INSERT INTO public.cards (id, game, name, set_code, collector_number, quantity, finish, condition,
                                      notes, catalog_print_id, user_id, inserted_at, updated_at)
            SELECT ('00000000-0000-4000-8000-' || pg_catalog.lpad(n::text, 12, '0'))::uuid,
                   'mtg', 'Copy ' || n, 'LDG', n::text, 1, 'nonfoil', 'near_mint',
                   NULL, NULL, '{owner}', TIMESTAMP '2026-06-01 10:00:00', TIMESTAMP '2026-06-01 10:00:00'
            FROM pg_catalog.generate_series(1, {count}) AS n
            """,
            Cancellation);

    private static string Aborted(CollectionTestDatabase database) =>
        Assert.Single(database.Catalog.Logs.Entries, static entry => entry.EventId.Id == 1751).Message;

    private static HashSet<Guid> Ids(byte[] file)
    {
        var document = CollectionBackupReader.Read(file);
        Assert.Null(document.FileIssue);
        return [.. document.Rows.Select(static row => row.CopyId!.Value)];
    }

    /// <summary>
    /// A response that records whether the owner's export was running when its headers were
    /// sent, and a body that records it at the first write and can stall one flush until
    /// released or cancelled.
    /// </summary>
    private sealed class ObservingResponse(CollectionExportActivity activity, Guid owner, int stallFlush = 0) : ICollectionExportResponse
    {
        public ObservingStream Body { get; } = new(activity, owner, stallFlush);

        Stream ICollectionExportResponse.Body => Body;

        public bool? RunningAtStart { get; private set; }

        public bool Aborted { get; private set; }

        public Task StartAsync(string mediaType, string fileName, CancellationToken cancellationToken)
        {
            RunningAtStart = activity.IsRunning(owner);
            return Task.CompletedTask;
        }

        public void Abort() => Aborted = true;
    }

    private sealed class ObservingStream(CollectionExportActivity activity, Guid owner, int stallFlush) : MemoryStream
    {
        private int _flushesStarted;

        public bool? RunningAtFirstWrite { get; private set; }

        public int Flushes { get; private set; }

        public TaskCompletionSource Stalled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            RunningAtFirstWrite ??= activity.IsRunning(owner);
            return base.WriteAsync(buffer, cancellationToken);
        }

        public override async Task FlushAsync(CancellationToken cancellationToken)
        {
            if (++_flushesStarted == stallFlush)
            {
                Stalled.TrySetResult();
                await Release.Task.WaitAsync(cancellationToken);
            }

            cancellationToken.ThrowIfCancellationRequested();
            Flushes++;
        }
    }

    /// <summary>A context factory that fails before the export's transaction, noting whether the owner was running then.</summary>
    private sealed class ThrowingContextFactory(CollectionExportActivity activity, Guid owner) : IDbContextFactory<CollectionDbContext>
    {
        public bool? RunningWhenCalled { get; private set; }

        public CollectionDbContext CreateDbContext()
        {
            RunningWhenCalled = activity.IsRunning(owner);
            throw new InvalidOperationException("The context factory failed.");
        }
    }
}
