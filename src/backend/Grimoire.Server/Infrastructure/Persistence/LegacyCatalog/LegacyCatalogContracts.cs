namespace Grimoire.Server.Infrastructure.Persistence.LegacyCatalog;

public enum CatalogState
{
    Available,
    Absent,
    Incompatible,
    NotReady
}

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

public interface ILegacyCatalogShapeProbe
{
    Task<LegacyCatalogShapeResult> InspectAsync(CancellationToken cancellationToken);
}

public sealed record CatalogStateResult(
    CatalogState State,
    string Reason,
    string? ObjectClass,
    string ManifestVersion,
    string ExpectedFingerprint,
    string? ObservedFingerprint,
    string? ConnectionIdentityHash);

public interface ILegacyCatalogObservationProbe
{
    Task<CatalogStateResult> ObserveAsync(CancellationToken cancellationToken);
}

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

public interface ILegacyCatalogInspectionRunner
{
    Task<CatalogInspectionResult> RunAsync(CancellationToken cancellationToken);
}

public sealed record CatalogCardSummary(
    Guid Id,
    string Name,
    IReadOnlyList<string> FaceNames,
    Guid? FeaturedPrintId,
    string? SetCode,
    string? SetName,
    string? CollectorNumber,
    DateOnly? ReleasedAt,
    string? ImageUri);

public sealed record CatalogFeaturedPrint(
    Guid Id,
    string SetCode,
    string SetName,
    string CollectorNumber,
    DateOnly? ReleasedAt,
    string? ImageUri,
    string? ScryfallUri);

public sealed record CatalogCardDetail(
    Guid Id,
    string Name,
    IReadOnlyList<string> FaceNames,
    CatalogFeaturedPrint? FeaturedPrint);

public sealed record CatalogPage(
    IReadOnlyList<CatalogCardSummary> Items,
    int Page,
    int PageSize,
    bool HasMore);

public interface ICatalogReader
{
    Task<CatalogPage> ListAsync(
        string? query,
        int page,
        CancellationToken cancellationToken);

    Task<CatalogCardDetail?> GetDetailAsync(
        Guid id,
        CancellationToken cancellationToken);
}
