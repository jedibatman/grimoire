namespace Grimoire.Server.Features.Catalog.Internal.Persistence;

/// <summary>
/// The fixed values every MTG audit row and catalog row carries, as Phoenix's module
/// attributes (<c>@mtg</c>, <c>@provider</c>, <c>@dataset_type</c>, and
/// <c>@full_catalog_selection</c>), shared by ingestion, pricing, signals, and the console
/// (migrate-catalog-ingestion-operations task 4.1).
/// </summary>
internal static class CatalogAuditValues
{
    public const string Game = "mtg";
    public const string Provider = "scryfall";
    public const string DatasetType = "default_cards";

    /// <summary>The selection of every snapshot import; a seed import records its manifest's selection.</summary>
    public const string FullCatalogSelection = "full_default_cards";

    /// <summary>The <c>catalog_imports.source_kind</c> of a seed import.</summary>
    public const string SeedSourceKind = "seed";

    /// <summary>The <c>catalog_imports.source_kind</c> of a live or local snapshot import.</summary>
    public const string SnapshotSourceKind = "snapshot";
}

/// <summary>
/// The <c>status</c> of a <c>catalog_imports</c> or <c>catalog_pricing_refreshes</c> row
/// (Phoenix <c>Import</c> and <c>PricingRefresh</c> <c>@statuses</c>). A row is inserted
/// <see cref="Started"/> and then completed or failed, or inserted <see cref="Skipped"/> (or,
/// for pricing, <see cref="Failed"/>) with <c>finished_at</c> already set.
/// </summary>
internal static class CatalogAuditStatuses
{
    public const string Started = "started";
    public const string Completed = "completed";
    public const string Failed = "failed";
    public const string Skipped = "skipped";
}

/// <summary>
/// The <c>decision</c> of a <c>catalog_refresh_signal_evaluations</c> row (Phoenix
/// <c>RefreshSignalEvaluation</c> <c>@decisions</c>). <see cref="Queue"/> and
/// <see cref="Reuse"/> link the snapshot job; <see cref="Skip"/> and <see cref="Failed"/>
/// link none.
/// </summary>
internal static class CatalogSignalDecisions
{
    public const string Queue = "queue";
    public const string Reuse = "reuse";
    public const string Skip = "skip";
    public const string Failed = "failed";
}

/// <summary>
/// Audit text and time as the target writes them. The import and pricing
/// <c>error_summary</c> is bounded (design Decision 10) to the same length as a job error;
/// signal text keeps its own Phoenix bounds (280 and 500, grapheme-based, Decision 9).
/// </summary>
internal static class CatalogAuditText
{
    /// <summary>The longest <c>catalog_imports</c> or <c>catalog_pricing_refreshes</c> <c>error_summary</c>.</summary>
    public const int MaxErrorSummaryLength = 2000;

    /// <summary>
    /// Bounds an error summary to <see cref="MaxErrorSummaryLength"/> UTF-16 code units
    /// without splitting a surrogate pair; <see langword="null"/> stays <see langword="null"/>.
    /// </summary>
    public static string? BoundErrorSummary(string? summary)
    {
        if (summary is null || summary.Length <= MaxErrorSummaryLength)
        {
            return summary;
        }

        var length = MaxErrorSummaryLength;
        if (char.IsHighSurrogate(summary[length - 1]))
        {
            length--;
        }

        return summary[..length];
    }
}

/// <summary>
/// The value an audit or catalog <c>timestamp(0) without time zone</c> column takes: the
/// injected clock's UTC instant truncated to whole seconds, as Ecto's <c>:utc_datetime</c>
/// truncates (PostgreSQL would round), with <see cref="DateTimeKind.Unspecified"/> so Npgsql
/// writes it to the column unchanged. Never pass a <see cref="DateTimeOffset"/> to these
/// columns: it converts through the session time zone.
/// </summary>
internal static class CatalogAuditClock
{
    public static DateTime UtcSeconds(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        return UtcSeconds(timeProvider.GetUtcNow());
    }

    public static DateTime UtcSeconds(DateTimeOffset instant)
    {
        var ticks = instant.UtcTicks;
        return new DateTime(ticks - (ticks % TimeSpan.TicksPerSecond), DateTimeKind.Unspecified);
    }
}
