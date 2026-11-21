using Grimoire.Server.Features.Catalog.Internal.Persistence;
using Grimoire.Server.Features.Catalog.Internal.Summaries;
using Grimoire.Server.Features.Operations.Contracts;

namespace Grimoire.Server.IntegrationTests.Catalog.Summaries;

/// <summary>
/// Read-time freshness (baseline "Audit-Backed Catalog And Pricing Freshness") and the job
/// summary rules ported from Phoenix <c>JobSummary</c>.
/// </summary>
public sealed class CatalogFreshnessTests
{
    private static readonly DateTime Finished = new(2026, 5, 25, 12, 0, 0);
    private static readonly DateTimeOffset FinishedInstant = new(2026, 5, 25, 12, 0, 0, TimeSpan.Zero);

    /// <summary>Baseline "Recent completed snapshot import exists".</summary>
    [Fact]
    public void ARecentCompletedSnapshotIsFreshWithItsProvenance()
    {
        var import = Import();

        var freshness = CatalogFreshness.Snapshot(import, FinishedInstant.AddDays(6));

        Assert.Equal(CatalogFreshnessStatuses.Fresh, freshness.Status);
        Assert.Equal(FinishedInstant, freshness.LastRefreshedAt);
        Assert.Equal(FinishedInstant.AddDays(7), freshness.StaleAt);
        Assert.Equal(604800, freshness.StaleAfterSeconds);
        Assert.Equal((import.Id, "completed", "snapshot"), (freshness.ImportId!.Value, freshness.ImportStatus, freshness.SourceKind));
        Assert.Equal(new DateTimeOffset(2026, 5, 24, 0, 0, 0, TimeSpan.Zero), freshness.SourceUpdatedAt);
        Assert.Equal((10, 20, 3, "warned"), (freshness.OracleCount!.Value, freshness.PrintCount!.Value, freshness.SetCount!.Value, freshness.WarningSummary));
    }

    /// <summary>Baseline "Freshness boundary passes", for both windows.</summary>
    [Fact]
    public void TheBoundaryInstantIsFreshAndAnyLaterSecondIsStale()
    {
        var import = Import();
        var refresh = Refresh("skipped");

        Assert.Equal(CatalogFreshnessStatuses.Fresh, CatalogFreshness.Snapshot(import, FinishedInstant.AddDays(7)).Status);
        Assert.Equal(CatalogFreshnessStatuses.Fresh, CatalogFreshness.Snapshot(import, FinishedInstant.AddDays(7).AddMilliseconds(999)).Status);
        Assert.Equal(CatalogFreshnessStatuses.Stale, CatalogFreshness.Snapshot(import, FinishedInstant.AddDays(7).AddSeconds(1)).Status);

        Assert.Equal(CatalogFreshnessStatuses.Fresh, CatalogFreshness.Pricing(refresh, FinishedInstant.AddHours(24)).Status);
        Assert.Equal(CatalogFreshnessStatuses.Stale, CatalogFreshness.Pricing(refresh, FinishedInstant.AddHours(24).AddSeconds(1)).Status);
    }

    /// <summary>Baseline "Successful pricing check is current".</summary>
    [Fact]
    public void ASuccessfulPricingCheckIdentifiesTheRefresh()
    {
        var refresh = Refresh("completed");

        var freshness = CatalogFreshness.Pricing(refresh, FinishedInstant.AddHours(3));

        Assert.Equal(CatalogFreshnessStatuses.Fresh, freshness.Status);
        Assert.Equal((refresh.Id, "completed"), (freshness.RefreshId!.Value, freshness.RefreshStatus));
        Assert.Equal((FinishedInstant, FinishedInstant.AddHours(24), 86400L), (freshness.LastRefreshedAt!.Value, freshness.StaleAt!.Value, freshness.StaleAfterSeconds));
        Assert.Equal(new DateTimeOffset(2026, 5, 24, 0, 0, 0, TimeSpan.Zero), freshness.SourceUpdatedAt);
    }

    [Fact]
    public void NoRecordOrAnUnsuccessfulOneIsMissing()
    {
        Assert.Equal(CatalogFreshnessStatuses.Missing, CatalogFreshness.Snapshot(null, FinishedInstant).Status);
        Assert.Null(CatalogFreshness.Snapshot(null, FinishedInstant).StaleAt);
        Assert.Equal(CatalogFreshnessStatuses.Missing, CatalogFreshness.Pricing(null, FinishedInstant).Status);
        Assert.Equal(CatalogFreshnessStatuses.Missing, CatalogFreshness.Pricing(Refresh("failed"), FinishedInstant).Status);
    }

    [Fact]
    public void AnUnfinishedSuccessFallsBackToItsStart()
    {
        var import = Import();
        import.FinishedAt = null;

        Assert.Equal(CatalogFreshness.Utc(import.StartedAt), CatalogFreshness.Snapshot(import, FinishedInstant).LastRefreshedAt);
    }

