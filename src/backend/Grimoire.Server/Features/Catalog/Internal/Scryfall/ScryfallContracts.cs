namespace Grimoire.Server.Features.Catalog.Internal.Scryfall;

/// <summary>
/// The Scryfall source the catalog import, the seed refresh, pricing, and refresh signals
/// read (design Decisions 7 to 9), ported from Phoenix <c>Grimoire.Catalog.Scryfall</c>.
/// Every call sends Phoenix's <c>user-agent</c> and <c>accept</c> headers, never retries,
/// and fails with <see cref="ScryfallSourceException"/>.
/// </summary>
internal interface IScryfallSource
{
    /// <summary>
    /// <c>fetch_bulk_dataset!/1</c>: the <c>/bulk-data</c> row whose <c>type</c> is
    /// <paramref name="datasetType"/>, such as <c>default_cards</c>.
    /// </summary>
    Task<ScryfallBulkDataset> FetchBulkDatasetAsync(string datasetType, CancellationToken cancellationToken);

    /// <summary>
    /// <c>/sets</c> as fetched. The body must be a JSON array or an object with a
    /// <c>data</c> array. Its digest is the SHA-256 of these bytes (design Decision 10).
    /// </summary>
    Task<ScryfallFetchedDocument> FetchSetsAsync(CancellationToken cancellationToken);

    /// <summary><c>/symbology</c> as fetched, with the same shape rule as <c>/sets</c>.</summary>
    Task<ScryfallFetchedDocument> FetchSymbologyAsync(CancellationToken cancellationToken);

    /// <summary>
    /// <c>ensure_bulk_file!/1</c>: the dataset's file in the cache directory, named by the
    /// base name of its download URI's path. An existing file is reused without
    /// validation, as the baseline specifies. Otherwise the file is downloaded into
    /// <c>&lt;name&gt;.part</c>, which is renamed when complete. The URI must use HTTPS.
    /// </summary>
    Task<ScryfallCachedBulkFile> EnsureBulkFileAsync(ScryfallBulkDataset dataset, CancellationToken cancellationToken);
}

/// <summary>One <c>/bulk-data</c> row.</summary>
/// <param name="Type">The row's <c>type</c>.</param>
/// <param name="DownloadUri">
/// The download URI field <see cref="ScryfallBulkFields.Pair"/> chooses, when it is a JSON
/// string, else <see langword="null"/>.
/// </param>
/// <param name="UpdatedAt">The <c>updated_at</c> text exactly as sent when it is a JSON string, else <see langword="null"/>.</param>
/// <param name="Size">The size field paired with that URI, when it is a JSON integer, else <see langword="null"/>.</param>
/// <param name="MetadataJson">
/// The row's raw JSON bytes, so a caller that validates field types itself (the refresh
/// signals) reads exactly what Scryfall sent.
/// </param>
internal sealed record ScryfallBulkDataset(
    string Type,
    string? DownloadUri,
    string? UpdatedAt,
    long? Size,
    ReadOnlyMemory<byte> MetadataJson);

/// <summary>A Scryfall document as fetched.</summary>
/// <param name="SourceUri">The requested URI, for example <c>https://api.scryfall.com/sets</c>.</param>
/// <param name="Body">The response body bytes after content decoding, exactly as received.</param>
/// <param name="ResponseDate">The response <c>Date</c> header truncated to whole seconds, or <see langword="null"/> when absent.</param>
/// <param name="Sha256">The lowercase hexadecimal SHA-256 of <paramref name="Body"/>.</param>
internal sealed record ScryfallFetchedDocument(
    string SourceUri,
    ReadOnlyMemory<byte> Body,
    DateTimeOffset? ResponseDate,
    string Sha256)
{
    /// <summary>The body length in bytes.</summary>
    public long Size => Body.Length;
}

/// <summary>A bulk file in the cache directory.</summary>
/// <param name="Path">The cache file path.</param>
/// <param name="Reused">True when an existing cache file was reused without download.</param>
internal sealed record ScryfallCachedBulkFile(string Path, bool Reused);

/// <summary>A Scryfall request or response the source cannot use.</summary>
internal sealed class ScryfallSourceException : Exception
{
    public ScryfallSourceException()
    {
    }

    public ScryfallSourceException(string message)
        : base(message)
    {
    }

    public ScryfallSourceException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
