namespace Grimoire.Server.Features.Catalog.Contracts;

/// <summary>
/// The catalog feature's public availability states. Readiness, diagnostics, and
/// the catalog endpoints report one of these as a stable token.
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
/// One catalog-state observation. Every member is a fixed token or a manifest version;
/// none carries catalog data or a connection string.
/// </summary>
/// <param name="State">The catalog state.</param>
/// <param name="Reason">The fixed reason token behind <paramref name="State"/>.</param>
/// <param name="ObjectClass">The fixed object-class token of an unavailable state, if any.</param>
/// <param name="ManifestVersion">The catalog manifest version this build expects.</param>
/// <param name="ObservedManifestVersion">The version the <c>catalog</c> shape row names, or null when there is none.</param>
public sealed record CatalogStateResult(
    CatalogState State,
    string Reason,
    string? ObjectClass,
    string ManifestVersion,
    string? ObservedManifestVersion)
{
    /// <summary>The reason reported when the catalog could not be observed.</summary>
    public const string ProbeFailedReason = "catalog_probe_failed";
}

/// <summary>
/// Observes whether the catalog may serve reads: the <c>catalog</c> shape row names the
/// current manifest version, the target-database marker was verified, and a decisive
/// completed import exists.
/// </summary>
public interface ICatalogStateProbe
{
    Task<CatalogStateResult> ObserveAsync(CancellationToken cancellationToken);
}
