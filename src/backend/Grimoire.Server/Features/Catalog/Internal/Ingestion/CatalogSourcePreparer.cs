using System.Security.Cryptography;
using Grimoire.Server.Features.Catalog.Internal.Scryfall;
using Grimoire.Server.Features.Catalog.Internal.Seed;
using Grimoire.Server.Infrastructure.Diagnostics;
using Microsoft.Extensions.Options;

namespace Grimoire.Server.Features.Catalog.Internal.Ingestion;

/// <summary>Where the card source comes from.</summary>
/// <param name="FilePath">The confined local card file or the seed file; <see langword="null"/> for live work until materialized.</param>
/// <param name="LiveDataset">The live <c>default_cards</c> metadata, downloaded by <see cref="CatalogSourcePreparer.MaterializeCardFileAsync"/>.</param>
internal sealed record CatalogCardSource(string? FilePath, ScryfallBulkDataset? LiveDataset);

/// <summary>
/// Where the set source comes from: fetched <c>/sets</c> bytes or a local sets file's bytes
/// read at preparation (<paramref name="FetchedBody"/>), or the seed sets file, read at load.
/// </summary>
internal sealed record CatalogSetSource(ReadOnlyMemory<byte>? FetchedBody, string? FilePath);

/// <summary>A resolved import source and the provenance its audit records.</summary>
internal sealed record CatalogPreparedSource(
    CatalogSourceRequest Request,
    CatalogImportProvenance Provenance,
    CatalogCardSource Cards,
    CatalogSetSource Sets);

/// <summary>A request the import refuses before any audit, naming the request field.</summary>
internal sealed class CatalogSourceRequestException : Exception
{
    public CatalogSourceRequestException()
    {
    }

    public CatalogSourceRequestException(string message)
        : base(message)
    {
    }

    public CatalogSourceRequestException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public CatalogSourceRequestException(string field, string message)
        : base(message)
    {
        Field = field;
    }

    /// <summary>The snake_case request field: <c>source_kind</c>, <c>from_file</c>, or <c>sets_from_file</c>.</summary>
    public string? Field { get; }
}

