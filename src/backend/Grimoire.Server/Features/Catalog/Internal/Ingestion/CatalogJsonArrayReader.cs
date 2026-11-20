using System.Buffers;
using System.IO.Compression;
using System.Text.Json;

namespace Grimoire.Server.Features.Catalog.Internal.Ingestion;

/// <summary>
/// Reads the elements of a top-level JSON array one at a time, in a single pass over a
/// pooled buffer that grows only to the largest element (design Decision 7). Each
/// element's bytes are lent to the callback and are valid only until it completes.
/// </summary>
internal static class CatalogJsonArrayReader
{
    /// <summary>The largest single element accepted; a Scryfall card is a few kilobytes.</summary>
    public const int MaxElementBytes = 64 * 1024 * 1024;

    private const int InitialBufferBytes = 256 * 1024;

    private static readonly JsonReaderOptions ReaderOptions = new() { MaxDepth = 256 };

    /// <summary>
    /// Phoenix <c>Dataset.payload_stream/1</c>: a path ending in <c>.gz</c> is read through
    /// gzip; anything else as plain JSON.
    /// </summary>
    public static Stream OpenFile(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);

        var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 128 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
        return path.EndsWith(".gz", StringComparison.Ordinal)
            ? new GZipStream(file, CompressionMode.Decompress, leaveOpen: false)
            : file;
    }

    /// <summary>
    /// Calls <paramref name="onElement"/> with each element's raw bytes and zero-based
    /// index, in order. Malformed JSON, a root that is not an array, trailing content, a
    /// truncated document, or a gzip error throws <see cref="CatalogSourceFormatException"/>.
    /// </summary>
    /// <returns>The number of elements read.</returns>
    public static async Task<int> ReadAsync(
        Stream stream,
        Func<ReadOnlyMemory<byte>, int, CancellationToken, ValueTask> onElement,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(onElement);

        var buffer = ArrayPool<byte>.Shared.Rent(InitialBufferBytes);
        var filled = 0;
        var isFinal = false;
        var scan = new ScanState(new JsonReaderState(ReaderOptions));
        var ranges = new List<(int Start, int Length)>();
        var index = 0;
        try
        {
            while (true)
            {
                if (!isFinal)
                {
                    int read;
                    try
                    {
                        read = await stream.ReadAsync(buffer.AsMemory(filled), cancellationToken);
                    }
                    catch (InvalidDataException exception)
                    {
                        throw new CatalogSourceFormatException($"The card source is not valid gzip data near element {index}.", exception);
                    }

                    filled += read;
                    isFinal = read == 0;
                }

                ranges.Clear();
                int consumed;
                try
                {
                    consumed = Scan(buffer.AsSpan(0, filled), isFinal, ref scan, ranges);
                }
                catch (JsonException exception)
                {
                    throw new CatalogSourceFormatException($"The card source is not valid JSON near element {index}.", exception);
                }

                foreach (var (start, length) in ranges)
                {
                    await onElement(buffer.AsMemory(start, length), index, cancellationToken);
                    index++;
                }

                buffer.AsSpan(consumed, filled - consumed).CopyTo(buffer);
                filled -= consumed;

                if (scan.Phase == ScanPhase.Done)
                {
                    // On the final block the reader has already rejected anything but
                    // whitespace after the root array.
                    if (isFinal)
                    {
                        return index;
                    }
                }
                else if (isFinal)
                {
                    throw new CatalogSourceFormatException($"The card source ended inside its root array at element {index}.");
                }

                if (filled == buffer.Length)
                {
                    if (buffer.Length >= MaxElementBytes)
                    {
                        throw new CatalogSourceFormatException($"Card source element {index} exceeds {MaxElementBytes} bytes.");
                    }

                    var larger = ArrayPool<byte>.Shared.Rent(Math.Min(buffer.Length * 2, MaxElementBytes));
                    buffer.AsSpan(0, filled).CopyTo(larger);
                    ArrayPool<byte>.Shared.Return(buffer);
                    buffer = larger;
                }
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <summary>
    /// Scans as many complete root-level tokens as <paramref name="data"/> holds and
    /// returns the bytes consumed; an incomplete element is left for the next fill.
    /// </summary>
    private static int Scan(ReadOnlySpan<byte> data, bool isFinal, ref ScanState scan, List<(int Start, int Length)> ranges)
    {
        var reader = new Utf8JsonReader(data, isFinal, scan.Reader);
        var consumed = 0;
        while (reader.Read())
        {
            switch (scan.Phase)
            {
                case ScanPhase.BeforeRoot:
                    if (reader.TokenType != JsonTokenType.StartArray)
                    {
                        throw new CatalogSourceFormatException("The card source root is not a JSON array.");
                    }

                    scan.Phase = ScanPhase.InRoot;
                    break;

                case ScanPhase.InRoot when reader.TokenType == JsonTokenType.EndArray:
                    scan.Phase = ScanPhase.Done;
                    break;

                case ScanPhase.InRoot:
                    var start = checked((int)reader.TokenStartIndex);
                    if (reader.TokenType is JsonTokenType.StartObject or JsonTokenType.StartArray && !reader.TrySkip())
                    {
                        return consumed;
                    }

                    ranges.Add((start, checked((int)reader.BytesConsumed) - start));
                    break;

                default:
                    throw new CatalogSourceFormatException("The card source has content after its root array.");
            }

            consumed = checked((int)reader.BytesConsumed);
            scan.Reader = reader.CurrentState;
        }

        return consumed;
    }

    private enum ScanPhase
    {
        BeforeRoot,
        InRoot,
        Done
    }

    private struct ScanState(JsonReaderState reader)
    {
        public JsonReaderState Reader = reader;
        public ScanPhase Phase = ScanPhase.BeforeRoot;
    }
}
