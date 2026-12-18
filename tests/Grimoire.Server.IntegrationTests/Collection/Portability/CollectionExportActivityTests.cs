using Grimoire.Server.Features.Collection.Internal.Portability;

namespace Grimoire.Server.IntegrationTests.Collection.Portability;

/// <summary>
/// The registry of running exports (design, Decision 21 and Global Constraints, Export In
/// Progress Notice): a count per owner that <c>Begin</c> raises and disposing its handle lowers
/// once.
/// </summary>
public sealed class CollectionExportActivityTests
{
    private static readonly Guid Owner = Guid.Parse("0e000000-0000-4000-8000-000000000001");

    private static readonly Guid OtherOwner = Guid.Parse("0e000000-0000-4000-8000-000000000002");

    [Fact]
    public void AnOwnerRunsFromBeginUntilTheHandleIsDisposed()
    {
        var activity = new CollectionExportActivity();
        Assert.False(activity.IsRunning(Owner));

        var handle = activity.Begin(Owner);
        Assert.True(activity.IsRunning(Owner));

        handle.Dispose();
        Assert.False(activity.IsRunning(Owner));
    }

    [Fact]
    public void TwoHandlesKeepTheOwnerRunningUntilBothAreDisposed()
    {
        var activity = new CollectionExportActivity();
        var first = activity.Begin(Owner);
        var second = activity.Begin(Owner);

        first.Dispose();
        Assert.True(activity.IsRunning(Owner));

        second.Dispose();
        Assert.False(activity.IsRunning(Owner));
    }

    [Fact]
    public void DisposingOneHandleTwiceRemovesItOnce()
    {
        var activity = new CollectionExportActivity();
        var first = activity.Begin(Owner);
        var second = activity.Begin(Owner);

        first.Dispose();
        first.Dispose();
        Assert.True(activity.IsRunning(Owner));

        second.Dispose();
        Assert.False(activity.IsRunning(Owner));
    }

    [Fact]
    public void AnotherOwnerIsNeverRunning()
    {
        var activity = new CollectionExportActivity();

        using (activity.Begin(Owner))
        {
            Assert.False(activity.IsRunning(OtherOwner));
        }

        Assert.False(activity.IsRunning(OtherOwner));
    }

    [Fact]
    public async Task BeginAndDisposeFromManyThreadsLeaveEveryOwnerNotRunning()
    {
        var activity = new CollectionExportActivity();
        Guid[] owners = [.. Enumerable.Range(1, 8).Select(static n => Guid.Parse($"0e000000-0000-4000-8000-{n:D12}"))];
        using var start = new Barrier(16);

        await Task.WhenAll(Enumerable.Range(0, 16).Select(worker => Task.Run(() =>
        {
            start.SignalAndWait(TestContext.Current.CancellationToken);
            for (var round = 0; round < 2_000; round++)
            {
                var owner = owners[(worker + round) % owners.Length];
                var handle = activity.Begin(owner);
                Assert.True(activity.IsRunning(owner));
                handle.Dispose();
                handle.Dispose();
            }
        }, TestContext.Current.CancellationToken)));

        Assert.All(owners, owner => Assert.False(activity.IsRunning(owner)));
    }
}