/// <summary>
/// Resolves an import source and its provenance outside any transaction (design
/// Decision 7, step 1), ported from Phoenix <c>sync_mtg/1</c>, <c>bootstrap_mtg/1</c>,
/// <c>local_file_dataset!/1</c>, <c>local_sets_dataset!/1</c>, <c>seed_datasets!/0</c>,
/// and <c>seed_sets_dataset!/0</c>.
/// </summary>
/// <remarks>
/// Phoenix's order is kept for the caller: <see cref="PrepareAsync"/> fetches the live
/// metadata and <c>/sets</c> before the no-op and skip rules run, and
/// <see cref="MaterializeCardFileAsync"/> downloads the bulk file after the
/// <c>started</c> audit, so a download failure leaves that audit unfinished.
/// </remarks>
internal sealed class CatalogSourcePreparer(
    IScryfallSource scryfall,
    IOptions<CatalogIngestionOptions> options,
    CatalogSeedBundle seedBundle,
    TimeProvider timeProvider,
    ILogger<CatalogSourcePreparer> logger)
{
    /// <summary>The set source URI Phoenix records when the manifest names none.</summary>
    public const string LocalSeedSetsUri = "local://sets_seed.json";

    public async Task<CatalogPreparedSource> PrepareAsync(CatalogSourceRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.IsSeed)
        {
            if (request.FromFile is not null)
            {
                throw new CatalogSourceRequestException("from_file", "is not supported for seed imports");
            }

            if (request.SetsFromFile is not null)
            {
                throw new CatalogSourceRequestException("sets_from_file", "is not supported for seed imports");
            }

            return PrepareSeed(request);
        }

        if (!request.IsSnapshot)
        {
            throw new CatalogSourceRequestException("source_kind", "is invalid");
        }

        // Confine both paths before any network call, so a refusal costs nothing.
        var cardFile = request.FromFile is null ? null : ConfineOrThrow(request.FromFile, "from_file");
        var setsFile = request.SetsFromFile is null ? null : ConfineOrThrow(request.SetsFromFile, "sets_from_file");

        // A local sets file is read once, right after it is confined; its digest and the set
        // load both use these bytes, so a file replaced in between cannot split them.
        var setsBytes = setsFile is null ? null : await File.ReadAllBytesAsync(setsFile, cancellationToken);

        // sync_cards_dataset/1
        ScryfallBulkDataset? live = null;
        string? downloadUri;
        DateTimeOffset? sourceUpdatedAt;
        long? size;
        if (cardFile is null)
        {
            live = await scryfall.FetchBulkDatasetAsync(CatalogImportConstants.DatasetType, cancellationToken);
            downloadUri = live.DownloadUri;
            sourceUpdatedAt = CatalogDateTimeText.ParseTruncated(live.UpdatedAt);
            size = live.Size;
        }
        else
        {
            (downloadUri, sourceUpdatedAt, size) = LocalFileProvenance(cardFile);
        }

        // sync_sets_dataset/2
        CatalogSetSource sets;
        string? setsUri;
        DateTimeOffset? setsUpdatedAt;
        string? setsDigest;
        if (setsFile is not null && setsBytes is not null)
        {
            (setsUri, setsUpdatedAt, _) = LocalFileProvenance(setsFile);
            setsDigest = Convert.ToHexStringLower(SHA256.HashData(setsBytes));
            sets = new CatalogSetSource(setsBytes, setsFile);
        }
        else if (cardFile is null)
        {
            var fetched = await scryfall.FetchSetsAsync(cancellationToken);
            setsUri = fetched.SourceUri;
            setsUpdatedAt = fetched.ResponseDate ?? CatalogDateTimeText.TruncateToSeconds(timeProvider.GetUtcNow());
            setsDigest = fetched.Sha256;
            sets = new CatalogSetSource(fetched.Body, null);
        }
        else
        {
            (setsUri, setsUpdatedAt, setsDigest) = SeedSetsProvenance(seedBundle.ReadManifest());
            sets = new CatalogSetSource(null, seedBundle.SetsPath);
        }

        return new CatalogPreparedSource(
            request,
            new CatalogImportProvenance(
                CatalogImportConstants.SnapshotSourceKind,
                CatalogImportConstants.FullCatalogSelection,
                downloadUri,
                sourceUpdatedAt,
                size,
                setsUri,
                setsUpdatedAt,
                setsDigest),
            new CatalogCardSource(cardFile, live),
            sets);
    }

    /// <summary>
    /// The card file to stream: the local or seed file as prepared, or the live bulk file
    /// from the cache, downloaded when absent.
    /// </summary>
    public async Task<string> MaterializeCardFileAsync(CatalogPreparedSource source, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);

        if (source.Cards.FilePath is { } path)
        {
            return path;
        }

        var dataset = source.Cards.LiveDataset
            ?? throw new InvalidOperationException("A prepared source has neither a card file nor live metadata.");
        return (await scryfall.EnsureBulkFileAsync(dataset, cancellationToken)).Path;
    }

    /// <summary>
    /// Opens the card file to stream. A confined local file is confined again immediately
    /// before it opens, so a link or file swapped in after preparation that now leads outside
    /// the import directory is refused, and the stream reads the path that check resolved.
    /// </summary>
    public Stream OpenCardFile(CatalogPreparedSource source, string cardFile, out CatalogCardFileFormat format)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentException.ThrowIfNullOrEmpty(cardFile);

        var path = source.Request.FromFile is null ? cardFile : ConfineOrThrow(cardFile, "from_file");
        return CatalogCardFileReader.OpenFile(path, out format);
    }

    /// <summary>
    /// Loads and resolves the set source after the <c>started</c> audit (design
    /// Decision 7, step 2). A parse failure throws <see cref="CatalogSourceFormatException"/>.
    /// </summary>
    public static async Task<CatalogResolvedSets> LoadSetsAsync(CatalogPreparedSource source, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);

        var bytes = source.Sets.FetchedBody
            ?? await File.ReadAllBytesAsync(
                source.Sets.FilePath ?? throw new InvalidOperationException("A prepared source has no set source."),
                cancellationToken);
        return CatalogSetResolver.Load(bytes);
    }

    private CatalogPreparedSource PrepareSeed(CatalogSourceRequest request)
    {
        // seed_datasets!/0
        var manifest = seedBundle.ReadManifest();
        var (setsUri, setsUpdatedAt, setsDigest) = SeedSetsProvenance(manifest);
        return new CatalogPreparedSource(
            request,
            new CatalogImportProvenance(
                CatalogImportConstants.SeedSourceKind,
                manifest.Selection,
                manifest.SourceDownloadUri ?? manifest.DownloadUri,
                CatalogDateTimeText.ParseTruncated(manifest.SourceUpdatedAt),
                new FileInfo(seedBundle.CardsPath).Length,
                setsUri,
                setsUpdatedAt,
                setsDigest),
            new CatalogCardSource(seedBundle.CardsPath, null),
            new CatalogSetSource(null, seedBundle.SetsPath));
    }

    /// <summary><c>seed_sets_dataset!/0</c>: the manifest's set provenance, with Phoenix's fallbacks.</summary>
    private (string Uri, DateTimeOffset? UpdatedAt, string Digest) SeedSetsProvenance(CatalogSeedManifest manifest)
    {
        return (
            manifest.SetsSourceUri ?? LocalSeedSetsUri,
            CatalogDateTimeText.ParseTruncated(manifest.SetsUpdatedAt ?? manifest.GeneratedAt),
            manifest.SetsDigest ?? FileDigest(seedBundle.SetsPath));
    }

    private string ConfineOrThrow(string requestedPath, string field)
    {
        var result = CatalogImportPathConfinement.Confine(options.Value.ImportDirectory, requestedPath);
        if (result.CanonicalPath is { } canonical)
        {
            return canonical;
        }

        DiagnosticEvents.CatalogImportPathRefused(logger, field, result.Refusal!.Value.ToString(), Path.GetFileName(requestedPath));
        throw new CatalogSourceRequestException(field, result.Message!);
    }

    /// <summary>
    /// <c>local_file_dataset!/1</c>: <c>file://</c> plus the path, the modification time in
    /// whole UTC seconds, and the size.
    /// </summary>
    public static (string Uri, DateTimeOffset UpdatedAt, long Size) LocalFileProvenance(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);

        var file = new FileInfo(path);
        return (
            "file://" + file.FullName,
            CatalogDateTimeText.TruncateToSeconds(new DateTimeOffset(file.LastWriteTimeUtc, TimeSpan.Zero)),
            file.Length);
    }

    /// <summary><c>file_digest!/1</c>: the lowercase hexadecimal SHA-256 of the file bytes.</summary>
    public static string FileDigest(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }
}
