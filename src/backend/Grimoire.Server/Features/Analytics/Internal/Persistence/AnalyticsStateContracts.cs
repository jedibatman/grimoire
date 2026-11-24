namespace Grimoire.Server.Features.Analytics.Internal.Persistence;

/// <summary>
/// Whether analytics reads and writes may run. Analytics is available only when the
/// readiness gate is open (the database marker matched this server and database) and the
/// <c>analytics</c> shape row names manifest version 1. Collection and catalog state do not
/// gate it; a capture separately needs the collection reader to answer available.
/// </summary>
internal enum AnalyticsState
{
    Available,

    /// <summary>No <c>analytics</c> shape row: <c>migrate</c> has not created the tables.</summary>
    Absent,

    /// <summary>The shape row names another version, the marker is unverified, or the probe failed.</summary>
    Incompatible
}

/// <summary>The fixed reason tokens behind an <see cref="AnalyticsStateResult"/>.</summary>
internal static class AnalyticsStateReasons
{
    public const string Available = "analytics_available";
    public const string ShapeAbsent = "analytics_shape_absent";
    public const string ShapeIncompatible = "analytics_shape_incompatible";
    public const string MarkerUnverified = "analytics_marker_unverified";
    public const string ProbeFailed = "analytics_probe_failed";
}

/// <summary>
/// One analytics-state observation. Every member is a fixed token; none carries analytics
/// data, a manifest value read from the database, or a connection string.
/// </summary>
/// <param name="State">The analytics state.</param>
/// <param name="Reason">The <see cref="AnalyticsStateReasons"/> token behind <paramref name="State"/>.</param>
internal sealed record AnalyticsStateResult(AnalyticsState State, string Reason)
{
    public bool IsAvailable => State == AnalyticsState.Available;
}

/// <summary>
/// The analytics gate. It reads only <c>grimoire_platform.shape_versions</c> and the
/// readiness gate, with no cache, so every call reflects the database at that moment. It is
/// not an input to <c>/health/ready</c>. The dashboard, event, and usage routes, the capture
/// service, and the retry handler consult it before touching an analytics table; the
/// product-access routes and <c>grant-analytics</c> do not, because they touch only
/// Accounts.
/// </summary>
internal interface IAnalyticsStateProbe
{
    /// <summary>
    /// Observes the analytics state. A failed read answers
    /// <see cref="AnalyticsState.Incompatible"/> with <see cref="AnalyticsStateReasons.ProbeFailed"/>;
    /// only cancellation of <paramref name="cancellationToken"/> throws.
    /// </summary>
    Task<AnalyticsStateResult> ObserveAsync(CancellationToken cancellationToken);
}
