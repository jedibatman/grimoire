using Grimoire.Server.Features.Catalog.Internal.Seed;

namespace Grimoire.Server.Features.Catalog.Internal.Ingestion;

/// <summary>
/// The ingestion settings under <c>Catalog</c> (design Decisions 8, 10, and 11).
/// </summary>
internal sealed class CatalogIngestionOptions
{
    public const string SectionName = "Catalog";

    /// <summary>
    /// Where the copy of the committed seed bundle lives. Unset, it is the repository's
    /// <c>src/priv/catalog/mtg</c> above the content root on the host, else
    /// <see cref="CatalogSeedDirectory.ImageDefault"/> (see <see cref="CatalogSeedDirectory.Resolve"/>).
    /// </summary>
    public string? SeedDirectory { get; set; }

    /// <summary>
    /// The bulk-file cache. Unset, it is Phoenix's default, <c>~/.cache/grimoire/catalog</c>
    /// under the current user's home directory.
    /// </summary>
    public string? CacheDirectory { get; set; }

    /// <summary>
    /// The only directory server-local import files may come from (design Decision 11).
    /// Unset, every server-local path is refused.
    /// </summary>
    public string? ImportDirectory { get; set; }

    public ScryfallClientOptions Scryfall { get; set; } = new();

    /// <summary>The cache directory, or Phoenix's default when unset.</summary>
    public string ResolveCacheDirectory()
    {
        return string.IsNullOrWhiteSpace(CacheDirectory)
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".cache",
                "grimoire",
                "catalog")
            : CacheDirectory;
    }
}

/// <summary>
/// The Scryfall client settings, Phoenix's <c>SCRYFALL_API_BASE_URL</c> and
/// <c>SCRYFALL_USER_AGENT</c>.
/// </summary>
internal sealed class ScryfallClientOptions
{
    public const string DefaultApiBaseUrl = "https://api.scryfall.com";
    public const string DefaultUserAgent = "Grimoire/0.1 (+https://github.com/jedibatman/grimoire)";

    public string ApiBaseUrl { get; set; } = DefaultApiBaseUrl;

    public string UserAgent { get; set; } = DefaultUserAgent;
}