    [Theory]
    [InlineData("catalog.refresh", """{"source_kind":"seed","force":false}""", "card_data", "Card Data", "catalog_refresh", "Seed refresh", "seed")]
    [InlineData("catalog.refresh", """{"source_kind":"snapshot","force":true}""", "card_data", "Card Data", "catalog_refresh", "Snapshot refresh", "snapshot")]
    [InlineData("catalog.refresh", """{"source_kind":"other"}""", "card_data", "Card Data", "catalog_refresh", "Catalog refresh", "other")]
    [InlineData("catalog.pricing_refresh", """{"force":false}""", "pricing", "Pricing", "pricing_refresh", "Pricing refresh", null)]
    [InlineData("catalog.signal", "{}", "operations", "Operations", "maintenance_job", "Maintenance job", null)]
    public void SummaryMetadataFollowsTheKind(
        string kind,
        string args,
        string domain,
        string domainLabel,
        string operation,
        string operationLabel,
        string? sourceKind)
    {
        var summary = CatalogRefreshJobSummary.From(Job(kind, args, JobStates.Available));

        Assert.Equal(
            (domain, domainLabel, operation, operationLabel, sourceKind, kind),
            (summary.Domain, summary.DomainLabel, summary.Operation, summary.OperationLabel, summary.SourceKind, summary.Worker));
        Assert.False(summary.Conflict);
    }

    [Theory]
    [InlineData("available", "Queued")]
    [InlineData("scheduled", "Scheduled")]
    [InlineData("executing", "Running")]
    [InlineData("retryable", "Retryable")]
    [InlineData("completed", "Completed")]
    [InlineData("cancelled", "Cancelled")]
    [InlineData("discarded", "Discarded")]
    public void StateLabelsMatchPhoenix(string state, string label)
    {
        Assert.Equal(label, CatalogRefreshJobSummary.From(Job("catalog.refresh", "{}", state)).StateLabel);
    }

    [Fact]
    public void LastErrorPrefersTheLatestJobErrorThenANonEmptyAuditError()
    {
        var withErrors = Job("catalog.pricing_refresh", "{}", JobStates.Retryable, ["first", "second"]);
        var failed = Refresh("failed");
        failed.ErrorSummary = "audit failure";

        Assert.Equal("second", CatalogRefreshJobSummary.From(withErrors, refresh: failed).LastError);
        Assert.Equal("audit failure", CatalogRefreshJobSummary.From(Job("catalog.pricing_refresh", "{}", JobStates.Completed), refresh: failed).LastError);
        failed.ErrorSummary = string.Empty;
        Assert.Null(CatalogRefreshJobSummary.From(Job("catalog.pricing_refresh", "{}", JobStates.Completed), refresh: failed).LastError);

        var blank = CatalogRefreshJobSummary.From(Job("catalog.refresh", "{}", JobStates.Retryable, ["  \n"]));
        Assert.Null(blank.ErrorSummary);
        Assert.Equal("x", CatalogRefreshJobSummary.From(Job("catalog.refresh", "{}", JobStates.Retryable, [" x "])).ErrorSummary);
    }

    [Fact]
    public void OpenFailureAndActivityFollowPhoenix()
    {
        var import = Import();
        import.Status = "failed";
        var completedJob = Job("catalog.refresh", "{}", JobStates.Completed);

        var summary = CatalogRefreshJobSummary.From(completedJob, import);

        Assert.True(summary.IsOpenFailure);
        Assert.Equal(FinishedInstant, summary.ActivityAt);
        Assert.Equal((import.Id, 10, 0), (summary.ImportId!.Value, summary.ImportOracleCount!.Value, summary.ImportSkippedCount!.Value));
        Assert.True(CatalogRefreshJobSummary.From(Job("catalog.refresh", "{}", JobStates.Discarded)).IsOpenFailure);
        Assert.False(CatalogRefreshJobSummary.From(Job("catalog.refresh", "{}", JobStates.Completed)).IsOpenFailure);
        Assert.Equal(Inserted.AddMinutes(1), CatalogRefreshJobSummary.From(Job("catalog.refresh", "{}", JobStates.Available)).ActivityAt);
    }

    private static readonly DateTimeOffset Inserted = new(2026, 5, 30, 0, 0, 0, TimeSpan.Zero);

    internal static JobSummary Job(string kind, string args, string state, IReadOnlyList<string>? errors = null) =>
        new(
            11,
            kind,
            "queue",
            state,
            1,
            5,
            args,
            1,
            null,
            [.. (errors ?? []).Select(static (error, index) => new JobError(index + 1, Inserted, error))],
            Inserted,
            Inserted.AddMinutes(1),
            null,
            state == JobStates.Completed ? Inserted.AddMinutes(2) : null,
            null,
            state == JobStates.Discarded ? Inserted.AddMinutes(3) : null,
            null);

    private static CatalogImportRow Import() => new()
    {
        Id = Guid.NewGuid(),
        Game = "mtg",
        Provider = "scryfall",
        DatasetType = "default_cards",
        Status = "completed",
        SourceKind = "snapshot",
        SourceUpdatedAt = new DateTime(2026, 5, 24, 0, 0, 0),
        StartedAt = Finished.AddHours(-1),
        FinishedAt = Finished,
        InsertedAt = Finished.AddHours(-1),
        UpdatedAt = Finished,
        OracleCount = 10,
        PrintCount = 20,
        SetCount = 3,
        WarningSummary = "warned"
    };

    private static CatalogPricingRefreshRow Refresh(string status) => new()
    {
        Id = Guid.NewGuid(),
        Game = "mtg",
        Provider = "scryfall",
        DatasetType = "default_cards",
        Status = status,
        SourceUpdatedAt = new DateTime(2026, 5, 24, 0, 0, 0),
        StartedAt = Finished,
        FinishedAt = Finished,
        InsertedAt = Finished,
        UpdatedAt = Finished
    };
}
