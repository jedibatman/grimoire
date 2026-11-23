using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.Schema;

namespace Grimoire.Server.Features.Accounts.Internal.Persistence;

/// <summary>
/// The identity shape: <c>public.users</c>, <c>public.external_identities</c>, and the
/// <c>citext</c> extension, as the checked-in <c>IdentityShape.v1.json</c> records them.
/// A database matches only on exact set equality between its <c>pg_catalog</c>
/// projection and the manifest.
/// </summary>
internal static class IdentityShape
{
    private static readonly Lazy<SchemaManifest> CurrentManifest = new(Load);

    /// <summary>The manifest version the database marker records.</summary>
    public static string ManifestVersion => CurrentManifest.Value.Version;

    /// <summary>The manifest's fingerprint.</summary>
    public static string ExpectedFingerprint => CurrentManifest.Value.Fingerprint;

    internal static SchemaManifest Manifest => CurrentManifest.Value;

    /// <summary>
    /// Projects the live shape through <paramref name="reader"/>, which checks every
    /// statement against the read-only command policy, and compares it with the manifest.
    /// </summary>
    public static Task<SchemaComparison> CompareAsync(
        ReadOnlyStatementExecutor reader,
        CancellationToken cancellationToken)
    {
        return Manifest.CompareAsync(reader, cancellationToken);
    }

    private static SchemaManifest Load()
    {
        var manifest = SchemaManifest.Load(".IdentityShape.v1.json");
        if (manifest.Version != "v1" ||
            manifest.Shape.Extensions.Count == 0 ||
            !manifest.Shape.QualifiedTableNames.SequenceEqual(
                ["public.external_identities", "public.users"],
                StringComparer.Ordinal))
        {
            throw new InvalidOperationException("The identity shape manifest is invalid.");
        }

        return manifest;
    }
}
