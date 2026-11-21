using System.Buffers;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Grimoire.Server.Features.Catalog.Internal.Ingestion;
using Grimoire.Server.Infrastructure.Diagnostics;
using Microsoft.Extensions.Options;

namespace Grimoire.Server.Features.Catalog.Internal.Scryfall;

/// <summary>
/// <see cref="IScryfallSource"/> over <see cref="IHttpClientFactory"/>, ported from
/// Phoenix <c>Grimoire.Catalog.Scryfall</c>: the same base URL, paths, headers, no
/// retries, and a 30-second receive timeout. A JSON request must finish within the
/// timeout; a bulk download may take longer but fails when one read waits longer.
/// </summary>
/// <remarks>
/// One deliberate tightening: a non-success status fails the call. Phoenix's
/// <c>Req.get!</c> returned the error response, which failed later on the body shape
/// for JSON requests and was cached as the bulk file for a download.
/// </remarks>
internal sealed class ScryfallHttpSource(
    IHttpClientFactory httpClientFactory,
    IOptions<CatalogIngestionOptions> options,
    ILogger<ScryfallHttpSource> logger) : IScryfallSource
{
    /// <summary>The named client <see cref="CatalogIngestionServiceCollectionExtensions"/> configures.</summary>
    public const string HttpClientName = "Grimoire.Catalog.Scryfall";

    /// <summary>Phoenix's <c>accept</c> header.</summary>
    public const string AcceptHeader = "application/json;q=0.9,*/*;q=0.8";

    /// <summary>Phoenix's <c>@default_receive_timeout</c>.</summary>
    public static readonly TimeSpan ReceiveTimeout = TimeSpan.FromSeconds(30);

    private const int DownloadBufferSize = 128 * 1024;

    // One download per cache file at a time in this process; the fixed .part name is shared.
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> DownloadGates = new(StringComparer.Ordinal);

    public async Task<ScryfallBulkDataset> FetchBulkDatasetAsync(string datasetType, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(datasetType);

        var document = await FetchAsync("/bulk-data", cancellationToken);
        using var json = ParseJson(document, "/bulk-data");
        if (json.RootElement.ValueKind != JsonValueKind.Object ||
            !json.RootElement.TryGetProperty("data", out var data) ||
            data.ValueKind != JsonValueKind.Array)
        {
            throw new ScryfallSourceException("Unexpected Scryfall /bulk-data response shape");
        }

        foreach (var row in data.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Object)
            {
                throw new ScryfallSourceException("Unexpected Scryfall /bulk-data response shape");
            }

            if (row.TryGetProperty("type", out var type) &&
                type.ValueKind == JsonValueKind.String &&
                type.ValueEquals(datasetType))
            {
                var (uriField, sizeField) = ScryfallBulkFields.Pair(row);
                return new ScryfallBulkDataset(
                    datasetType,
                    StringOrNull(row, uriField),
                    StringOrNull(row, "updated_at"),
                    row.TryGetProperty(sizeField, out var size) &&
                    size.ValueKind == JsonValueKind.Number &&
                    size.TryGetInt64(out var bytes)
                        ? bytes
                        : null,
                    RawBytes(row));
            }
        }

        throw new ScryfallSourceException($"Scryfall bulk dataset \"{datasetType}\" was not found");
    }

    public async Task<ScryfallFetchedDocument> FetchSetsAsync(CancellationToken cancellationToken)
    {
        var document = await FetchAsync("/sets", cancellationToken);
        RequireRowsShape(document, "/sets");
        return document;
    }

    public async Task<ScryfallFetchedDocument> FetchSymbologyAsync(CancellationToken cancellationToken)
    {
        var document = await FetchAsync("/symbology", cancellationToken);
        RequireRowsShape(document, "/symbology");
        return document;
    }

    public async Task<ScryfallCachedBulkFile> EnsureBulkFileAsync(
        ScryfallBulkDataset dataset,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(dataset);

        var downloadUri = RequireHttps(dataset.DownloadUri);
        var fileName = Path.GetFileName(Uri.UnescapeDataString(downloadUri.AbsolutePath));
        if (string.IsNullOrEmpty(fileName) || fileName is "." or "..")
        {
            throw new ScryfallSourceException("The Scryfall download URI does not name a file.");
        }

        var cacheDirectory = options.Value.ResolveCacheDirectory();
        var cachePath = Path.Combine(cacheDirectory, fileName);
        var gate = DownloadGates.GetOrAdd(Path.GetFullPath(cachePath), static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken);
        try
        {
            if (File.Exists(cachePath))
            {
                TargetDiagnosticEvents.CatalogBulkFileReused(logger, fileName);
                return new ScryfallCachedBulkFile(cachePath, Reused: true);
            }

            Directory.CreateDirectory(cacheDirectory);
            var partPath = cachePath + ".part";
            File.Delete(partPath);

            var started = Stopwatch.GetTimestamp();
            long bytes;
            try
            {
                bytes = await DownloadAsync(downloadUri, partPath, cancellationToken);
                File.Move(partPath, cachePath, overwrite: true);
            }
            catch
            {
                TryDelete(partPath);
                throw;
            }

            var elapsedMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            TargetDiagnosticEvents.CatalogBulkFileDownloaded(logger, fileName, bytes, elapsedMs);
            return new ScryfallCachedBulkFile(cachePath, Reused: false);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>
    /// <c>URI.merge(base, path)</c>: an absolute path replaces the base URL's path, so
    /// <c>/sets</c> on <c>https://host/v1</c> is <c>https://host/sets</c>.
    /// </summary>
    public static Uri EndpointUri(string apiBaseUrl, string path)
    {
        if (!Uri.TryCreate(apiBaseUrl, UriKind.Absolute, out var baseUri))
        {
            throw new ScryfallSourceException("The Scryfall API base URL is not an absolute URL.");
        }

        return new Uri(baseUri, path);
    }

    private async Task<ScryfallFetchedDocument> FetchAsync(string path, CancellationToken cancellationToken)
    {
        var uri = EndpointUri(options.Value.Scryfall.ApiBaseUrl, path);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(ReceiveTimeout);

        try
        {
            using var request = CreateRequest(uri);
            using var response = await CreateClient().SendAsync(
                request,
                HttpCompletionOption.ResponseContentRead,
                timeout.Token);
            RequireSuccess(response, path);

            var body = await response.Content.ReadAsByteArrayAsync(timeout.Token);
            var date = response.Headers.Date is { } sent ? ElixirDateTime.TruncateToSeconds(sent) : (DateTimeOffset?)null;
            return new ScryfallFetchedDocument(
                uri.AbsoluteUri,
                body,
                date,
                Convert.ToHexStringLower(SHA256.HashData(body)));
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            throw new ScryfallSourceException($"The Scryfall {path} request timed out.", exception);
        }
        catch (HttpRequestException exception)
        {
            throw new ScryfallSourceException($"The Scryfall {path} request failed.", exception);
        }
    }

    private async Task<long> DownloadAsync(Uri downloadUri, string partPath, CancellationToken cancellationToken)
    {
        using var headerTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        headerTimeout.CancelAfter(ReceiveTimeout);

        try
        {
            using var request = CreateRequest(downloadUri);
            using var response = await CreateClient().SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                headerTimeout.Token);
            RequireSuccess(response, "bulk download");

            await using var body = await response.Content.ReadAsStreamAsync(cancellationToken);
            await using var file = new FileStream(
                partPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                DownloadBufferSize,
                FileOptions.Asynchronous);

            var buffer = ArrayPool<byte>.Shared.Rent(DownloadBufferSize);
            try
            {
                long total = 0;
                while (true)
                {
                    // Req's receive_timeout bounds each read, not the whole download.
                    using var readTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    readTimeout.CancelAfter(ReceiveTimeout);
                    var read = await body.ReadAsync(buffer.AsMemory(0, DownloadBufferSize), readTimeout.Token);
                    if (read == 0)
                    {
                        break;
                    }

                    await file.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                    total += read;
                }

                await file.FlushAsync(cancellationToken);
                return total;
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            throw new ScryfallSourceException("The Scryfall bulk download timed out.", exception);
        }
        catch (HttpRequestException exception)
        {
            throw new ScryfallSourceException("The Scryfall bulk download failed.", exception);
        }
    }

    private HttpClient CreateClient() => httpClientFactory.CreateClient(HttpClientName);

    private HttpRequestMessage CreateRequest(Uri uri)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.TryAddWithoutValidation("user-agent", options.Value.Scryfall.UserAgent);
        request.Headers.TryAddWithoutValidation("accept", AcceptHeader);
        return request;
    }

    private static void RequireSuccess(HttpResponseMessage response, string what)
    {
        if (!response.IsSuccessStatusCode)
        {
            throw new ScryfallSourceException(
                $"The Scryfall {what} request returned HTTP {(int)response.StatusCode}.");
        }
    }

    /// <summary>Phoenix <c>validate_https_url!/1</c>.</summary>
    private static Uri RequireHttps(string? value)
    {
        if (value is not null &&
            Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
            uri.Scheme == Uri.UriSchemeHttps)
        {
            return uri;
        }

        throw new ScryfallSourceException("Scryfall URLs must use HTTPS.");
    }

    private static JsonDocument ParseJson(ScryfallFetchedDocument document, string path)
    {
        try
        {
            return JsonDocument.Parse(document.Body);
        }
        catch (JsonException exception)
        {
            throw new ScryfallSourceException($"The Scryfall {path} response is not JSON.", exception);
        }
    }

    /// <summary>Phoenix's <c>%{"data" => list}</c> or <c>list</c> match; anything else raises.</summary>
    private static void RequireRowsShape(ScryfallFetchedDocument document, string path)
    {
        using var json = ParseJson(document, path);
        if (ScryfallRows.TryGetRows(json.RootElement, out _))
        {
            return;
        }

        throw new ScryfallSourceException($"Unexpected Scryfall {path} response shape");
    }

    private static string? StringOrNull(JsonElement row, string name)
    {
        return row.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
    }

    private static ReadOnlyMemory<byte> RawBytes(JsonElement element)
    {
        return System.Text.Encoding.UTF8.GetBytes(element.GetRawText());
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}

/// <summary>The <c>/sets</c> and <c>/symbology</c> row shapes.</summary>
internal static class ScryfallRows
{
    /// <summary>The rows of a JSON array, or of an object's <c>data</c> array.</summary>
    public static bool TryGetRows(JsonElement root, out JsonElement rows)
    {
        if (root.ValueKind == JsonValueKind.Array)
        {
            rows = root;
            return true;
        }

        if (root.ValueKind == JsonValueKind.Object &&
            root.TryGetProperty("data", out var data) &&
            data.ValueKind == JsonValueKind.Array)
        {
            rows = data;
            return true;
        }

        rows = default;
        return false;
    }
}
