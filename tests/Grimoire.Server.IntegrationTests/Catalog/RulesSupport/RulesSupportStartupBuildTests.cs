using Grimoire.GameRules.Compilation;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.Persistence;
using Grimoire.Server.Features.Catalog.Internal.Reading;
using Grimoire.Server.Features.Catalog.Internal.RulesSupport;
using Grimoire.Server.IntegrationTests.Diagnostics;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Grimoire.Server.IntegrationTests.Catalog.RulesSupport;

/// <summary>
/// The startup build of report-engine-coverage design Decision 5 in a real web host, with a
/// scripted facts stream: off in integration hosts; on, the host finishes starting while one
/// background build is held, and stopping the host cancels that build without a failure event
/// or a remembered failure. Which roles register the warm-up at all is pinned by
/// <c>OperationsModeRegistrationTests</c>: only the web host outside document generation. The
/// same switch warms the keyword browse index (speed-up-mechanic-glossary design Decision 5),
/// whatever the manifest's availability.
/// </summary>
public sealed class RulesSupportStartupBuildTests
{
    private static readonly RulesSupportImport Import = new(
        Guid.Parse("10000000-0000-0000-0000-0000000000b1"),
        new DateTime(2026, 11, 20, 10, 0, 0, DateTimeKind.Unspecified),
        new DateTime(2026, 11, 20, 9, 0, 0, DateTimeKind.Unspecified));

    [Fact]
    public async Task TheIntegrationHostTurnsTheStartupBuildOff()
    {
        var source = new RulesSupportSnapshotsTests.ScriptedSource { Latest = Import };
        await using var factory = GrimoireWebApplicationFactory.Unreachable(
            configure: builder => builder.ConfigureTestServices(services => services.AddSingleton<IRulesSupportCardSource>(source)));

        var options = factory.Services.GetRequiredService<IOptions<RulesSupportOptions>>().Value;

        Assert.False(options.BuildAtStartup);
        Assert.True(new RulesSupportOptions().BuildAtStartup);
        Assert.Equal((0, 0), (source.Observations, source.Reads));
    }

