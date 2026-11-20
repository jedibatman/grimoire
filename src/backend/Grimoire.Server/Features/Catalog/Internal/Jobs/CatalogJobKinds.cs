using System.Text.Json.Serialization;
using Grimoire.Server.Features.Catalog.Internal.Persistence;
using Grimoire.Server.Features.Operations.Contracts;

namespace Grimoire.Server.Features.Catalog.Internal.Jobs;

/// <summary>
/// The Catalog job kinds, queues, partition keys, and recurring schedules it declares to
/// Operations (migrate-catalog-ingestion-operations design Decisions 5 and 6, frozen by task
/// 4.1). The handler that runs each kind registers it with
/// <see cref="OperationsRegistration.AddJobKind{TArgs, THandler}"/> using the
/// <see cref="JobKind"/> here, and its schedule with
/// <see cref="OperationsRegistration.AddJobSchedule"/>.
/// </summary>
internal static class CatalogJobKinds
{
    public const string RefreshKind = "catalog.refresh";
    public const string RefreshQueue = "catalog_refresh";

    public const string PricingRefreshKind = "catalog.pricing_refresh";
    public const string PricingRefreshQueue = "pricing_refresh";

    public const string SignalKind = "catalog.signal";
    public const string SignalQueue = "catalog_signal";

    /// <summary>The <c>catalog_signal</c> partition: one incomplete signal evaluation at a time.</summary>
    public const string SignalUniqueKey = "global";

    /// <summary>The <c>pricing_refresh</c> partition of remote work (no server-local file).</summary>
    public const string RemotePricingUniqueKey = "";

    public const string WeeklySnapshotScheduleName = "weekly-snapshot";
    public const string WeeklySnapshotCron = "0 0 0 ? * SUN";

    public const string DailySignalScheduleName = "daily-signal";
    public const string DailySignalCron = "0 0 0 * * ?";

    public const string DailyPricingScheduleName = "daily-pricing";
    public const string DailyPricingCron = "0 0 0 * * ?";

    /// <summary>Lane I's kind: administrators may retry and cancel it.</summary>
    public static JobKind Refresh { get; } = new(RefreshKind, RefreshQueue, AdministratorRecovery: true);

    /// <summary>Lane R's kind: administrators may retry and cancel it.</summary>
    public static JobKind PricingRefresh { get; } = new(PricingRefreshKind, PricingRefreshQueue, AdministratorRecovery: true);

    /// <summary>Lane R's kind: not administrator-recoverable.</summary>
    public static JobKind Signal { get; } = new(SignalKind, SignalQueue);

    /// <summary>The <c>catalog_refresh</c> partition: the normalized source kind.</summary>
    public static string RefreshUniqueKey(CatalogRefreshJobArgs args)
    {
        ArgumentNullException.ThrowIfNull(args);

        return args.SourceKind;
    }

    /// <summary>
    /// The <c>pricing_refresh</c> partition: the confined <c>from_file</c> path, or
    /// <see cref="RemotePricingUniqueKey"/> for remote work.
    /// </summary>
    public static string PricingRefreshUniqueKey(CatalogPricingRefreshJobArgs args)
    {
        ArgumentNullException.ThrowIfNull(args);

        return args.FromFile ?? RemotePricingUniqueKey;
    }

    /// <summary>Weekly at 00:00 UTC on Sunday: an unforced snapshot refresh.</summary>
    public static JobSchedule WeeklySnapshotSchedule()
    {
        var args = new CatalogRefreshJobArgs(CatalogAuditValues.SnapshotSourceKind);
        return JobSchedule.Create(WeeklySnapshotScheduleName, WeeklySnapshotCron, RefreshKind, args, RefreshUniqueKey(args));
    }

    /// <summary>Daily at 00:00 UTC: one refresh signal evaluation.</summary>
    public static JobSchedule DailySignalSchedule()
    {
        return JobSchedule.Create(DailySignalScheduleName, DailySignalCron, SignalKind, new CatalogSignalJobArgs(), SignalUniqueKey);
    }

    /// <summary>Daily at 00:00 UTC: an unforced remote pricing refresh.</summary>
    public static JobSchedule DailyPricingSchedule()
    {
        var args = new CatalogPricingRefreshJobArgs();
        return JobSchedule.Create(DailyPricingScheduleName, DailyPricingCron, PricingRefreshKind, args, PricingRefreshUniqueKey(args));
    }
}

/// <summary>
/// <c>catalog.refresh</c> arguments, version 1: Phoenix's <c>CatalogRefreshWorker</c> args.
/// <see cref="SourceKind"/> is normalized (<c>seed</c> or <c>snapshot</c>), and a file is a
/// confined server-local path, present only on a snapshot refresh. Absent files are omitted
/// from the stored JSON, as Phoenix omits them.
/// </summary>
internal sealed record CatalogRefreshJobArgs(
    string SourceKind,
    bool Force = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? FromFile = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? SetsFromFile = null);

/// <summary>
/// <c>catalog.pricing_refresh</c> arguments, version 1: Phoenix's
/// <c>PricingRefreshWorker</c> args. <see cref="FromFile"/> is a confined server-local path,
/// omitted from the stored JSON when absent.
/// </summary>
internal sealed record CatalogPricingRefreshJobArgs(
    bool Force = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? FromFile = null);

/// <summary>
/// <c>catalog.signal</c> arguments, version 1: none. Any member is malformed, as Phoenix's
/// <c>normalize_mtg_catalog_signal_job_args/1</c> requires an empty map, so the job is
/// cancelled.
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record CatalogSignalJobArgs;
