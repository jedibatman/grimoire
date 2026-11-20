using System.Text.Json;
using Grimoire.Server.Features.Catalog.Internal.Ingestion;

namespace Grimoire.Server.Features.Catalog.Internal.Seed;

/// <summary>
/// The committed seed bundle's files in one directory (design Decision 8). The target only
/// reads a bundle at runtime; <see cref="CatalogSeedRefreshCommand"/> writes one into a
/// directory the operator names.
/// </summary>
internal sealed record CatalogSeedBundle(string Directory)
{
    public const string CardsFileName = "default_cards_seed.json.gz";
    public const string ManifestFileName = "default_cards_seed_manifest.json";
    public const string SetsFileName = "sets_seed.json";
    public const string SymbologyFileName = "symbology_seed.json";

    public string CardsPath => Path.Combine(Directory, CardsFileName);

    public string ManifestPath => Path.Combine(Directory, ManifestFileName);

    public string SetsPath => Path.Combine(Directory, SetsFileName);

    public string SymbologyPath => Path.Combine(Directory, SymbologyFileName);

    /// <summary>Reads the manifest fields the import compares.</summary>
    public CatalogSeedManifest ReadManifest()
    {
        return CatalogSeedManifest.Parse(File.ReadAllBytes(ManifestPath));
    }
}

/// <summary>The manifest fields Phoenix <c>seed_datasets!/0</c> and <c>seed_sets_dataset!/0</c> read.</summary>
internal sealed record CatalogSeedManifest(
    string? SourceDownloadUri,
    string? DownloadUri,
    string? SourceUpdatedAt,
    string? Selection,
    string? SetsSourceUri,
    string? SetsUpdatedAt,
    string? GeneratedAt,
    string? SetsDigest)
{
    /// <summary>Parses a manifest. A field that is present but neither a string nor <c>null</c> is a format error.</summary>
    public static CatalogSeedManifest Parse(ReadOnlyMemory<byte> utf8Json)
    {
        using var document = JsonDocument.Parse(utf8Json);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new CatalogSourceFormatException("The seed manifest is not a JSON object.");
        }

        return new CatalogSeedManifest(
            Text(root, "source_download_uri"),
            Text(root, "download_uri"),
            Text(root, "source_updated_at"),
            Text(root, "selection"),
            Text(root, "sets_source_uri"),
            Text(root, "sets_updated_at"),
            Text(root, "generated_at"),
            Text(root, "sets_digest"));
    }

    private static string? Text(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        return value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : throw new CatalogSourceFormatException($"The seed manifest field {name} is not a string.");
    }
}

/// <summary>Where the seed bundle the target reads lives (design Decision 8).</summary>
internal static class CatalogSeedDirectory
{
    /// <summary>The image's copy of the bundle.</summary>
    public const string ImageDefault = "/app/catalog-seed/mtg";

    /// <summary>The committed bundle, relative to the repository root.</summary>
    public static readonly string RepositoryRelative = Path.Combine("src", "priv", "catalog", "mtg");

    /// <summary>
    /// The configured directory (a relative value is taken from the content root); unset,
    /// the nearest ancestor of the content root that holds the committed bundle; otherwise
    /// <see cref="ImageDefault"/>.
    /// </summary>
    public static string Resolve(string? configured, string contentRootPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(contentRootPath);

        if (!string.IsNullOrWhiteSpace(configured))
        {
            return Path.GetFullPath(configured, Path.GetFullPath(contentRootPath));
        }

        for (var directory = new DirectoryInfo(Path.GetFullPath(contentRootPath));
             directory is not null;
             directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, RepositoryRelative);
            if (File.Exists(Path.Combine(candidate, CatalogSeedBundle.ManifestFileName)))
            {
                return candidate;
            }
        }

        return ImageDefault;
    }
}
