using Grimoire.Server.Features.Operations.Contracts;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.Extensions.DependencyInjection;

namespace Grimoire.Server.IntegrationTests.Operations;

/// <summary>
/// <see cref="JobKind.RedactPayload"/>: the job reader behind the console and the jobs command
/// reports a redacted kind's arguments and partition key only as <c>[redacted]</c>, whatever
/// the state, while the stored row keeps them for the handler and other kinds stay as stored.
/// Job events never carry either.
/// </summary>
[Collection(OperationsPostgreSqlTestGroup.Name)]
public sealed class JobPayloadRedactionPostgreSqlTests(PostgreSqlFixture fixture, ITestOutputHelper output)
{
    private const string Secret = "private-owner-7f3a";

    private static readonly JobKind Redacted = new("test.redacted", "test_redacted", MaxAttempts: 3, RedactPayload: true);

    [Fact]
    public async Task TheJobReaderRedactsOnlyARedactedKindsArgumentsAndPartitionKey()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var harness = await OperationsHarness.CreateAsync(fixture, output, cancellationToken);
        harness.ConfigureNodes = static services => services.AddJobKind<TestArgs, TestEffectHandler>(Redacted);
        var web = await harness.StartWebAsync("web-1", cancellationToken);

        var (redacted, _) = await web.EnqueueArgsAsync(Redacted.Kind, new TestArgs(Secret), $"key-{Secret}", cancellationToken);
        var (unkeyed, _) = await web.EnqueueArgsAsync(Redacted.Kind, new TestArgs(Secret), null, cancellationToken);
        var plain = await web.EnqueueAsync(OperationsTestKinds.Effect, Secret, $"key-{Secret}", cancellationToken);

        var reader = web.Services.GetRequiredService<IJobReader>();
        var listed = await reader.ListAsync(new JobListQuery(), cancellationToken);
        var fetched = await reader.GetAsync(redacted.Id, cancellationToken);
        foreach (var summary in new[] { listed.Single(job => job.Id == redacted.Id), fetched! })
        {
            Assert.Equal((JobKind.RedactedValue, JobKind.RedactedValue), (summary.Args, summary.UniqueKey));
            Assert.Equal((Redacted.Kind, Redacted.Queue, JobStates.Available), (summary.Kind, summary.Queue, summary.State));
        }

        var withoutKey = listed.Single(job => job.Id == unkeyed.Id);
        Assert.Equal((JobKind.RedactedValue, (string?)null), (withoutKey.Args, withoutKey.UniqueKey));
        var other = listed.Single(job => job.Id == plain.Id);
        Assert.Contains(Secret, other.Args, StringComparison.Ordinal);
        Assert.Equal($"key-{Secret}", other.UniqueKey);

        // The handler still receives the stored arguments, and a final state stays redacted.
        await harness.StartWorkerAsync("worker-1", cancellationToken);
        await harness.AssertTerminalAsync(redacted.Id, JobStates.Completed, 1, 1, cancellationToken);
        Assert.Contains(harness.Script.Calls, call => call.JobId == redacted.Id && call.Label == Secret);
        var completed = await reader.GetAsync(redacted.Id, cancellationToken);
        Assert.Equal((JobStates.Completed, JobKind.RedactedValue, JobKind.RedactedValue), (completed!.State, completed.Args, completed.UniqueKey));
        Assert.DoesNotContain(harness.Logs.Entries, entry => entry.SearchableText.Contains(Secret, StringComparison.Ordinal));
    }
}
