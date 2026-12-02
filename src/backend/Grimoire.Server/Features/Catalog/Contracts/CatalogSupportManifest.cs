using Grimoire.GameRules.Compilation;

namespace Grimoire.Server.Features.Catalog.Contracts;

/// <summary>Why the process holds the support manifest it holds.</summary>
public enum CatalogSupportManifestAvailability
{
    /// <summary>The committed manifest was read and parsed.</summary>
    Available,

    /// <summary>The seed directory has no readable manifest file.</summary>
    ManifestMissing,

    /// <summary>The file is not a well-formed manifest of the current format.</summary>
    ManifestMalformed,

    /// <summary>The file names another parser version or grammar digest than the rules library's.</summary>
    ManifestVersionMismatch
}

/// <summary>The written form of each <see cref="CatalogSupportManifestAvailability"/>.</summary>
public static class CatalogSupportManifestAvailabilityTokens
{
    public const string Available = "available";
    public const string ManifestMissing = "manifest_missing";
    public const string ManifestMalformed = "manifest_malformed";
    public const string ManifestVersionMismatch = "manifest_version_mismatch";

    public static string ToToken(CatalogSupportManifestAvailability availability)
    {
        return availability switch
        {
            CatalogSupportManifestAvailability.Available => Available,
            CatalogSupportManifestAvailability.ManifestMissing => ManifestMissing,
            CatalogSupportManifestAvailability.ManifestMalformed => ManifestMalformed,
            CatalogSupportManifestAvailability.ManifestVersionMismatch => ManifestVersionMismatch,
            _ => throw new ArgumentOutOfRangeException(nameof(availability), availability, null)
        };
    }
}

/// <summary>
/// The process's rules support manifest, read from the catalog seed directory once per process.
/// It is process-lifetime data: <see cref="EnsureLoadedAsync"/> loads it before any work that
/// reads it (the web host's start, or the <c>playtest-coverage</c> mode before it runs), and
/// nothing loads it on first use.
/// </summary>
public interface ICatalogSupportManifest
{
    /// <summary>The parsed manifest, or <see cref="SupportManifest.Unavailable"/> when <see cref="Availability"/> is not available.</summary>
    /// <exception cref="InvalidOperationException"><see cref="EnsureLoadedAsync"/> has not completed.</exception>
    SupportManifest Manifest { get; }

    /// <summary>Whether the manifest was read, or why not.</summary>
    /// <exception cref="InvalidOperationException"><see cref="EnsureLoadedAsync"/> has not completed.</exception>
    CatalogSupportManifestAvailability Availability { get; }

    /// <summary>Performs the one load, shared by concurrent callers, or returns the completed load.</summary>
    Task EnsureLoadedAsync(CancellationToken cancellationToken);
}
