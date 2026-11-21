using System.Buffers;
using System.Buffers.Binary;
using System.IO.Compression;
using System.Text.Json;

namespace Grimoire.Server.Features.Catalog.Internal.Ingestion;

/// <summary>How a card file holds its elements.</summary>
internal enum CatalogCardFileFormat
{
    /// <summary>One top-level JSON array, as Phoenix reads every card file.</summary>
    JsonArray,

    /// <summary>
    /// JSON Lines, one card object per line, as Scryfall's <c>jsonl_download_uri</c> serves
    /// (design Decision 10, "Scryfall bulk format").
    /// </summary>
    JsonLines
}

/// <summary>
/// Reads the elements of a card file one at a time: the items of a top-level JSON array,
/// or the top-level objects of a JSON Lines file. It makes a single pass over a pooled
/// buffer that grows only to the largest element (design Decision 7). Each element's
/// bytes are lent to the callback and are valid only until it completes.
/// </summary>
internal static class CatalogCardFileReader
{
    /// <summary>The largest single element accepted; a Scryfall card is a few kilobytes.</summary>
    public const int MaxElementBytes = 64 * 1024 * 1024;

    private const int InitialBufferBytes = 256 * 1024;

    private static readonly JsonReaderOptions ArrayReaderOptions = new() { MaxDepth = 256 };

    private static readonly JsonReaderOptions LinesReaderOptions = new() { MaxDepth = 256, AllowMultipleValues = true };

    /// <summary>
    /// A file whose name ends in <c>.jsonl</c> or <c>.jsonl.gz</c> is JSON Lines; any other
    /// name is a JSON array. The name decides, not the content, so a file that is not a
    /// card list (a <c>/sets</c> document, say) still fails as a non-array root.
    /// </summary>
    public static CatalogCardFileFormat FormatOf(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);

        var name = Path.GetFileName(path);
        return name.EndsWith(".jsonl", StringComparison.Ordinal) || name.EndsWith(".jsonl.gz", StringComparison.Ordinal)
            ? CatalogCardFileFormat.JsonLines
            : CatalogCardFileFormat.JsonArray;
    }

    /// <summary>
    /// Phoenix <c>Dataset.payload_stream/1</c>: a path ending in <c>.gz</c> is read through
    /// gzip; anything else as plain JSON. <paramref name="format"/> is
    /// <see cref="FormatOf"/> of the same path, so the gzip and format choices never
    /// disagree. A gzipped file must end in its gzip trailer: a file cut short fails at
    /// its end instead of reading as fewer cards, which JSON Lines could not otherwise
    /// detect.
    /// </summary>
    public static Stream OpenFile(string path, out CatalogCardFileFormat format)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);

        format = FormatOf(path);
        var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 128 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
        if (!path.EndsWith(".gz", StringComparison.Ordinal))
        {
            return file;
        }

        try
        {
            return new GzipTrailerCheckedStream(new GZipStream(file, CompressionMode.Decompress, leaveOpen: false), TrailerLength(file));
        }
        catch
        {
            file.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Calls <paramref name="onElement"/> with each element's raw bytes and zero-based
    /// index, in order. Malformed JSON, a truncated document, or a gzip error throws
    /// <see cref="CatalogSourceFormatException"/>. So, for a JSON array, does a root that
    /// is not an array or content after it, and, for JSON Lines, a top-level value that is
    /// not an object.
    /// </summary>
    /// <returns>The number of elements read.</returns>
    public static async Task<int> ReadAsync(
        Stream stream,
        CatalogCardFileFormat format,
        Func<ReadOnlyMemory<byte>, int, CancellationToken, ValueTask> onElement,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(onElement);

        var buffer = ArrayPool<byte>.Shared.Rent(InitialBufferBytes);
        var filled = 0;
        var isFinal = false;
        var scan = format == CatalogCardFileFormat.JsonLines
            ? new ScanState(new JsonReaderState(LinesReaderOptions)) { Phase = ScanPhase.Lines }
            : new ScanState(new JsonReaderState(ArrayReaderOptions));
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

                if (scan.Phase == ScanPhase.Lines)
                {
                    // On the final block the reader has already rejected a truncated value.
                    // An empty JSON Lines file is refused: it is far likelier a lost
                    // download than a real empty catalog, and it would replace every card.
                    if (isFinal)
                    {
                        return index > 0
                            ? index
                            : throw new CatalogSourceFormatException("The card source has no cards.");
                    }
                }
                else if (scan.Phase == ScanPhase.Done)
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

                case ScanPhase.Lines when reader.TokenType != JsonTokenType.StartObject:
                    throw new CatalogSourceFormatException("The card source has a top-level value that is not a JSON object.");

                case ScanPhase.InRoot or ScanPhase.Lines:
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

    /// <summary>
    /// The gzip trailer's ISIZE field, the uncompressed length modulo 2^32 (RFC 1952), or
    /// <see langword="null"/> when the file is too short to hold a header and trailer.
    /// </summary>
    private static uint? TrailerLength(FileStream file)
    {
        const int MinimumGzipBytes = 18;
        var length = file.Length;
        if (length < MinimumGzipBytes)
        {
            return null;
        }

        Span<byte> trailer = stackalloc byte[4];
        RandomAccess.Read(file.SafeFileHandle, trailer, length - 4);
        return BinaryPrimitives.ReadUInt32LittleEndian(trailer);
    }

    private enum ScanPhase
    {
        BeforeRoot,
        InRoot,
        Done,

        /// <summary>Between the top-level objects of a JSON Lines file; it never ends early.</summary>
        Lines
    }

    private struct ScanState(JsonReaderState reader)
    {
        public JsonReaderState Reader = reader;
        public ScanPhase Phase = ScanPhase.BeforeRoot;
    }
}

/// <summary>
/// Decompressed gzip that, at its end, checks the byte count against the trailer's ISIZE.
/// .NET verifies the trailer when it is there, but a file cut short simply ends early;
/// a cut lands in the trailer's place, so its last four bytes almost never match. A
/// multi-member file would fail this check; Scryfall's files and the seed are single
/// members.
/// </summary>
internal sealed class GzipTrailerCheckedStream(GZipStream inner, uint? trailerLength) : Stream
{
    private ulong _total;

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => false;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override int Read(byte[] buffer, int offset, int count) => Check(count, inner.Read(buffer, offset, count));

    public override int Read(Span<byte> buffer) => Check(buffer.Length, inner.Read(buffer));

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
        Check(buffer.Length, await inner.ReadAsync(buffer, cancellationToken));

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override void Flush()
    {
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            inner.Dispose();
        }

        base.Dispose(disposing);
    }

    private int Check(int requested, int read)
    {
        if (read > 0)
        {
            _total += (ulong)read;
        }
        else if (requested > 0 && trailerLength != (uint)_total)
        {
            throw new InvalidDataException("The gzip data ends before its trailer.");
        }

        return read;
    }
}
