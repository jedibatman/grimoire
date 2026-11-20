using System.Text.Json;
using Grimoire.Server.Features.Catalog.Internal.Ingestion;
using Grimoire.Server.Features.Catalog.Internal.Jobs;
using Grimoire.Server.Features.Catalog.Internal.Persistence;
using Grimoire.Server.Features.Operations.Contracts;
using Microsoft.Extensions.Time.Testing;

namespace Grimoire.Server.IntegrationTests.Catalog.Operations;

/// <summary>
/// The catalog operations contracts frozen by task 4.1: job kinds, queues, partitions, and
/// schedules (design Decision 6), the stored argument shapes Phoenix's workers used, and the
/// shared audit values, text bound, and clock.
/// </summary>
public sealed class CatalogOperationsContractTests
{
    [Fact]
    public void KindsQueuesAndRecoveryMatchTheDesign()
    {
        Assert.Equal(new JobKind("catalog.refresh", "catalog_refresh", 1, AdministratorRecovery: true, 5), CatalogJobKinds.Refresh);
        Assert.Equal(new JobKind("catalog.pricing_refresh", "pricing_refresh", 1, AdministratorRecovery: true, 5), CatalogJobKinds.PricingRefresh);
        Assert.Equal(new JobKind("catalog.signal", "catalog_signal", 1, AdministratorRecovery: false, 5), CatalogJobKinds.Signal);
    }

    [Fact]
    public void SchedulesMatchTheDesign()
    {
        Assert.Equal(
            new JobSchedule("weekly-snapshot", "0 0 0 ? * SUN", "catalog.refresh", """{"source_kind":"snapshot","force":false}""", "snapshot"),
            CatalogJobKinds.WeeklySnapshotSchedule());
        Assert.Equal(
            new JobSchedule("daily-signal", "0 0 0 * * ?", "catalog.signal", "{}", "global"),
            CatalogJobKinds.DailySignalSchedule());
        Assert.Equal(
            new JobSchedule("daily-pricing", "0 0 0 * * ?", "catalog.pricing_refresh", """{"force":false}""", ""),
            CatalogJobKinds.DailyPricingSchedule());
    }

    [Fact]
    public void PartitionsAreTheSourceKindAndTheConfinedPricingFile()
    {
        Assert.Equal("seed", CatalogJobKinds.RefreshUniqueKey(new CatalogRefreshJobArgs("seed")));
        Assert.Equal("snapshot", CatalogJobKinds.RefreshUniqueKey(new CatalogRefreshJobArgs("snapshot", true, "/imports/cards.json")));
        Assert.Equal(string.Empty, CatalogJobKinds.PricingRefreshUniqueKey(new CatalogPricingRefreshJobArgs()));
        Assert.Equal("/imports/cards.json", CatalogJobKinds.PricingRefreshUniqueKey(new CatalogPricingRefreshJobArgs(FromFile: "/imports/cards.json")));
    }

    [Fact]
    public void ArgumentsSerializeAsPhoenixsWorkerArgs()
    {
        Assert.Equal(
            """{"source_kind":"snapshot","force":true,"from_file":"/imports/c.json","sets_from_file":"/imports/s.json"}""",
            JobArgsJson.Serialize(new CatalogRefreshJobArgs("snapshot", true, "/imports/c.json", "/imports/s.json")));
        Assert.Equal("""{"source_kind":"seed","force":false}""", JobArgsJson.Serialize(new CatalogRefreshJobArgs("seed")));
        Assert.Equal("""{"force":false,"from_file":"/imports/c.json"}""", JobArgsJson.Serialize(new CatalogPricingRefreshJobArgs(FromFile: "/imports/c.json")));

        Assert.Equal(
            new CatalogRefreshJobArgs("snapshot"),
            JsonSerializer.Deserialize<CatalogRefreshJobArgs>("""{"source_kind":"snapshot"}""", JobArgsJson.Options));
        Assert.Equal(
            new CatalogPricingRefreshJobArgs(),
            JsonSerializer.Deserialize<CatalogPricingRefreshJobArgs>("{}", JobArgsJson.Options));
        Assert.Throws<JsonException>(() =>
            JsonSerializer.Deserialize<CatalogRefreshJobArgs>("""{"force":true}""", JobArgsJson.Options));
    }

    [Fact]
    public void SignalArgumentsMustBeEmpty()
    {
        Assert.NotNull(JsonSerializer.Deserialize<CatalogSignalJobArgs>("{}", JobArgsJson.Options));
        Assert.Throws<JsonException>(() =>
            JsonSerializer.Deserialize<CatalogSignalJobArgs>("""{"force":true}""", JobArgsJson.Options));
    }

    [Fact]
    public void AuditValuesAreThePhoenixTokens()
    {
        Assert.Equal(
            ("mtg", "scryfall", "default_cards", "full_default_cards", "seed", "snapshot"),
            (CatalogAuditValues.Game, CatalogAuditValues.Provider, CatalogAuditValues.DatasetType,
             CatalogAuditValues.FullCatalogSelection, CatalogAuditValues.SeedSourceKind, CatalogAuditValues.SnapshotSourceKind));
        Assert.Equal(
            ("started", "completed", "failed", "skipped"),
            (CatalogAuditStatuses.Started, CatalogAuditStatuses.Completed, CatalogAuditStatuses.Failed, CatalogAuditStatuses.Skipped));
        Assert.Equal(
            ("queue", "reuse", "skip", "failed"),
            (CatalogSignalDecisions.Queue, CatalogSignalDecisions.Reuse, CatalogSignalDecisions.Skip, CatalogSignalDecisions.Failed));
        Assert.Equal(CatalogAuditValues.FullCatalogSelection, CatalogImportConstants.FullCatalogSelection);
        Assert.Equal(CatalogAuditValues.FullCatalogSelection, CatalogObservationProbe.FullCatalogSelection);
    }

    [Fact]
    public void ErrorSummaryIsBoundedWithoutSplittingASurrogatePair()
    {
        Assert.Null(CatalogAuditText.BoundErrorSummary(null));
        Assert.Equal("short", CatalogAuditText.BoundErrorSummary("short"));

        var exact = new string('x', CatalogAuditText.MaxErrorSummaryLength);
        Assert.Same(exact, CatalogAuditText.BoundErrorSummary(exact));
        Assert.Equal(exact, CatalogAuditText.BoundErrorSummary(exact + "y"));

        var split = new string('x', CatalogAuditText.MaxErrorSummaryLength - 1) + "\U0001F600tail";
        Assert.Equal(new string('x', CatalogAuditText.MaxErrorSummaryLength - 1), CatalogAuditText.BoundErrorSummary(split));
    }

    [Fact]
    public void ClockTruncatesToWholeUtcSecondsWithUnspecifiedKind()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 20, 23, 59, 59, 999, TimeSpan.FromHours(-6)));

        var value = CatalogAuditClock.UtcSeconds(clock);

        Assert.Equal(new DateTime(2026, 11, 21, 5, 59, 59, DateTimeKind.Unspecified), value);
        Assert.Equal(DateTimeKind.Unspecified, value.Kind);
    }
}
