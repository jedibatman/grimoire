using Grimoire.Server.Features.Analytics.Internal.Capture;
using Grimoire.Server.Features.Analytics.Internal.Jobs;
using Grimoire.Server.Features.Analytics.Internal.Persistence;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Collection.Contracts;
using Grimoire.Server.Features.Collection.Internal.Mutation;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.Database;
using Grimoire.Server.IntegrationTests.Analytics.Persistence;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using static Grimoire.Server.IntegrationTests.Collection.CollectionTestDatabase;

namespace Grimoire.Server.IntegrationTests.Analytics.Capture;

/// <summary>
/// Snapshot capture against PostgreSQL 16, through the capture service and through the
/// collection observer subscriber, which each host here registers itself: the capture,
/// refresh, and empty-collection scenarios, serialization, atomicity under injected faults,
/// the unavailable reader and the closed gate, the retry enqueue, large collections, owner
/// independence, unchanged recaptures, and the key-merge rule.
/// </summary>
[Collection(AnalyticsCapturePostgreSqlTestGroup.Name)]
public sealed class AnalyticsSnapshotCapturePostgreSqlTests(PostgreSqlFixture fixture)
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private static string PricedCard(int quantity) =>
        $$"""{"catalog_print_id":"{{P2}}","quantity":{{quantity}},"finish":"nonfoil"}""";

    private const string ManualCard = """{"game":"pokemon","name":"Pika","quantity":3,"finish":"foil"}""";

    // Scenarios.

    [Fact]
    public async Task ACreateCapturesTodaysSnapshotFromTheGroupedCollection()
    {
        await using var world = await AnalyticsCaptureWorld.CreateAsync(fixture, Cancellation);
        var owner = await world.AddOwnerAsync(Cancellation);

        await world.CreateAsync(owner, PricedCard(2), Cancellation);
        var first = Assert.IsType<StoredSnapshot>(await world.SnapshotAsync(owner, Cancellation));
        await world.CreateAsync(owner, ManualCard, Cancellation);

        var header = Assert.IsType<StoredSnapshot>(await world.SnapshotAsync(owner, Cancellation));
        Assert.Equal((first.Id, AnalyticsCaptureSources.CollectionCreate), (header.Id, header.CaptureSource));
        Assert.Equal((2, 5, 4.00m), (header.UniqueCards, header.TotalCopies, header.TotalValueUsd));
        await world.AssertSnapshotMatchesCollectionAsync(owner, Cancellation);

        var positions = await world.PositionsAsync(owner, Cancellation);
        var priced = Assert.Single(positions, static position => position.CatalogPrintId == P2);
        Assert.Equal(("priced", 2, 2.00m, 4.00m), (priced.ValuationStatus, priced.CopyCount, priced.UnitPriceUsd, priced.EstimatedValueUsd));
        // Stored at the scale the valuation produced: 2.00 * (2 * 1.00).
        Assert.Equal((2, 4), (priced.UnitPriceUsd!.Value.Scale, priced.EstimatedValueUsd!.Value.Scale));
        var manual = Assert.Single(positions, static position => position.CatalogPrintId is null);
        Assert.Equal(("missing_price", (decimal?)null), (manual.ValuationStatus, manual.EstimatedValueUsd));
        Assert.Equal(new DateTime(2026, 11, 20, 9, 30, 15), header.UpdatedAt);
        Assert.Equal((1, 1), (world.EventCount(2010), world.EventCount(2011)));
    }

    [Fact]
    public async Task ALaterUpdateRefreshesTheSameHeaderInPlace()
    {
        await using var world = await AnalyticsCaptureWorld.CreateAsync(fixture, Cancellation);
        var owner = await world.AddOwnerAsync(Cancellation);
        var cardId = await world.CreateAsync(owner, PricedCard(2), Cancellation);
        var before = Assert.IsType<StoredSnapshot>(await world.SnapshotAsync(owner, Cancellation));

        world.Clock.Advance(TimeSpan.FromHours(3) + TimeSpan.FromMilliseconds(900));
        Assert.IsType<CollectionMutationOutcome.Succeeded>(await world.Mutations.UpdateAsync(
            owner, cardId, Json("""{"quantity":4}"""), AnalyticsCaptureWorld.Transport, AnalyticsCaptureWorld.Locale, Cancellation));

        var after = Assert.IsType<StoredSnapshot>(await world.SnapshotAsync(owner, Cancellation));
        Assert.Equal((before.Id, before.InsertedAt), (after.Id, after.InsertedAt));
        Assert.Equal(AnalyticsCaptureSources.CollectionUpdate, after.CaptureSource);
        Assert.Equal(new DateTime(2026, 11, 20, 12, 30, 15), after.UpdatedAt);
        Assert.Equal((4, 8.00m), (after.TotalCopies, after.TotalValueUsd));
        await world.AssertSnapshotMatchesCollectionAsync(owner, Cancellation);
        Assert.Equal(1, world.EventCount(2011));
    }

    [Fact]
    public async Task DeletingTheLastCardStoresAZeroHeaderWithNoPositions()
    {
        await using var world = await AnalyticsCaptureWorld.CreateAsync(fixture, Cancellation);
        var owner = await world.AddOwnerAsync(Cancellation);
        var cardId = await world.CreateAsync(owner, PricedCard(1), Cancellation);

        Assert.IsType<CollectionMutationOutcome.Deleted>(
            await world.Mutations.DeleteAsync(owner, cardId, AnalyticsCaptureWorld.Transport, Cancellation));

        var header = Assert.IsType<StoredSnapshot>(await world.SnapshotAsync(owner, Cancellation));
        Assert.Equal(
            (AnalyticsCaptureSources.CollectionDelete, 0m, 0, 0, 0, 0, 0),
            (header.CaptureSource, header.TotalValueUsd, header.TotalCopies, header.UniqueCards, header.PricedGroups,
                header.MissingFinishGroups, header.MissingPriceGroups));
        Assert.Empty(await world.PositionsAsync(owner, Cancellation));
    }

    /// <summary>The activation gate: with analytics absent, a mutation still succeeds and its capture skips with 2013.</summary>
    [Fact]
    public async Task AClosedGateSkipsThePostMutationCaptureWithEvent2013()
    {
        await using var world = await AnalyticsCaptureWorld.CreateAsync(fixture, Cancellation);
        var owner = await world.AddOwnerAsync(Cancellation);
        await AnalyticsPersistenceTestSupport.SetAnalyticsRowAsync(fixture, null, Cancellation);

        await world.CreateAsync(owner, PricedCard(2), Cancellation);

        Assert.Equal(2, (await world.Collection.CopiesAsync(Cancellation, owner)).Count(static copy => copy.CatalogPrintId == P2));
        var skipped = Assert.Single(world.Events(2013));
        Assert.Equal(
            ("skipped", AnalyticsCaptureSources.CollectionCreate, "absent", "2026-11-20"),
            ((string?)skipped.Properties["outcome"], (string?)skipped.Properties["source"], (string?)skipped.Properties["state"],
                (string?)skipped.Properties["snapshotDate"]));
        Assert.Equal(0, await AnalyticsCaptureRows.CountAsync(fixture, "public.collection_value_snapshots", Cancellation));
        Assert.Empty(await world.RetryJobsAsync(Cancellation));
        Assert.Equal((0, 0, 0), (world.EventCount(2010), world.EventCount(2012), world.EventCount(2014)));

        await AnalyticsPersistenceTestSupport.SetAnalyticsRowAsync(fixture, "2", Cancellation);
        await world.CreateAsync(owner, ManualCard, Cancellation);
        Assert.Equal("incompatible", (string?)world.Events(2013)[1].Properties["state"]);
    }

    // Serialization, atomicity, failure stages, scale, owner independence, and the key-merge rule.

    /// <summary>
    /// A capture holding the owner lock with the first state read, a second mutation,
    /// and a second capture that must wait for the lock and read afterwards; the later state
    /// wins.
    /// </summary>
    [Fact]
    public async Task TwoConcurrentCapturesOfOneOwnerLeaveTheLaterState()
    {
        await using var world = await AnalyticsCaptureWorld.CreateAsync(fixture, Cancellation);
        var owner = await world.AddOwnerAsync(Cancellation);
        await world.Collection.InsertCopiesAsync(owner, 2, Cancellation, printId: P2, collectorNumber: "162");
        var held = world.Faults.HoldOnce(AnalyticsCaptureFaultPoint.AfterRead, owner);

        var first = Background(() => world.Capture.CaptureAsync(owner, AnalyticsCaptureSources.CollectionCreate, null, Cancellation));
        await held.WaitReachedAsync(Cancellation);
        await world.Collection.InsertCopiesAsync(owner, 3, Cancellation, printId: P2, collectorNumber: "162");
        var second = Background(() => world.Capture.CaptureAsync(owner, AnalyticsCaptureSources.CollectionUpdate, null, Cancellation));
        await AnalyticsCaptureRows.WaitForCaptureLockWaitersAsync(fixture, 1, Cancellation);
        held.Open();

        Assert.Equal(AnalyticsSnapshotCaptureStatus.Captured, (await first).Status);
        Assert.Equal(AnalyticsSnapshotCaptureStatus.Deduplicated, (await second).Status);
        var header = Assert.IsType<StoredSnapshot>(await world.SnapshotAsync(owner, Cancellation));
        Assert.Equal((AnalyticsCaptureSources.CollectionUpdate, 5), (header.CaptureSource, header.TotalCopies));
        Assert.Equal(5, Assert.Single(await world.PositionsAsync(owner, Cancellation)).CopyCount);
    }

    /// <summary>A fault after the header upsert, after the positions, or just before commit changes nothing.</summary>
    [Theory]
    [InlineData(nameof(AnalyticsCaptureFaultPoint.AfterHeaderUpsert))]
    [InlineData(nameof(AnalyticsCaptureFaultPoint.AfterPositions))]
    [InlineData(nameof(AnalyticsCaptureFaultPoint.BeforeCommit))]
    public async Task AFaultPartwayThroughLeavesTheSnapshotExactlyAsItWas(string pointName)
    {
        var point = Enum.Parse<AnalyticsCaptureFaultPoint>(pointName);
        await using var world = await AnalyticsCaptureWorld.CreateAsync(fixture, Cancellation);
        var owner = await world.AddOwnerAsync(Cancellation);
        await world.Collection.InsertCopiesAsync(owner, 2, Cancellation, printId: P2, collectorNumber: "162");
        Assert.True((await world.Capture.CaptureAsync(owner, AnalyticsCaptureSources.CollectionCreate, null, Cancellation)).Succeeded);
        var header = await world.SnapshotAsync(owner, Cancellation);
        var positions = await world.PositionsAsync(owner, Cancellation);

        await world.Collection.InsertCopiesAsync(owner, 1, Cancellation, name: "Other Card", setCode: null, collectorNumber: null);
        world.Clock.Advance(TimeSpan.FromMinutes(5));
        world.Faults.ThrowOnce(point, owner);
        var outcome = await world.Capture.CaptureAsync(owner, AnalyticsCaptureSources.CollectionUpdate, null, Cancellation);

        Assert.Equal((AnalyticsSnapshotCaptureStatus.Failed, AnalyticsCaptureStages.Write, 2), (outcome.Status, outcome.FailureStage, outcome.GroupCount));
        Assert.Equal(header, await world.SnapshotAsync(owner, Cancellation));
        Assert.Equal(positions, await world.PositionsAsync(owner, Cancellation));
        var failed = Assert.Single(world.Events(2012));
        Assert.Equal(("write", "InvalidOperationException"), ((string?)failed.Properties["stage"], (string?)failed.Properties["errorType"]));
    }

    /// <summary>A reader answering unavailable writes nothing and fails at <c>collection-unavailable</c>.</summary>
    [Fact]
    public async Task AReaderAnsweringUnavailableWritesNothing()
    {
        await using var world = await AnalyticsCaptureWorld.CreateAsync(fixture, Cancellation);
        var owner = await world.AddOwnerAsync(Cancellation);
        var capture = ActivatorUtilities.CreateInstance<AnalyticsSnapshotCapture>(world.Services, new UnavailableCollectionReader());

        var outcome = await capture.CaptureAsync(owner, AnalyticsCaptureSources.CollectionCreate, null, Cancellation);

        Assert.Equal(
            (AnalyticsSnapshotCaptureStatus.Failed, AnalyticsCaptureStages.CollectionUnavailable, 0),
            (outcome.Status, outcome.FailureStage, outcome.GroupCount));
        Assert.Equal(0, await AnalyticsCaptureRows.CountAsync(fixture, "public.collection_value_snapshots", Cancellation));
        Assert.Equal(0, await AnalyticsCaptureRows.CountAsync(fixture, "public.collection_value_snapshot_positions", Cancellation));
        Assert.Equal("collection-unavailable", (string?)Assert.Single(world.Events(2012)).Properties["stage"]);
    }

    /// <summary>
    /// A fault with the owner lock held fails at <c>lock</c> before anything is read; a fault
    /// after the read fails at <c>read</c> and reports the groups it read. Neither writes a snapshot.
    /// </summary>
    [Theory]
    [InlineData(nameof(AnalyticsCaptureFaultPoint.AfterLock), "lock", 0)]
    [InlineData(nameof(AnalyticsCaptureFaultPoint.AfterRead), "read", 1)]
    public async Task AFaultBeforeTheWriteFailsAtItsOwnStage(string pointName, string stage, int groupCount)
    {
        var point = Enum.Parse<AnalyticsCaptureFaultPoint>(pointName);
        await using var world = await AnalyticsCaptureWorld.CreateAsync(fixture, Cancellation);
        var owner = await world.AddOwnerAsync(Cancellation);
        await world.Collection.InsertCopiesAsync(owner, 2, Cancellation, printId: P2, collectorNumber: "162");
        world.Faults.ThrowOnce(point, owner);

        var outcome = await world.Capture.CaptureAsync(owner, AnalyticsCaptureSources.CollectionCreate, null, Cancellation);

        Assert.Equal((AnalyticsSnapshotCaptureStatus.Failed, stage, groupCount), (outcome.Status, outcome.FailureStage, outcome.GroupCount));
        Assert.Null(await world.SnapshotAsync(owner, Cancellation));
        var failed = Assert.Single(world.Events(2012));
        Assert.Equal((stage, "InvalidOperationException"), ((string?)failed.Properties["stage"], (string?)failed.Properties["errorType"]));
    }

    /// <summary>
    /// A job completion that finds its attempt lost runs after the header and positions are
    /// written in the capture transaction; the capture rethrows it, those writes roll back, and
    /// no capture failure is logged.
    /// </summary>
    [Fact]
    public async Task ALostAttemptRollsTheCaptureBackAndRethrows()
    {
        await using var world = await AnalyticsCaptureWorld.CreateAsync(fixture, Cancellation);
        var owner = await world.AddOwnerAsync(Cancellation);
        await world.Collection.InsertCopiesAsync(owner, 2, Cancellation, printId: P2, collectorNumber: "162");
        Assert.True((await world.Capture.CaptureAsync(owner, AnalyticsCaptureSources.CollectionCreate, null, Cancellation)).Succeeded);
        var header = await world.SnapshotAsync(owner, Cancellation);
        var positions = await world.PositionsAsync(owner, Cancellation);

        await world.Collection.InsertCopiesAsync(owner, 1, Cancellation, name: "Other Card", setCode: null, collectorNumber: null);
        world.Clock.Advance(TimeSpan.FromMinutes(5));
        int? copiesInTransaction = null;
        await Assert.ThrowsAsync<Features.Operations.Contracts.JobAttemptLostException>(() => world.Capture.CaptureAsync(
            owner,
            AnalyticsCaptureSources.CollectionUpdate,
            async (transaction, cancellationToken) =>
            {
                await using var command = new NpgsqlCommand(
                    "SELECT total_copies FROM public.collection_value_snapshots WHERE user_id = @owner",
                    (NpgsqlConnection)transaction.Connection!,
                    (NpgsqlTransaction)transaction);
                command.Parameters.AddWithValue("owner", owner);
                copiesInTransaction = (int)(await command.ExecuteScalarAsync(cancellationToken))!;
                throw new Features.Operations.Contracts.JobAttemptLostException();
            },
            Cancellation));

        Assert.Equal(3, copiesInTransaction);
        Assert.Equal(header, await world.SnapshotAsync(owner, Cancellation));
        Assert.Equal(positions, await world.PositionsAsync(owner, Cancellation));
        Assert.Empty(world.Events(2012));
        Assert.Equal((1, 0), (world.EventCount(2010), world.EventCount(2011)));
    }

    /// <summary>A caller cancelling mid-capture fails it at <c>cancelled</c> and writes nothing.</summary>
    [Fact]
    public async Task ACallerCancellationFailsTheCaptureAtCancelled()
    {
        await using var world = await AnalyticsCaptureWorld.CreateAsync(fixture, Cancellation);
        var owner = await world.AddOwnerAsync(Cancellation);
        await world.Collection.InsertCopiesAsync(owner, 2, Cancellation, printId: P2, collectorNumber: "162");
        var held = world.Faults.HoldOnce(AnalyticsCaptureFaultPoint.AfterRead, owner);
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(Cancellation);

        var capture = Background(() => world.Capture.CaptureAsync(owner, AnalyticsCaptureSources.CollectionCreate, null, caller.Token));
        await held.WaitReachedAsync(Cancellation);
        await caller.CancelAsync();
        var outcome = await capture.WaitAsync(TimeSpan.FromSeconds(30), Cancellation);

        Assert.Equal(
            (AnalyticsSnapshotCaptureStatus.Failed, AnalyticsCaptureStages.Cancelled, 1),
            (outcome.Status, outcome.FailureStage, outcome.GroupCount));
        Assert.Null(await world.SnapshotAsync(owner, Cancellation));
        Assert.Equal("cancelled", (string?)Assert.Single(world.Events(2012)).Properties["stage"]);
    }

    /// <summary>
    /// A capture still running when its own time bound passes on the capture clock fails at
    /// <c>cancelled</c> though the caller never cancelled, and writes nothing.
    /// </summary>
    [Fact]
    public async Task ACaptureStillRunningAtItsTimeBoundFailsAtCancelled()
    {
        await using var world = await AnalyticsCaptureWorld.CreateAsync(fixture, Cancellation);
        var owner = await world.AddOwnerAsync(Cancellation);
        await world.Collection.InsertCopiesAsync(owner, 2, Cancellation, printId: P2, collectorNumber: "162");
        var held = world.Faults.HoldOnce(AnalyticsCaptureFaultPoint.AfterLock, owner);

        var capture = Background(() => world.Capture.CaptureAsync(owner, AnalyticsCaptureSources.CollectionCreate, null, Cancellation));
        await held.WaitReachedAsync(Cancellation);
        world.Clock.Advance(AnalyticsSnapshotCapture.TimeBound - TimeSpan.FromSeconds(1));
        Assert.False(capture.IsCompleted);
        world.Clock.Advance(TimeSpan.FromSeconds(1));
        var outcome = await capture.WaitAsync(TimeSpan.FromSeconds(30), Cancellation);

        Assert.Equal(
            (AnalyticsSnapshotCaptureStatus.Failed, AnalyticsCaptureStages.Cancelled, 0),
            (outcome.Status, outcome.FailureStage, outcome.GroupCount));
        Assert.False(Cancellation.IsCancellationRequested);
        Assert.Null(await world.SnapshotAsync(owner, Cancellation));
        Assert.Equal("cancelled", (string?)Assert.Single(world.Events(2012)).Properties["stage"]);
    }

    /// <summary>
    /// A failing capture after a committed mutation keeps the mutation and enqueues one
    /// retry; a second failure the same day shares it.
    /// </summary>
    [Fact]
    public async Task AFailingCaptureKeepsTheMutationAndSharesOneRetryForTheDay()
    {
        await using var world = await AnalyticsCaptureWorld.CreateAsync(fixture, Cancellation);
        var owner = await world.AddOwnerAsync(Cancellation);
        world.Faults.ThrowOnce(AnalyticsCaptureFaultPoint.AfterRead, owner);
        world.Faults.ThrowOnce(AnalyticsCaptureFaultPoint.AfterHeaderUpsert, owner);

        await world.CreateAsync(owner, PricedCard(2), Cancellation);
        await world.CreateAsync(owner, ManualCard, Cancellation);

        Assert.Equal(5, (await world.Collection.CopiesAsync(Cancellation, owner)).Count);
        Assert.Null(await world.SnapshotAsync(owner, Cancellation));
        var job = Assert.Single(await world.RetryJobsAsync(Cancellation));
        Assert.Equal(("available", 0, AnalyticsSnapshotCaptureJobs.Queue, 5), (job.State, job.Attempt, job.Queue, job.MaxAttempts));
        Assert.Equal((owner, "2026-11-20", AnalyticsCaptureSources.CollectionCreate), AnalyticsCaptureWorld.ParseArgs(job.Args));
        Assert.Equal($"{owner:D}:2026-11-20", job.UniqueKey);
        Assert.Equal(2, world.EventCount(2014));
        Assert.Equal(0, world.EventCount(2015));
        Assert.Equal(0, world.EventCount(2010));

        // A later capture that succeeds leaves the waiting retry alone; its own run then refreshes the same day.
        await world.CreateAsync(owner, ManualCard, Cancellation);
        Assert.NotNull(await world.SnapshotAsync(owner, Cancellation));
        Assert.Single(await world.RetryJobsAsync(Cancellation));
    }

    /// <summary>A retry enqueue that cannot run is only logged; the mutation still stands.</summary>
    [Fact]
    public async Task ARetryEnqueueFailureIsOnlyLogged()
    {
        await using var world = await AnalyticsCaptureWorld.CreateAsync(fixture, Cancellation);
        var owner = await world.AddOwnerAsync(Cancellation);
        world.Faults.ThrowOnce(AnalyticsCaptureFaultPoint.AfterRead, owner);
        await fixture.ExecuteAdminAsync("REVOKE INSERT ON grimoire_operations.jobs FROM grimoire_web", Cancellation);
        try
        {
            await world.CreateAsync(owner, PricedCard(1), Cancellation);
        }
        finally
        {
            await fixture.ExecuteAdminAsync("GRANT INSERT ON grimoire_operations.jobs TO grimoire_web", Cancellation);
        }

        Assert.Single(await world.Collection.CopiesAsync(Cancellation, owner));
        Assert.Empty(await world.RetryJobsAsync(Cancellation));
        var failed = Assert.Single(world.Events(2015));
        Assert.Equal("PostgresException", (string?)failed.Properties["errorType"]);
    }

    /// <summary>5,000 groups capture through <c>COPY</c> in one committed snapshot.</summary>
    [Fact]
    public async Task FiveThousandGroupsCaptureInOneSnapshot()
    {
        await using var world = await AnalyticsCaptureWorld.CreateAsync(fixture, Cancellation);
        var owner = await world.AddOwnerAsync(Cancellation);
        await world.Collection.Catalog.ExecuteAsync(
            $"""
            INSERT INTO public.cards (id, game, name, set_code, collector_number, quantity, finish, condition,
                                      notes, catalog_print_id, user_id, inserted_at, updated_at)
            SELECT gen_random_uuid(), 'mtg', 'Card ' || n, NULL, NULL, 1, 'nonfoil', 'near_mint',
                   NULL, NULL, '{owner}', '2026-01-01', '2026-01-01'
            FROM generate_series(1, 5000) AS n
            """,
            Cancellation);

        var outcome = await world.Capture.CaptureAsync(owner, AnalyticsCaptureSources.CollectionCreate, null, Cancellation);

        Assert.Equal((AnalyticsSnapshotCaptureStatus.Captured, 5000), (outcome.Status, outcome.GroupCount));
        var header = Assert.IsType<StoredSnapshot>(await world.SnapshotAsync(owner, Cancellation));
        Assert.Equal((5000, 5000, 5000), (header.UniqueCards, header.TotalCopies, header.MissingPriceGroups));
        var positions = await world.PositionsAsync(owner, Cancellation);
        Assert.Equal(5000, positions.Count);
        Assert.Equal(5000, positions.Select(static position => position.PositionKey).Distinct(StringComparer.Ordinal).Count());
    }

    /// <summary>A capture holding one owner's lock does not block another owner's capture.</summary>
    [Fact]
    public async Task CapturesOfTwoOwnersDoNotBlockEachOther()
    {
        await using var world = await AnalyticsCaptureWorld.CreateAsync(fixture, Cancellation);
        var first = await world.AddOwnerAsync(Cancellation);
        var second = await world.AddOwnerAsync(Cancellation);
        await world.Collection.InsertCopiesAsync(first, 1, Cancellation, printId: P2, collectorNumber: "162");
        await world.Collection.InsertCopiesAsync(second, 1, Cancellation, printId: P2, collectorNumber: "162");
        var held = world.Faults.HoldOnce(AnalyticsCaptureFaultPoint.AfterLock, first);

        var blocked = Background(() => world.Capture.CaptureAsync(first, AnalyticsCaptureSources.CollectionCreate, null, Cancellation));
        await held.WaitReachedAsync(Cancellation);
        var other = await world.Capture
            .CaptureAsync(second, AnalyticsCaptureSources.CollectionCreate, null, Cancellation)
            .WaitAsync(TimeSpan.FromSeconds(30), Cancellation);

        Assert.Equal(AnalyticsSnapshotCaptureStatus.Captured, other.Status);
        Assert.False(blocked.IsCompleted);
        held.Open();
        Assert.Equal(AnalyticsSnapshotCaptureStatus.Captured, (await blocked).Status);
    }

    /// <summary>An unchanged recapture reports deduplicated, keeps the aggregates, and moves the update time.</summary>
    [Fact]
    public async Task AnUnchangedRecaptureIsDeduplicatedAndMovesTheUpdateTime()
    {
        await using var world = await AnalyticsCaptureWorld.CreateAsync(fixture, Cancellation);
        var owner = await world.AddOwnerAsync(Cancellation);
        await world.Collection.InsertCopiesAsync(owner, 2, Cancellation, printId: P2, collectorNumber: "162");
        Assert.Equal(
            AnalyticsSnapshotCaptureStatus.Captured,
            (await world.Capture.CaptureAsync(owner, AnalyticsCaptureSources.CollectionCreate, null, Cancellation)).Status);
        var before = Assert.IsType<StoredSnapshot>(await world.SnapshotAsync(owner, Cancellation));
        var positionsBefore = await world.PositionsAsync(owner, Cancellation);

        world.Clock.Advance(TimeSpan.FromMinutes(42));
        var outcome = await world.Capture.CaptureAsync(owner, AnalyticsCaptureSources.AnalyticsPage, null, Cancellation);

        Assert.Equal(AnalyticsSnapshotCaptureStatus.Deduplicated, outcome.Status);
        var after = Assert.IsType<StoredSnapshot>(await world.SnapshotAsync(owner, Cancellation));
        Assert.Equal(
            before with { CaptureSource = AnalyticsCaptureSources.AnalyticsPage, UpdatedAt = before.UpdatedAt.AddMinutes(42) },
            after);
        Assert.Equal(
            positionsBefore.Select(position => position with { InsertedAt = after.UpdatedAt }),
            await world.PositionsAsync(owner, Cancellation));
        Assert.Equal(1, world.EventCount(2011));
    }

    /// <summary>
    /// The retry job's arguments and partition key show only as redacted through the
    /// job reader behind the console and the jobs command, the jobs listing never names the
    /// owner, and no event carries the owner identifier.
    /// </summary>
    [Fact]
    public async Task RetryListingsShowARedactedPayloadAndNoEventNamesTheOwner()
    {
        await using var world = await AnalyticsCaptureWorld.CreateAsync(fixture, Cancellation);
        var owner = await world.AddOwnerAsync(Cancellation);
        world.Faults.ThrowOnce(AnalyticsCaptureFaultPoint.AfterLock, owner);
        await world.CreateAsync(owner, PricedCard(1), Cancellation);
        var stored = Assert.Single(await world.RetryJobsAsync(Cancellation));
        Assert.Contains(owner.ToString("D"), stored.Args, StringComparison.Ordinal);

        var listed = Assert.Single(await world.Jobs.ListAsync(new(Kinds: [AnalyticsSnapshotCaptureJobs.KindName]), Cancellation));
        var fetched = Assert.IsType<Features.Operations.Contracts.JobSummary>(await world.Jobs.GetAsync(stored.Id, Cancellation));
        foreach (var summary in new[] { listed, fetched })
        {
            Assert.Equal(
                (AnalyticsSnapshotCaptureJobs.KindName, AnalyticsSnapshotCaptureJobs.Queue, "available", "[redacted]", "[redacted]"),
                (summary.Kind, summary.Queue, summary.State, summary.Args, summary.UniqueKey));
        }

        await using var jobsMode = ServerServices.Create(
            RuntimeMode.Jobs,
            fixture.ServerSettings(),
            configure: static services => services.AddAnalyticsCapture());
        await jobsMode.GetRequiredService<OneShotGuard>().RunAsync(Cancellation);
        Assert.True(CatalogJobsArguments.TryParse(["list"], out var arguments, out var error), error);
        await using var output = new StringWriter();
        await using var errors = new StringWriter();
        Assert.Equal(
            0,
            await jobsMode.GetRequiredService<ICatalogJobsCommand>()
                .RunAsync(arguments, output, errors, Cancellation));
        var line = Assert.Single(output.ToString().Split('\n'), static line => line.Contains(AnalyticsSnapshotCaptureJobs.KindName, StringComparison.Ordinal));
        Assert.Contains($"\t{AnalyticsSnapshotCaptureJobs.Queue}\tavailable\t", line, StringComparison.Ordinal);
        Assert.DoesNotContain(owner.ToString("D"), output.ToString(), StringComparison.OrdinalIgnoreCase);
        var commandView = await jobsMode.GetRequiredService<Features.Operations.Contracts.IJobReader>().ListAsync(new(), Cancellation);
        Assert.Equal("[redacted]", Assert.Single(commandView, job => job.Id == stored.Id).Args);

        Assert.NotEmpty(world.Events(2012));
        Assert.NotEmpty(world.Events(2014));
        Assert.False(AnalyticsCaptureRows.AnyLogNames(world.Logs, owner));
    }

    /// <summary>Two groups whose fields differ only by whitespace the key trims merge into one position.</summary>
    [Fact]
    public async Task TwoGroupsWithOneKeyMergeIntoOnePosition()
    {
        await using var world = await AnalyticsCaptureWorld.CreateAsync(fixture, Cancellation);
        var owner = await world.AddOwnerAsync(Cancellation);
        await world.Collection.InsertCopiesAsync(owner, 2, Cancellation, printId: P2, collectorNumber: "162", notes: "binder");
        await world.Collection.InsertCopiesAsync(
            owner, 3, Cancellation, printId: P2, collectorNumber: "162", notes: "binder ", insertedAt: new DateTime(2026, 2, 1));
        var read = await world.ReadAsync(owner, Cancellation);
        Assert.Equal(2, read.Groups.Count);

        var outcome = await world.Capture.CaptureAsync(owner, AnalyticsCaptureSources.CollectionCreate, null, Cancellation);

        Assert.Equal((AnalyticsSnapshotCaptureStatus.Captured, 2), (outcome.Status, outcome.GroupCount));
        var position = Assert.Single(await world.PositionsAsync(owner, Cancellation));
        Assert.Equal((5, 10.00m), (position.CopyCount, position.EstimatedValueUsd));
        Assert.Equal((read.Groups[0].Notes, read.Groups[0].UnitPriceUsd), (position.Notes, position.UnitPriceUsd));
        var header = Assert.IsType<StoredSnapshot>(await world.SnapshotAsync(owner, Cancellation));
        Assert.Equal((2, 5, 10.00m), (header.UniqueCards, header.TotalCopies, header.TotalValueUsd));
    }
}