    [Fact]
    public async Task WithItOffStoppingTheHostCancelsAndAwaitsABuildARequestStarted()
    {
        var source = new RulesSupportSnapshotsTests.ScriptedSource { Latest = Import, CancelledReadLinger = TimeSpan.FromMilliseconds(300) };
        var gate = source.GateNextRead();
        using var logs = new TestLogCollectorProvider();
        var factory = GrimoireWebApplicationFactory.Unreachable(
            configure: builder =>
            {
                builder.ConfigureLogging(logging => logging.AddProvider(logs));
                builder.ConfigureTestServices(services => services.AddSingleton<IRulesSupportCardSource>(source));
            });

        RulesSupportSnapshots snapshots;
        Task<RulesSupportRead> read;
        try
        {
            snapshots = factory.Services.GetRequiredService<RulesSupportSnapshots>();
            read = snapshots.GetAsync(TestContext.Current.CancellationToken);
            await source.WaitForReadsAsync(1);
            Assert.False(gate.Task.IsCompleted);
        }
        finally
        {
            await factory.DisposeAsync();
        }

        // The host's stop awaited the build, so the cancelled read had ended before disposal.
        Assert.True(source.CancelledReadEnded);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read);
        Assert.Null(snapshots.Current);
        Assert.Null(snapshots.RememberedFailure);
        Assert.DoesNotContain(logs.Entries, static entry => entry.EventId.Id is 1510 or 1511);
    }

    [Fact]
    public async Task WithItOnTheHostStartsOneBackgroundBuildAndStoppingCancelsItWithoutAFailure()
    {
        var source = new RulesSupportSnapshotsTests.ScriptedSource { Latest = Import };
        var gate = source.GateNextRead();
        using var logs = new TestLogCollectorProvider();
        var factory = GrimoireWebApplicationFactory.Unreachable(
            new Dictionary<string, string?> { [GrimoireWebApplicationFactory.RulesSupportBuildAtStartupSetting] = "true" },
            builder =>
            {
                builder.ConfigureLogging(logging => logging.AddProvider(logs));
                builder.ConfigureTestServices(services => services.AddSingleton<IRulesSupportCardSource>(source));
            });

        RulesSupportSnapshots snapshots;
        try
        {
            // The host has started while the build is still held at the gate.
            snapshots = factory.Services.GetRequiredService<RulesSupportSnapshots>();
            await source.WaitForReadsAsync(1);

            Assert.False(gate.Task.IsCompleted);
            Assert.Equal((1, 1), (source.Observations, source.Reads));
            Assert.Null(snapshots.Current);
        }
        finally
        {
            await factory.DisposeAsync();
        }

        Assert.True(source.ReadCancelled);
        Assert.Null(snapshots.Current);
        Assert.Null(snapshots.RememberedFailure);
        Assert.DoesNotContain(logs.Entries, static entry => entry.EventId.Id is 1510 or 1511);
    }

    [Fact]
    public async Task WithItOnTheKeywordIndexWarmsWithoutTheManifestAndSwallowsItsFailure()
    {
        var readiness = new FakeCatalogReadiness(CatalogState.Available);
        var contexts = new ScriptedCatalogContexts { FailAtOnce = true };
        var factory = GrimoireWebApplicationFactory.Unreachable(
            new Dictionary<string, string?> { [GrimoireWebApplicationFactory.RulesSupportBuildAtStartupSetting] = "true" },
            builder => builder.ConfigureTestServices(services =>
            {
                services.AddSingleton<ICatalogSupportManifest>(new MissingManifest());
                services.AddSingleton<ICatalogReadiness>(readiness);
                services.AddSingleton<IDbContextFactory<CatalogDbContext>>(contexts);
            }));

        CatalogReadService reads;
        try
        {
            // Although the manifest is missing, the warm-up checks readiness and reads the
            // catalog, whose context fails at once; the host keeps running.
            reads = factory.Services.GetRequiredService<CatalogReadService>();
            await contexts.Created.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

            Assert.True(readiness.Calls >= 1);
            Assert.Equal(1, contexts.Creations);
        }
        finally
        {
            await factory.DisposeAsync();
        }

        Assert.Null(reads.KeywordIndex.Held);
    }

    [Fact]
    public async Task WithItOffStoppingTheHostCancelsAndAwaitsAnIndexBuildARequestStarted()
    {
        var contexts = new ScriptedCatalogContexts { CancelledLinger = TimeSpan.FromMilliseconds(300) };
        var factory = GrimoireWebApplicationFactory.Unreachable(
            configure: builder => builder.ConfigureTestServices(services => services.AddSingleton<IDbContextFactory<CatalogDbContext>>(contexts)));

        CatalogReadService reads;
        Task<CatalogKeywordBrowseIndex.Snapshot> read;
        try
        {
            // A read starts the index build, as a glossary detail would, and the build is held.
            reads = factory.Services.GetRequiredService<CatalogReadService>();
            read = reads.KeywordIndex.GetAsync(null, new DateOnly(2026, 11, 17), TestContext.Current.CancellationToken);
            await contexts.Created.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        }
        finally
        {
            await factory.DisposeAsync();
        }

        // The host's stop cancelled the build and awaited it, so it had ended before disposal.
        Assert.True(contexts.CancelledCreationEnded);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read);
        Assert.Null(reads.KeywordIndex.Held);
    }

    [Fact]
    public async Task WithItOffTheKeywordIndexDoesNotWarm()
    {
        var readiness = new FakeCatalogReadiness(CatalogState.Available);
        await using var factory = GrimoireWebApplicationFactory.Unreachable(
            configure: builder => builder.ConfigureTestServices(services => services.AddSingleton<ICatalogReadiness>(readiness)));

        var reads = factory.Services.GetRequiredService<CatalogReadService>();

        // A warm-up would run on the thread pool; give one the time to show itself.
        await Task.Delay(TimeSpan.FromMilliseconds(250), TestContext.Current.CancellationToken);
        Assert.Equal(0, readiness.Calls);
        Assert.Equal(0, reads.KeywordIndex.BuildsStarted);
    }

    /// <summary>
    /// Catalog contexts that never reach a database: each creation either fails at once or waits
    /// for cancellation, then lingers before it ends, so a test can see whether a stop awaited it.
    /// </summary>
    private sealed class ScriptedCatalogContexts : IDbContextFactory<CatalogDbContext>
    {
        private int _creations;
        private volatile bool _cancelledCreationEnded;

        public bool FailAtOnce { get; init; }

        public TimeSpan CancelledLinger { get; init; }

        public TaskCompletionSource Created { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int Creations => Volatile.Read(ref _creations);

        public bool CancelledCreationEnded => _cancelledCreationEnded;

        public CatalogDbContext CreateDbContext() => throw new InvalidOperationException("No catalog database in this host.");

        public async Task<CatalogDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _creations);
            Created.TrySetResult();
            if (FailAtOnce)
            {
                throw new InvalidOperationException("No catalog database in this host.");
            }

            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                await Task.Delay(CancelledLinger, CancellationToken.None);
                _cancelledCreationEnded = true;
                throw;
            }

            throw new InvalidOperationException("Unreachable.");
        }
    }

    /// <summary>A manifest the seed directory does not hold.</summary>
    private sealed class MissingManifest : ICatalogSupportManifest
    {
        public SupportManifest Manifest => SupportManifest.Unavailable;

        public CatalogSupportManifestAvailability Availability => CatalogSupportManifestAvailability.ManifestMissing;

        public Task EnsureLoadedAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
