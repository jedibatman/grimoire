namespace Grimoire.Server.Features.Catalog.Contracts;

/// <summary>
/// The catalog shape a feature that references the catalog tables gates on: the
/// <c>grimoire_platform.target_shape_versions</c> key and the manifest version this build
/// expects that row to name. The catalog's own manifest must declare this version.
/// </summary>
public static class CatalogShapeVersion
{
    /// <summary>The <c>target_shape_versions</c> key the catalog step stamps.</summary>
    public const string ShapeName = "catalog";

    /// <summary>The catalog manifest version this build expects.</summary>
    public const string ManifestVersion = "v3";
}
