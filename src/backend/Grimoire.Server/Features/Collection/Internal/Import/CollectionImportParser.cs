using System.Buffers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Unicode;
using Grimoire.Server.Features.Collection.Internal.Import.Csv;
using Grimoire.Server.Features.Collection.Internal.Import.ManaBox;

namespace Grimoire.Server.Features.Collection.Internal.Import;

/// <summary>
/// The catalog-free part of an import: the source text and hash, the first file-level problem
/// found before resolution, and the mapped data records. <paramref name="Rows"/> is empty
/// whenever <paramref name="FileProblem"/> is set.
/// </summary>
internal sealed record CollectionImportParse(
    string? SourceText,
    string SourceHash,
    CollectionImportIssue? FileProblem,
    IReadOnlyList<ManaBoxMappedRow> Rows);

/// <summary>
/// Decodes an upload and reads it as a ManaBox export, checking the file-level problems that
/// need no catalog in the specified order: <c>file_too_large</c>, <c>invalid_encoding</c>,
/// <c>malformed_csv</c>, <c>unsupported_csv_header</c>, <c>too_many_rows</c>, and
/// <c>empty_import</c>.
/// </summary>
internal static class CollectionImportParser
{
    /// <summary>The largest file the import reads, in bytes, checked before decoding.</summary>
    public const int MaximumFileBytes = 2_097_152;

    /// <summary>The most data records a file may hold after its header.</summary>
    public const int MaximumDataRecords = 10_000;

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>The refused control characters: C0 other than tab, line feed, and carriage return; DEL; and C1.</summary>
    private static readonly SearchValues<char> RefusedControls = SearchValues.Create(
        [.. Enumerable.Range(0, 0x20).Where(static code => code is not ('\t' or '\n' or '\r')).Select(static code => (char)code),
         .. Enumerable.Range(0x7F, 0x21).Select(static code => (char)code)]);

    /// <summary>Parses an uploaded file's bytes.</summary>
    public static CollectionImportParse Parse(ReadOnlySpan<byte> upload)
    {
        var normalized = NormalizeNewlines(upload);
        var sourceHash = Convert.ToHexStringLower(SHA256.HashData(normalized.Span));
        var sourceText = Utf8.IsValid(upload) ? StrictUtf8.GetString(normalized.Span) : null;

        if (upload.Length > MaximumFileBytes)
        {
            return Failure(sourceText, sourceHash, CollectionImportIssues.FileTooLarge);
        }

        if (sourceText is null || sourceText.AsSpan().ContainsAny(RefusedControls))
        {
            return Failure(sourceText, sourceHash, CollectionImportIssues.InvalidEncoding);
        }

        return Read(sourceText, sourceHash);
    }

    /// <summary>
    /// Parses source text an apply sent back, by its strict UTF-8 bytes. Text that cannot be
    /// encoded (a lone surrogate) is treated as bytes that are not UTF-8.
    /// </summary>
    public static CollectionImportParse Parse(string sourceText)
    {
        ArgumentNullException.ThrowIfNull(sourceText);
        byte[] bytes;
        try
        {
            bytes = StrictUtf8.GetBytes(sourceText);
        }
        catch (EncoderFallbackException)
        {
            bytes = Encoding.UTF8.GetBytes(sourceText);
            var hash = Convert.ToHexStringLower(SHA256.HashData(NormalizeNewlines(bytes).Span));
            return Failure(
                null,
                hash,
                bytes.Length > MaximumFileBytes ? CollectionImportIssues.FileTooLarge : CollectionImportIssues.InvalidEncoding);
        }

        return Parse(bytes);
    }

    private static CollectionImportParse Read(string sourceText, string sourceHash)
    {
        var reader = new CollectionCsvReader(sourceText);
        CollectionCsvRecord? headerRecord = reader.TryRead(out var first) ? first : null;
        var records = new List<CollectionCsvRecord>();
        var dataRecords = 0;
        while (reader.TryRead(out var record))
        {
            dataRecords++;
            if (records.Count < MaximumDataRecords)
            {
                records.Add(record);
            }
        }

        if (reader.UnterminatedQuoteLine is not null)
        {
            return Failure(sourceText, sourceHash, CollectionImportIssues.MalformedCsv);
        }

        if (headerRecord is null)
        {
            return Failure(sourceText, sourceHash, CollectionImportIssues.EmptyImport);
        }

        var recognition = ManaBoxHeader.Recognize(headerRecord.Fields);
        if (recognition is ManaBoxHeaderRecognition.Unsupported unsupported)
        {
            return Failure(sourceText, sourceHash, CollectionImportIssues.UnsupportedCsvHeader, CollectionImportIssues.Details(
                ("duplicated", string.Join(", ", unsupported.Duplicated)),
                ("missing", string.Join(", ", unsupported.Missing))));
        }

        if (dataRecords > MaximumDataRecords)
        {
            return Failure(sourceText, sourceHash, CollectionImportIssues.TooManyRows);
        }

        if (dataRecords == 0)
        {
            return Failure(sourceText, sourceHash, CollectionImportIssues.EmptyImport);
        }

        var header = ((ManaBoxHeaderRecognition.Supported)recognition).Header;
        return new CollectionImportParse(
            sourceText,
            sourceHash,
            null,
            [.. records.Select(record => ManaBoxFieldMapping.Map(header, record))]);
    }

    /// <summary>
    /// Newline normalization on bytes: <c>\r\n</c> then any remaining <c>\r</c> become
    /// <c>\n</c>. It runs on the raw bytes so the hash exists even for bytes that are not UTF-8.
    /// </summary>
    private static ReadOnlyMemory<byte> NormalizeNewlines(ReadOnlySpan<byte> input)
    {
        var output = new byte[input.Length];
        var length = 0;
        for (var index = 0; index < input.Length; index++)
        {
            var value = input[index];
            if (value == (byte)'\r')
            {
                output[length++] = (byte)'\n';
                if (index + 1 < input.Length && input[index + 1] == (byte)'\n')
                {
                    index++;
                }

                continue;
            }

            output[length++] = value;
        }

        return output.AsMemory(0, length);
    }

    private static CollectionImportParse Failure(
        string? sourceText,
        string sourceHash,
        string code,
        IReadOnlyDictionary<string, string>? details = null) =>
        new(sourceText, sourceHash, CollectionImportIssues.FileError(code, details), []);
}
