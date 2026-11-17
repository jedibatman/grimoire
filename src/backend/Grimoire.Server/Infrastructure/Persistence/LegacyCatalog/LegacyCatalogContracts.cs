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
/// Compares the configured legacy connection's required table/column/key shape and
/// extension placement with the checked-in manifest, then confirms the connection may
/// select every manifest table, use every manifest schema, and execute every required
/// extension function. Object classes, in check order: <c>table</c>, <c>column</c>,
/// <c>primary_key</c>, <c>index</c>, <c>foreign_key</c>, <c>extension</c>, and
/// <c>privilege</c>. It applies no product readiness rule.
/// </summary>
public interface ILegacyCatalogShapeProbe
{
    Task<LegacyCatalogShapeResult> InspectAsync(CancellationToken cancellationToken);
}
