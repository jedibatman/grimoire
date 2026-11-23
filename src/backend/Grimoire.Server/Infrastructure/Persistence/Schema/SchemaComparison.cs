namespace Grimoire.Server.Infrastructure.Persistence.Schema;

/// <summary>
/// The outcome of comparing a live shape with a manifest. Every member is a fixed
/// object-class token, a manifest version, or a SHA-256 digest; none carries row data, a
/// name, or a connection string.
/// </summary>
/// <param name="MismatchedObjectClass">The first differing object class, or <c>null</c> on an exact match.</param>
/// <param name="ManifestVersion">The manifest's version.</param>
/// <param name="ExpectedFingerprint">The manifest's fingerprint.</param>
/// <param name="ObservedFingerprint">The live shape's fingerprint.</param>
public sealed record SchemaComparison(
    string? MismatchedObjectClass,
    string ManifestVersion,
    string ExpectedFingerprint,
    string ObservedFingerprint)
{
    public bool Matches => MismatchedObjectClass is null;
}
