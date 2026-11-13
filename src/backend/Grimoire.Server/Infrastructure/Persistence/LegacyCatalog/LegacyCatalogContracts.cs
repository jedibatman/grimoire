namespace Grimoire.Server.Infrastructure.Persistence.LegacyCatalog;

public enum LegacyCatalogShapeState
{
    Compatible,
    Absent,
    Incompatible
}

public sealed record LegacyCatalogShapeResult(
    LegacyCatalogShapeState State,
    string Reason,
    string? ObjectClass,
    string ManifestVersion,
    string ExpectedFingerprint,
    string? ObservedFingerprint,
    string? ConnectionIdentityHash);

/// <summary>
/// Compares the configured legacy connection's required table/column/key shape with
/// the checked-in manifest. It applies no product readiness rule.
/// </summary>
public interface ILegacyCatalogShapeProbe
{
    Task<LegacyCatalogShapeResult> InspectAsync(CancellationToken cancellationToken);
}
