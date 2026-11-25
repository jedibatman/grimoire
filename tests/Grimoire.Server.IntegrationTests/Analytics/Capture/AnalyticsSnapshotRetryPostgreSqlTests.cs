using Grimoire.Server.Features.Analytics.Internal.Capture;
using Grimoire.Server.Features.Analytics.Internal.Jobs;
using Grimoire.Server.Features.Analytics.Internal.Persistence;
using Grimoire.Server.Features.Collection.Contracts;
using Grimoire.Server.Features.Operations.Contracts;
using Grimoire.Server.Features.Operations.Internal.Jobs;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.IntegrationTests.Analytics.Persistence;
using Grimoire.Server.IntegrationTests.Operations;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.Extensions.DependencyInjection;

namespace Grimoire.Server.IntegrationTests.Analytics.Capture;

/// <summary>
/// The <c>analytics.snapshot_capture</c> retry on a production <c>worker</c> host that
/// registers the capture itself: a successful retry, completion on the capture transaction,
/// expiry on a later date, a missing user, a closed gate, and refused administrator recovery.
/// </summary>
[Collection(AnalyticsCapturePostgreSqlTestGroup.Name)]
public sealed class AnalyticsSnapshotRetryPostgreSqlTests(PostgreSqlFixture fixture, ITestOutputHelper output)
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    /// <summary>
    /// A host built in <c>worker</c> mode resolves the retry handler and its capture
    /// graph, then claims a retry for today, captures with the original source, and completes it.
    /// </summary>
    [Fact]
    public async Task AWorkerResolvesTheRetryHandlerAndRunsOneRetryEndToEnd()
    {
        await using var world = await RetryWorld.StartAsync(fixture, output, Cancellation);
        using (var scope = world.Worker.Services.CreateScope())
        {
            Assert.IsType<AnalyticsSnapshotCaptureJobHandler>(scope.ServiceProvider.GetRequiredService<AnalyticsSnapshotCaptureJobHandler>());
            Assert.NotNull(scope.ServiceProvider.GetRequiredService<ICollectionReader>());
        }

        var owner = await world.AddOwnerWithCardsAsync(Cancellation);
        var job = await world.EnqueueAsync(owner, world.Today, AnalyticsCaptureSources.CollectionUpdate, Cancellation);

        var row = await world.Harness.AssertTerminalAsync(job.Id, JobStates.Completed, 1, 0, Cancellation);
        Assert.Empty(row.Errors);
        var header = Assert.IsType<StoredSnapshot>(await AnalyticsCaptureRows.SnapshotAsync(fixture, owner, world.Today, Cancellation));
        Assert.Equal((AnalyticsCaptureSources.CollectionUpdate, 2, 3), (header.CaptureSource, header.UniqueCards, header.TotalCopies));
        Assert.Equal(2, (await AnalyticsCaptureRows.PositionsAsync(fixture, owner, world.Today, Cancellation)).Count);
        Assert.Equal(1, world.EventCount(2010));
    }

    /// <summary>
    /// The completion is the capture transaction's last write. A fault after it and
    /// before commit rolls back both, so the attempt fails with only a stage token and no
    /// snapshot; the next attempt commits the snapshot and the completion together.
    /// </summary>
    [Fact]
    public async Task ASuccessfulRetryCompletesItsJobOnTheCaptureTransaction()
    {
        await using var world = await RetryWorld.StartAsync(fixture, output, Cancellation);
        var owner = await world.AddOwnerWithCardsAsync(Cancellation);
        world.Faults.ThrowOnce(AnalyticsCaptureFaultPoint.BeforeCommit, owner);

        var job = await world.EnqueueAsync(owner, world.Today, AnalyticsCaptureSources.CollectionCreate, Cancellation);
        var failed = await world.Harness.WaitForJobAsync(job.Id, static row => row.State == JobStates.Retryable, Cancellation);

        Assert.Equal(["AnalyticsSnapshotRetryException: write"], failed.Errors);
        Assert.Null(await AnalyticsCaptureRows.SnapshotAsync(fixture, owner, world.Today, Cancellation));

        var completed = await world.Harness.AssertTerminalAsync(job.Id, JobStates.Completed, 2, 0, Cancellation);
        Assert.Equal(["AnalyticsSnapshotRetryException: write"], completed.Errors);
        Assert.Equal(
            AnalyticsCaptureSources.CollectionCreate,
            Assert.IsType<StoredSnapshot>(await AnalyticsCaptureRows.SnapshotAsync(fixture, owner, world.Today, Cancellation)).CaptureSource);
        Assert.False(AnalyticsCaptureRows.AnyLogNames(world.Harness.Logs, owner));
    }

    /// <summary>A retry for yesterday completes without capturing and logs <c>expired</c>.</summary>
    [Fact]
    public async Task ARetryOnTheNextUtcDayCompletesAsExpired()
    {
        await using var world = await RetryWorld.StartAsync(fixture, output, Cancellation);
        var owner = await world.AddOwnerWithCardsAsync(Cancellation);
        var yesterday = world.Today.AddDays(-1);

        var job = await world.EnqueueAsync(owner, yesterday, AnalyticsCaptureSources.CollectionDelete, Cancellation);

        await world.Harness.AssertTerminalAsync(job.Id, JobStates.Completed, 1, 0, Cancellation);
        Assert.Equal(0, await AnalyticsCaptureRows.CountAsync(fixture, "public.collection_value_snapshots", Cancellation));
        var expired = Assert.Single(world.Events(2016));
        Assert.Equal(("expired", yesterday.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)),
            ((string?)expired.Properties["outcome"], (string?)expired.Properties["snapshotDate"]));
    }

    /// <summary>A retry for a deleted user completes without capturing and logs <c>user-missing</c>.</summary>
    [Fact]
    public async Task ARetryForADeletedUserCompletesAsUserMissing()
    {
        await using var world = await RetryWorld.StartAsync(fixture, output, Cancellation, startWorker: false);
        var owner = await world.AddOwnerWithCardsAsync(Cancellation);
        var job = await world.EnqueueAsync(owner, world.Today, AnalyticsCaptureSources.CollectionUpdate, Cancellation);
        await fixture.ExecuteMigratorAsync($"DELETE FROM public.users WHERE id = '{owner}'", Cancellation);

        await world.StartWorkerAsync(Cancellation);

        await world.Harness.AssertTerminalAsync(job.Id, JobStates.Completed, 1, 0, Cancellation);
        Assert.Equal(0, await AnalyticsCaptureRows.CountAsync(fixture, "public.collection_value_snapshots", Cancellation));
        Assert.Equal("user-missing", (string?)Assert.Single(world.Events(2017)).Properties["outcome"]);
    }

    /// <summary>A closed analytics gate fails the attempt, so the job retries and completes once the gate opens.</summary>
    [Fact]
    public async Task AClosedGateFailsTheAttemptSoTheRetryRunsLater()
    {
        await using var world = await RetryWorld.StartAsync(fixture, output, Cancellation);
        var owner = await world.AddOwnerWithCardsAsync(Cancellation);
        await AnalyticsPersistenceTestSupport.SetAnalyticsRowAsync(fixture, null, Cancellation);

        var job = await world.EnqueueAsync(owner, world.Today, AnalyticsCaptureSources.CollectionCreate, Cancellation);
        var failed = await world.Harness.WaitForJobAsync(job.Id, static row => row.State == JobStates.Retryable, Cancellation);

        Assert.Equal(["AnalyticsSnapshotRetryException: analytics-unavailable"], failed.Errors);
        Assert.Equal("absent", (string?)Assert.Single(world.Events(2013)).Properties["state"]);

        await AnalyticsPersistenceTestSupport.SetAnalyticsRowAsync(fixture, AnalyticsShape.ManifestVersion, Cancellation);
        await world.Harness.AssertTerminalAsync(job.Id, JobStates.Completed, 2, 0, Cancellation);
        Assert.NotNull(await AnalyticsCaptureRows.SnapshotAsync(fixture, owner, world.Today, Cancellation));
    }

    /// <summary>Administrator retry and cancel answer as not found and leave the job unchanged.</summary>
    [Fact]
    public async Task AdministratorRecoveryOfARetryAnswersNotFound()
    {
        await using var world = await RetryWorld.StartAsync(fixture, output, Cancellation, startWorker: false);
        var owner = await world.AddOwnerWithCardsAsync(Cancellation);
        var job = await world.EnqueueAsync(owner, world.Today, AnalyticsCaptureSources.CollectionCreate, Cancellation);

        Assert.Equal(JobRecoveryOutcome.NotFound, (await world.Web.Recovery.RetryAsync(job.Id, "cli", Cancellation)).Outcome);
        Assert.Equal(JobRecoveryOutcome.NotFound, (await world.Web.Recovery.CancelAsync(job.Id, "cli", Cancellation)).Outcome);

        var stored = Assert.Single(await AnalyticsCaptureRows.RetryJobsAsync(fixture, Cancellation));
        Assert.Equal((JobStates.Available, 0), (stored.State, stored.Attempt));
    }

    /// <summary>An Operations harness whose nodes register the capture and the scripted faults.</summary>
    private sealed class RetryWorld : IAsyncDisposable
    {
        private RetryWorld(OperationsHarness harness, OperationsNode web, ScriptedCaptureFaults faults)
        {
            Harness = harness;
            Web = web;
            Faults = faults;
        }

        public OperationsHarness Harness { get; }

        public OperationsNode Web { get; }

        public OperationsNode Worker { get; private set; } = null!;

        public ScriptedCaptureFaults Faults { get; }

        public DateOnly Today => DateOnly.FromDateTime(Harness.Time.GetUtcNow().UtcDateTime);

        public static async Task<RetryWorld> StartAsync(
            PostgreSqlFixture fixture,
            ITestOutputHelper output,
            CancellationToken cancellationToken,
            bool startWorker = true)
        {
            var harness = await OperationsHarness.CreateAsync(fixture, output, cancellationToken);
            var faults = new ScriptedCaptureFaults();
            harness.ConfigureNodes = services =>
            {
                services.AddSingleton<IAnalyticsCaptureFaults>(faults);
                services.AddAnalyticsCapture();
            };
            try
            {
                var web = await harness.StartWebAsync("web-1", cancellationToken);
                var world = new RetryWorld(harness, web, faults);
                if (startWorker)
                {
                    await world.StartWorkerAsync(cancellationToken);
                }

                return world;
            }
            catch
            {
                await harness.DisposeAsync();
                throw;
            }
        }

        public async Task StartWorkerAsync(CancellationToken cancellationToken) =>
            Worker = await Harness.StartWorkerAsync("worker-1", cancellationToken);

        public int EventCount(int id) => Harness.Logs.Entries.Count(entry => entry.EventId.Id == id);

        public IReadOnlyList<Diagnostics.CapturedLogEntry> Events(int id) =>
            [.. Harness.Logs.Entries.Where(entry => entry.EventId.Id == id)];

        /// <summary>An owner with two manual groups: three copies in all.</summary>
        public async Task<Guid> AddOwnerWithCardsAsync(CancellationToken cancellationToken)
        {
            var owner = Guid.NewGuid();
            await Harness.Fixture.ExecuteMigratorAsync(
                $"""
                INSERT INTO public.users (id, email, confirmed_at, inserted_at, updated_at)
                VALUES ('{owner}', 'owner-{owner:N}@example.test', now(), now(), now());
                INSERT INTO public.cards (id, game, name, set_code, collector_number, quantity, finish, condition,
                                          notes, catalog_print_id, user_id, inserted_at, updated_at)
                VALUES (gen_random_uuid(), 'mtg', 'Island', NULL, NULL, 1, 'nonfoil', 'near_mint', NULL, NULL,
                        '{owner}', '2026-01-01', '2026-01-01'),
                       (gen_random_uuid(), 'mtg', 'Island', NULL, NULL, 1, 'nonfoil', 'near_mint', NULL, NULL,
                        '{owner}', '2026-01-01', '2026-01-01'),
                       (gen_random_uuid(), 'pokemon', 'Pika', NULL, NULL, 1, 'foil', 'near_mint', NULL, NULL,
                        '{owner}', '2026-01-01', '2026-01-01');
                """,
                cancellationToken);
            return owner;
        }

        public async Task<JobSummary> EnqueueAsync(Guid owner, DateOnly snapshotDate, string source, CancellationToken cancellationToken)
        {
            var (job, conflict) = await Web.EnqueueArgsAsync(
                AnalyticsSnapshotCaptureJobs.KindName,
                new AnalyticsSnapshotCaptureJobArgs(owner, snapshotDate, source),
                AnalyticsSnapshotCaptureJobs.UniqueKey(owner, snapshotDate),
                cancellationToken);
            Assert.False(conflict);
            return job;
        }

        public ValueTask DisposeAsync() => Harness.DisposeAsync();
    }
}

