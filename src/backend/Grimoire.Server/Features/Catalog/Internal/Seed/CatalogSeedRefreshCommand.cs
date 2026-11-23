using System.Diagnostics;
using System.IO.Compression;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using Grimoire.Server.Features.Catalog.Internal.Ingestion;
using Grimoire.Server.Features.Catalog.Internal.Rules;
using Grimoire.Server.Features.Catalog.Internal.Scryfall;
using Grimoire.Server.Infrastructure.Diagnostics;

namespace Grimoire.Server.Features.Catalog.Internal.Seed;

/// <summary>The parsed <c>catalog-seed-refresh</c> arguments.</summary>
/// <param name="OutputDirectory">Where the bundle is written (<c>--output</c>, required).</param>
/// <param name="FromFile">A local <c>default_cards</c> file instead of the live download (<c>--from-file</c>).</param>
/// <param name="UpdateSymbologyCopy">Also rewrite the embedded symbology copy (<c>--update-symbology-copy</c>).</param>
internal sealed record CatalogSeedRefreshArguments(string OutputDirectory, string? FromFile, bool UpdateSymbologyCopy)
{
    public const string Usage =
        "catalog-seed-refresh --output <dir> [--from-file <path>] [--update-symbology-copy]";

    /// <summary>Parses the arguments after the mode name; <paramref name="error"/> names the first problem.</summary>
    public static bool TryParse(IReadOnlyList<string> arguments, out CatalogSeedRefreshArguments? parsed, out string? error)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        parsed = null;
        string? output = null;
        string? fromFile = null;
        var updateSymbologyCopy = false;
        for (var index = 0; index < arguments.Count; index++)
        {
            switch (arguments[index])
            {
                case "--output" when index + 1 < arguments.Count && !string.IsNullOrWhiteSpace(arguments[index + 1]):
                    output = arguments[++index];
                    break;
                case "--from-file" when index + 1 < arguments.Count && !string.IsNullOrWhiteSpace(arguments[index + 1]):
                    fromFile = arguments[++index];
                    break;
                case "--update-symbology-copy":
                    updateSymbologyCopy = true;
                    break;
                case "--output" or "--from-file":
                    error = $"{arguments[index]} requires a value. Usage: {Usage}";
                    return false;
                default:
                    error = $"Unknown argument {arguments[index]}. Usage: {Usage}";
                    return false;
            }
        }

        if (output is null)
        {
            error = $"--output is required. Usage: {Usage}";
            return false;
        }

        parsed = new CatalogSeedRefreshArguments(output, fromFile, updateSymbologyCopy);
        error = null;
        return true;
    }
}

/// <summary>What a seed refresh wrote, matching Phoenix's <c>refresh_mtg_seed/1</c> result.</summary>
internal sealed record CatalogSeedRefreshResult(
    int OracleCount,
    int PrintCount,
    int StandardFamilyPrintCount,
    int SetCount,
    int SymbolCount,
    string? SourceDownloadUri,
    string? SourceUpdatedAt,
    string SetsSourceUri,
    string SetsUpdatedAt,
    string SetsDigest);

