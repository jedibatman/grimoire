using System.Text.Json;
using Grimoire.Server.Features.Catalog.Internal.Rules;

namespace Grimoire.Server.Features.Catalog.Internal.Scryfall;

/// <summary>
/// Which fields of a <c>/bulk-data</c> row carry its download URI and size (design
/// Decision 10, "Scryfall bulk format"). Phoenix reads <c>download_uri</c> and
/// <c>size</c>; since November 2026 Scryfall sends only <c>jsonl_download_uri</c> and
/// <c>compressed_size</c>. The two are read as a pair, so a size is always the size of
/// the file its URI names.
/// </summary>
internal static class ScryfallBulkFields
{
    public const string DownloadUri = "download_uri";
    public const string Size = "size";
    public const string JsonLinesDownloadUri = "jsonl_download_uri";
    public const string CompressedSize = "compressed_size";

    /// <summary>
    /// <c>download_uri</c> with <c>size</c> when <c>download_uri</c> is a present string;
    /// otherwise <c>jsonl_download_uri</c> with <c>compressed_size</c> when that URI is a
    /// present string; otherwise the Phoenix pair, so a row with neither reports
    /// <c>download_uri</c> and <c>size</c> as missing.
    /// </summary>
    public static (string UriField, string SizeField) Pair(JsonElement row)
    {
        if (row.ValueKind != JsonValueKind.Object || IsPresentString(row, DownloadUri) || !IsPresentString(row, JsonLinesDownloadUri))
        {
            return (DownloadUri, Size);
        }

        return (JsonLinesDownloadUri, CompressedSize);
    }

    private static bool IsPresentString(JsonElement row, string name) =>
        row.TryGetProperty(name, out var value) &&
        value.ValueKind == JsonValueKind.String &&
        !CatalogText.IsBlank(value.GetString()!);
}
