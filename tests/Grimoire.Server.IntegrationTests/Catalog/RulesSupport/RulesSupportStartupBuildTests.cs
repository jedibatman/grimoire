using Grimoire.Server.Features.Catalog.Internal.RulesSupport;
using Grimoire.Server.IntegrationTests.Diagnostics;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Grimoire.Server.IntegrationTests.Catalog.RulesSupport;

/// <summary>
/// The startup build of report-engine-coverage design Decision 5 in a real web host, with a
/// scripted facts stream: off in integration hosts; on, the host finishes starting while one
/// background build is held, and stopping the host cancels that build without a failure event
/// or a remembered failure. Which roles register the warm-up at all is pinned by
/// <c>OperationsModeRegistrationTests</c>: only the web host outside document generation.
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
}
