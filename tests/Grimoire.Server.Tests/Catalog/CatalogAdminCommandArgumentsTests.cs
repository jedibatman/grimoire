using Grimoire.Server.Features.Catalog.Contracts;

namespace Grimoire.Server.Tests.Catalog;

/// <summary>
/// The <c>catalog-sync</c> and <c>jobs</c> argument parsers (design Decision 12): the options
/// Phoenix's tasks accept, and usage errors that name an option but never echo a value.
/// </summary>
public sealed class CatalogAdminCommandArgumentsTests
{
    [Fact]
    public void CatalogSyncWithoutArgumentsIsAPlainSnapshotRefresh()
    {
        Assert.True(CatalogSyncArguments.TryParse([], out var parsed, out var error));

        Assert.Null(error);
        Assert.Equal(new CatalogSyncArguments(false, null, null), parsed);
    }

    [Theory]
    [InlineData("--force --from-file /imports/cards.json --sets-from-file /imports/sets.json")]
    [InlineData("--from-file=/imports/cards.json --force --sets-from-file=/imports/sets.json")]
    [InlineData("--from-file /imports/old.json --from-file /imports/cards.json --sets-from-file=/imports/sets.json --force")]
    public void CatalogSyncAcceptsBothValueFormsAndKeepsTheLastValue(string line)
    {
        Assert.True(CatalogSyncArguments.TryParse(Split(line), out var parsed, out var error));

        Assert.Null(error);
        Assert.Equal(new CatalogSyncArguments(true, "/imports/cards.json", "/imports/sets.json"), parsed);
    }

    [Fact]
    public void CatalogSyncKeepsABlankValueForTheEnqueueToReject()
    {
        Assert.True(CatalogSyncArguments.TryParse(["--from-file="], out var parsed, out _));

        Assert.Equal(string.Empty, parsed.FromFile);
    }

    [Theory]
    [InlineData("mtg", "positional arguments are not accepted")]
    [InlineData("--source=seed", "'--source' is not recognized")]
    [InlineData("--from-file", "--from-file requires a path.")]
    [InlineData("--sets-from-file --force", "--sets-from-file requires a path.")]
    public void CatalogSyncRefusesAnythingElseWithoutEchoingAValue(string line, string expected)
    {
        Assert.False(CatalogSyncArguments.TryParse(Split(line), out _, out var error));

        Assert.NotNull(error);
        Assert.Contains(expected, error, StringComparison.Ordinal);
        Assert.DoesNotContain("seed", error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("list", null, null)]
    [InlineData("list --queue catalog", "catalog", null)]
    [InlineData("list --state=retryable --queue=pricing", "pricing", "retryable")]
    public void JobsListTakesOptionalQueueAndStateFilters(string line, string? queue, string? state)
    {
        Assert.True(CatalogJobsArguments.TryParse(Split(line), out var parsed, out var error));

        Assert.Null(error);
        Assert.Equal(new CatalogJobsArguments(CatalogJobsAction.List, null, queue, state), parsed);
    }

    [Theory]
    [InlineData("available")]
    [InlineData("scheduled")]
    [InlineData("executing")]
    [InlineData("retryable")]
    [InlineData("completed")]
    [InlineData("discarded")]
    [InlineData("cancelled")]
    public void JobsListAcceptsEveryJobState(string state)
    {
        Assert.True(CatalogJobsArguments.TryParse(["list", "--state", state], out var parsed, out _));

        Assert.Equal(state, parsed.State);
    }

    [Theory]
    [InlineData("retry", CatalogJobsAction.Retry)]
    [InlineData("cancel", CatalogJobsAction.Cancel)]
    public void JobsRetryAndCancelNameOnePositiveId(string action, CatalogJobsAction expected)
    {
        Assert.True(CatalogJobsArguments.TryParse([action, "42"], out var parsed, out var error));

        Assert.Null(error);
        Assert.Equal(new CatalogJobsArguments(expected, 42, null, null), parsed);
    }

    [Fact]
    public void JobsRunScheduleNamesOneSchedule()
    {
        Assert.True(CatalogJobsArguments.TryParse(["run-schedule", "daily-signal"], out var parsed, out var error));

        Assert.Null(error);
        Assert.Equal(new CatalogJobsArguments(CatalogJobsAction.RunSchedule, null, null, null, "daily-signal"), parsed);
    }

    [Theory]
    [InlineData("", "jobs accepts list")]
    [InlineData("show 1", "jobs accepts list")]
    [InlineData("list --kind catalog.refresh", "jobs accepts list")]
    [InlineData("list --queue", "--queue requires a value.")]
    [InlineData("list --state paused", "--state must be one of available, scheduled, executing, retryable, completed, discarded, cancelled.")]
    [InlineData("retry", "jobs retry requires one job id, a positive integer.")]
    [InlineData("retry 0", "jobs retry requires one job id, a positive integer.")]
    [InlineData("cancel -3", "jobs cancel requires one job id, a positive integer.")]
    [InlineData("cancel 7 8", "jobs cancel requires one job id, a positive integer.")]
    [InlineData("retry +7", "jobs retry requires one job id, a positive integer.")]
    [InlineData("run-schedule", "jobs run-schedule requires one schedule name.")]
    [InlineData("run-schedule daily-signal weekly-snapshot", "jobs run-schedule requires one schedule name.")]
    [InlineData("run-schedule --all", "jobs run-schedule requires one schedule name.")]
    public void JobsRefusesAnythingElse(string line, string expected)
    {
        Assert.False(CatalogJobsArguments.TryParse(Split(line), out _, out var error));

        Assert.NotNull(error);
        Assert.Contains(expected, error, StringComparison.Ordinal);
    }

    private static string[] Split(string line) => line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
}