/// <summary>
/// The worker composition: a host built in <c>worker</c> mode with the capture registered
/// declares the retry kind and resolves its handler, the capture, and the collection reader and
/// catalog valuation behind it, so a later web-only registration fails here.
/// </summary>
public sealed class AnalyticsCaptureWorkerCompositionTests
{
    private static readonly Dictionary<string, string?> Settings = new()
    {
        ["ConnectionStrings:Platform"] = "Host=127.0.0.1;Port=1;Database=grimoire_unreachable;Username=grimoire_web;Password=unused",
        ["ConnectionStrings:PlatformMigrations"] = "Host=127.0.0.1;Port=1;Database=grimoire_unreachable;Username=grimoire_migrator;Password=unused",
        ["Platform:WebRole"] = PostgreSqlFixture.WebRole
    };

    [Fact]
    public async Task AWorkerHostDeclaresTheRetryKindAndResolvesItsWholeCaptureGraph()
    {
        await using var services = ServerServices.Create(
            RuntimeMode.Worker,
            Settings,
            configure: static services => services.AddAnalyticsCapture());

        var kind = Assert.IsType<JobKindEntry>(services.GetRequiredService<JobKindCatalog>().Find(AnalyticsSnapshotCaptureJobs.KindName)).Kind;
        Assert.Equal(
            new JobKind("analytics.snapshot_capture", "analytics", ArgsVersion: 1, AdministratorRecovery: false, MaxAttempts: 5, RedactPayload: true),
            kind);
        Assert.DoesNotContain(AnalyticsSnapshotCaptureJobs.KindName, services.GetRequiredService<JobKindCatalog>().AdministratorRecoverableKinds);

        using var scope = services.CreateScope();
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<AnalyticsSnapshotCaptureJobHandler>());
        Assert.IsType<AnalyticsSnapshotCapture>(scope.ServiceProvider.GetRequiredService<IAnalyticsSnapshotCapture>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<ICollectionReader>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<Features.Catalog.Contracts.ICatalogPrintLookup>());
    }

    /// <summary>
    /// The feature module alone registers the capture, the retry kind, and exactly one
    /// collection subscriber, in both runtime modes that run collection writes or retries.
    /// </summary>
    [Theory]
    [InlineData(RuntimeMode.Web)]
    [InlineData(RuntimeMode.Worker)]
    public async Task TheComposedHostRegistersTheCaptureAndOneSubscriber(RuntimeMode mode)
    {
        await using var services = ServerServices.Create(mode, Settings);

        Assert.NotNull(services.GetRequiredService<JobKindCatalog>().Find(AnalyticsSnapshotCaptureJobs.KindName));
        Assert.IsType<AnalyticsSnapshotCapture>(services.GetRequiredService<IAnalyticsSnapshotCapture>());
        Assert.Single(services.GetServices<ICollectionMutationObserver>(), static observer => observer is AnalyticsCaptureSubscriber);
    }

    [Fact]
    public void RegisteringTwiceDeclaresTheKindAndTheSubscriberOnce()
    {
        var services = new ServiceCollection();
        services.AddAnalyticsCaptureSubscriber();
        services.AddAnalyticsCapture();
        services.AddAnalyticsCaptureSubscriber();

        Assert.Single(services, static descriptor =>
            descriptor.ImplementationInstance is JobKindRegistration { Kind.Kind: AnalyticsSnapshotCaptureJobs.KindName });
        Assert.Single(services, static descriptor => descriptor.ImplementationType == typeof(AnalyticsCaptureSubscriber));
        Assert.Single(services, static descriptor => descriptor.ImplementationType == typeof(AnalyticsSnapshotCapture));
    }
}