/// <summary>
/// The host-only <c>catalog-seed-refresh</c> command (design Decision 8), ported from
/// Phoenix <c>Grimoire.Catalog.SeedBuilder</c>. It runs without a database: it fetches
/// <c>default_cards</c> (unless a card file is given), <c>/sets</c>, and <c>/symbology</c>,
/// keeps every valid card, sorts them by Phoenix's descending key, and writes the gzipped
/// seed, <c>sets_seed.json</c>, <c>symbology_seed.json</c>, and the manifest, each to a
/// <c>.tmp</c> file renamed in turn, the manifest last.
/// </summary>
/// <remarks>
/// For the same clock and the same response bodies and headers, two runs write
/// byte-identical files. The output has Phoenix's rows in Phoenix's order but not its
/// bytes: rows keep Scryfall's own key order and number text, and the manifest's
/// <c>sets_digest</c> is the SHA-256 of the fetched <c>/sets</c> bytes (design Decision 10).
/// Valid cards are spooled to a temporary file beside the output, so memory holds only
/// their sort keys.
/// </remarks>
internal sealed partial class CatalogSeedRefreshCommand(
    IScryfallSource scryfall,
    TimeProvider timeProvider,
    ILogger<CatalogSeedRefreshCommand> logger,
    string symbologyCopyPath)
{
    /// <summary>The manifest's <c>symbology_source_uri</c>, fixed in Phoenix whatever the base URL.</summary>
    public const string SymbologySourceUri = "https://api.scryfall.com/symbology";

    /// <summary>The embedded copy, relative to the server project directory (the host content root).</summary>
    public static readonly string SymbologyCopyRelativePath =
        Path.Combine("Features", "Catalog", "Internal", "Symbology", "symbology.v1.json");

    private static readonly JsonWriterOptions PrettyOptions = new()
    {
        Indented = true,
        IndentSize = 2,
        NewLine = "\n",
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private static readonly JsonDocumentOptions DocumentOptions = new() { MaxDepth = 256 };

    public async Task<CatalogSeedRefreshResult> RunAsync(CatalogSeedRefreshArguments arguments, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        var started = Stopwatch.GetTimestamp();
        try
        {
            var result = await RunCoreAsync(arguments, cancellationToken);
            var elapsedMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            DiagnosticEvents.CatalogSeedRefreshCompleted(
                logger,
                result.PrintCount,
                result.OracleCount,
                result.SetCount,
                result.SymbolCount,
                elapsedMs);
            return result;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            var elapsedMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            var errorType = exception.GetType().Name;
            DiagnosticEvents.CatalogSeedRefreshFailed(logger, errorType, elapsedMs);
            throw;
        }
    }

    private async Task<CatalogSeedRefreshResult> RunCoreAsync(CatalogSeedRefreshArguments arguments, CancellationToken cancellationToken)
    {
        var fromFile = arguments.FromFile is null ? null : Path.GetFullPath(arguments.FromFile);
        var (downloadUri, updatedAt, liveDataset) = fromFile is null
            ? await LiveCardsDatasetAsync(cancellationToken)
            : LocalCardsDataset(fromFile);

        var sets = await scryfall.FetchSetsAsync(cancellationToken);
        var symbology = await scryfall.FetchSymbologyAsync(cancellationToken);
        var sourcePath = fromFile ?? (await scryfall.EnsureBulkFileAsync(liveDataset!, cancellationToken)).Path;
        var setsUpdatedAt = sets.ResponseDate is { } date
            ? CatalogDateTimeText.FormatSeconds(date)
            : CatalogDateTimeText.FormatMicroseconds(timeProvider.GetUtcNow());
        var resolvedSets = CatalogSetResolver.Load(sets.Body);

        var outputDirectory = Path.GetFullPath(arguments.OutputDirectory);
        Directory.CreateDirectory(outputDirectory);
        var bundle = new CatalogSeedBundle(outputDirectory);

        using var setsDocument = JsonDocument.Parse(sets.Body, DocumentOptions);
        using var symbologyDocument = JsonDocument.Parse(symbology.Body, DocumentOptions);
        ScryfallRows.TryGetRows(setsDocument.RootElement, out var setRows);
        ScryfallRows.TryGetRows(symbologyDocument.RootElement, out var symbolRows);

        var spoolPath = Path.Combine(outputDirectory, $".{CatalogSeedBundle.CardsFileName}.spool.tmp");
        CardSelection selection;
        try
        {
            await using (var spool = new FileStream(spoolPath, FileMode.Create, FileAccess.ReadWrite, FileShare.None, 128 * 1024, FileOptions.Asynchronous))
            {
                await using (var cards = CatalogCardFileReader.OpenFile(sourcePath, out var format))
                {
                    selection = await SelectCardsAsync(cards, format, resolvedSets, spool, cancellationToken);
                }

                await spool.FlushAsync(cancellationToken);
                selection.Entries.Sort(static (left, right) =>
                {
                    // Descending key; equal keys keep Phoenix's reversed accumulation order.
                    var compared = CatalogSeedSortKey.Compare(right.Key, left.Key);
                    return compared != 0 ? compared : right.Ordinal.CompareTo(left.Ordinal);
                });

                await WriteAndPromoteAsync(bundle.CardsPath, stream => WriteCardsAsync(stream, spool, selection.Entries, cancellationToken), cancellationToken);
            }
        }
        finally
        {
            File.Delete(spoolPath);
        }

        await WriteAndPromoteAsync(bundle.SetsPath, stream => WritePrettyRowsAsync(stream, setRows, cancellationToken), cancellationToken);
        await WriteAndPromoteAsync(bundle.SymbologyPath, stream => WritePrettyRowsAsync(stream, symbolRows, cancellationToken), cancellationToken);

        var result = new CatalogSeedRefreshResult(
            selection.OracleIds.Count,
            selection.Entries.Count,
            selection.StandardFamilyPrintCount,
            setRows.GetArrayLength(),
            symbolRows.GetArrayLength(),
            downloadUri,
            updatedAt,
            sets.SourceUri,
            setsUpdatedAt,
            sets.Sha256);
        var generatedAt = timeProvider.GetUtcNow();
        await WriteAndPromoteAsync(bundle.ManifestPath, stream => WriteManifestAsync(stream, result, generatedAt, cancellationToken), cancellationToken);

        if (arguments.UpdateSymbologyCopy)
        {
            var bytes = await File.ReadAllBytesAsync(bundle.SymbologyPath, cancellationToken);
            await WriteAndPromoteAsync(symbologyCopyPath, stream => stream.WriteAsync(bytes, cancellationToken).AsTask(), cancellationToken);
            DiagnosticEvents.CatalogSymbologyCopyUpdated(logger, bytes.Length);
        }

        return result;
    }

    private async Task<(string? DownloadUri, string? UpdatedAt, ScryfallBulkDataset? Dataset)> LiveCardsDatasetAsync(CancellationToken cancellationToken)
    {
        var dataset = await scryfall.FetchBulkDatasetAsync(CatalogImportConstants.DatasetType, cancellationToken);
        return (dataset.DownloadUri, dataset.UpdatedAt, dataset);
    }

    /// <summary>
    /// <c>SeedBuilder.local_file_dataset!/1</c>: a <c>default-cards-&lt;stamp&gt;.json[.gz]</c>
    /// name maps back to its Scryfall URI, as a <c>default-cards-&lt;stamp&gt;.jsonl[.gz]</c>
    /// name maps to its <c>.jsonl.gz</c> URI, and anything else is <c>local://</c> plus the
    /// base name; the update time is the file's modification time in whole UTC seconds.
    /// </summary>
    public static (string DownloadUri, string UpdatedAt, ScryfallBulkDataset? Dataset) LocalCardsDataset(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);

        var file = new FileInfo(path);
        if (!file.Exists)
        {
            throw new FileNotFoundException($"Catalog seed source file was not found: {file.Name}");
        }

        // A JSON Lines name maps to the .jsonl.gz URI Scryfall now serves (design Decision 10,
        // "Scryfall bulk format"); Phoenix knew only the .json name.
        var lines = ScryfallJsonLinesCardsFileName().Match(file.Name);
        var match = ScryfallCardsFileName().Match(file.Name);
        var downloadUri = lines.Success
            ? $"https://data.scryfall.io/default-cards/default-cards-{lines.Groups[1].Value}.jsonl.gz"
            : match.Success
                ? $"https://data.scryfall.io/default-cards/default-cards-{match.Groups[1].Value}.json"
                : "local://" + file.Name;
        return (downloadUri, CatalogDateTimeText.FormatSeconds(new DateTimeOffset(file.LastWriteTimeUtc, TimeSpan.Zero)), null);
    }

    private static async Task<CardSelection> SelectCardsAsync(
        Stream cards,
        CatalogCardFileFormat format,
        CatalogResolvedSets sets,
        FileStream spool,
        CancellationToken cancellationToken)
    {
        var selection = new CardSelection();
        await CatalogCardFileReader.ReadAsync(
            cards,
            format,
            async (element, index, token) =>
            {
                CatalogSeedSortKey key;
                using (var document = JsonDocument.Parse(element, DocumentOptions))
                {
                    if (document.RootElement.ValueKind != JsonValueKind.Object)
                    {
                        throw new CatalogSourceFormatException($"Card source element {index} is not a JSON object.");
                    }

                    var payload = new ProviderPayload(document.RootElement);
                    if (CatalogPrintNormalizer.MissingRequiredFields(payload).Count > 0)
                    {
                        return;
                    }

                    key = CatalogSeedSortKey.From(payload);
                    selection.OracleIds.Add(payload.GetString("oracle_id")!);
                    if (sets.Find(CatalogSetResolver.NormalizeCode(payload.Get("set")))?.IsStandardReleaseMember == true)
                    {
                        selection.StandardFamilyPrintCount++;
                    }
                }

                selection.Entries.Add(new SpooledCard(key, spool.Position, element.Length, index));
                await spool.WriteAsync(element, token);
            },
            cancellationToken);
        return selection;
    }

    private static async Task WriteCardsAsync(
        Stream destination,
        FileStream spool,
        List<SpooledCard> entries,
        CancellationToken cancellationToken)
    {
        await using var gzip = new GZipStream(destination, CompressionLevel.Optimal, leaveOpen: true);
        var buffer = new byte[64 * 1024];
        await gzip.WriteAsync("["u8.ToArray(), cancellationToken);
        for (var index = 0; index < entries.Count; index++)
        {
            if (index > 0)
            {
                await gzip.WriteAsync(","u8.ToArray(), cancellationToken);
            }

            var entry = entries[index];
            if (buffer.Length < entry.Length)
            {
                buffer = new byte[entry.Length];
            }

            var read = await RandomAccess.ReadAsync(spool.SafeFileHandle, buffer.AsMemory(0, entry.Length), entry.Offset, cancellationToken);
            if (read != entry.Length)
            {
                throw new IOException("The card spool ended early.");
            }

            await gzip.WriteAsync(buffer.AsMemory(0, entry.Length), cancellationToken);
        }

        await gzip.WriteAsync("]"u8.ToArray(), cancellationToken);
    }

    private static async Task WritePrettyRowsAsync(Stream destination, JsonElement rows, CancellationToken cancellationToken)
    {
        await using var writer = new Utf8JsonWriter(destination, PrettyOptions);
        writer.WriteStartArray();
        foreach (var row in rows.EnumerateArray())
        {
            row.WriteTo(writer);
        }

        writer.WriteEndArray();
        await writer.FlushAsync(cancellationToken);
    }

    /// <summary>Phoenix's manifest keys, in the sorted order Jason writes a small map.</summary>
    private static async Task WriteManifestAsync(
        Stream destination,
        CatalogSeedRefreshResult result,
        DateTimeOffset generatedAt,
        CancellationToken cancellationToken)
    {
        await using var writer = new Utf8JsonWriter(destination, PrettyOptions);
        writer.WriteStartObject();
        writer.WriteString("dataset_type", CatalogImportConstants.DatasetType);
        writer.WriteString("game", CatalogImportConstants.Game);
        writer.WriteString("generated_at", CatalogDateTimeText.FormatSeconds(generatedAt));
        writer.WriteNumber("oracle_count", result.OracleCount);
        writer.WriteNumber("print_count", result.PrintCount);
        writer.WriteString("provider", CatalogImportConstants.Provider);
        writer.WriteString("selection", CatalogImportConstants.FullCatalogSelection);
        writer.WriteNumber("set_count", result.SetCount);
        writer.WriteString("sets_digest", result.SetsDigest);
        writer.WriteString("sets_source_uri", result.SetsSourceUri);
        writer.WriteString("sets_updated_at", result.SetsUpdatedAt);
        WriteNullableString(writer, "source_download_uri", result.SourceDownloadUri);
        WriteNullableString(writer, "source_updated_at", result.SourceUpdatedAt);
        writer.WriteNumber("standard_family_print_count", result.StandardFamilyPrintCount);
        writer.WriteNumber("symbol_count", result.SymbolCount);
        writer.WriteString("symbology_source_uri", SymbologySourceUri);
        writer.WriteEndObject();
        await writer.FlushAsync(cancellationToken);
    }

    private static void WriteNullableString(Utf8JsonWriter writer, string name, string? value)
    {
        if (value is null)
        {
            writer.WriteNull(name);
        }
        else
        {
            writer.WriteString(name, value);
        }
    }

    /// <summary>Writes <c>&lt;path&gt;.tmp</c>, flushes it, and renames it over <paramref name="path"/>.</summary>
    private static async Task WriteAndPromoteAsync(string path, Func<Stream, Task> write, CancellationToken cancellationToken)
    {
        var temporary = path + ".tmp";
        try
        {
            await using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None, 128 * 1024, FileOptions.Asynchronous))
            {
                await write(stream);
                await stream.FlushAsync(cancellationToken);
            }

            File.Move(temporary, path, overwrite: true);
        }
        catch
        {
            File.Delete(temporary);
            throw;
        }
    }

    [GeneratedRegex(@"^default-cards-(.+)\.json(?:\.gz)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex ScryfallCardsFileName();

    [GeneratedRegex(@"^default-cards-(.+)\.jsonl(?:\.gz)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex ScryfallJsonLinesCardsFileName();

    private sealed record SpooledCard(CatalogSeedSortKey Key, long Offset, int Length, int Ordinal);

    private sealed class CardSelection
    {
        public List<SpooledCard> Entries { get; } = [];

        public HashSet<string> OracleIds { get; } = new(StringComparer.Ordinal);

        public int StandardFamilyPrintCount { get; set; }
    }
}
