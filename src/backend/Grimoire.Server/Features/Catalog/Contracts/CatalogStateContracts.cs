namespace Grimoire.Server.Features.Catalog.Contracts;

/// <summary>
/// The catalog feature's public availability states. Readiness, diagnostics, and
/// the bootstrap endpoints report one of these as a stable token.
/// </summary>
public enum CatalogState
{
    Available,
    Absent,
    Incompatible,
    NotReady
}

public static class CatalogStateTokens
{
    public const string Available = "available";
    public const string Absent = "absent";
    public const string Incompatible = "incompatible";
    public const string NotReady = "not_ready";

    public static string ToToken(CatalogState state)
    {
        return state switch
        {
            CatalogState.Available => Available,
            CatalogState.Absent => Absent,
            CatalogState.Incompatible => Incompatible,
            CatalogState.NotReady => NotReady,
            _ => throw new ArgumentOutOfRangeException(nameof(state), state, null)
        };
    }
}

/// <summary>
/// One catalog-state observation. Every member is a fixed token, a manifest version,
/// a SHA-256 digest, or a connection-identity hash; none carries catalog data or a
/// connection string.
/// </summary>
public sealed record CatalogStateResult(
    CatalogState State,
    string Reason,
    string? ObjectClass,
    string ManifestVersion,
    string ExpectedFingerprint,
    string? ObservedFingerprint,
    string? ConnectionIdentityHash)
{
    /// <summary>The reason reported when the legacy catalog could not be observed.</summary>
    public const string ProbeFailedReason = "legacy_catalog_probe_failed";
}

/// <summary>
/// Observes whether the catalog may serve reads: the required legacy shape matches,
/// the completed-import readiness evidence exists, and an explicit inspection
/// verified the same connection.
/// </summary>
public interface ICatalogStateProbe
{
    Task<CatalogStateResult> ObserveAsync(CancellationToken cancellationToken);
}

public sealed record CatalogInspectionResult(
    CatalogState State,
    bool VerificationRecorded,
    string Reason,
    string? ObjectClass,
    string ManifestVersion,
    string ExpectedFingerprint,
    string? ObservedFingerprint,
    string? ConnectionIdentityHash);

/// <summary>
/// The explicit <c>inspect-legacy</c> command: records a matching legacy catalog
/// verification in the target platform database, or clears a stale one.
/// </summary>
public interface ILegacyCatalogInspectionRunner
{
    Task<CatalogInspectionResult> RunAsync(CancellationToken cancellationToken);
}
