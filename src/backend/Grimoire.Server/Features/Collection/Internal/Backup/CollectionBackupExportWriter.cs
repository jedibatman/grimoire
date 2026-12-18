using System.Buffers;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Grimoire.Server.Features.Collection.Internal.Backup;

/// <summary>
/// The web writer's exact bytes (design, Format Version 1): the top-level members on the first
/// line, ending <c>"copies":[</c> and a line feed; each Copy compact on its own line, its
/// members in the format's order with nulls written, lines joined by <c>,</c> and a line feed;
/// then a line feed (when there are copies), <c>]}</c>, and a line feed. Strings use the relaxed
/// encoder, so only quotes, backslashes, control characters, U+007F, U+2028, U+2029, and
/// characters outside the Basic Multilingual Plane (as a surrogate-pair escape) are escaped.
/// Values are written exactly as given: the export never applies a backup rule.
/// </summary>
internal sealed class CollectionBackupExportWriter
{
    private static readonly JsonWriterOptions Options = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private bool _wroteCopy;

    /// <summary>
    /// The whole file for <paramref name="copies"/>, in the order given, naming
    /// <paramref name="account"/> (null writes <c>"account":null</c>).
    /// </summary>
    public static byte[] Write(DateTime exportedAt, Guid? account, IEnumerable<CollectionBackupCopy> copies)
    {
        ArgumentNullException.ThrowIfNull(copies);

        var output = new ArrayBufferWriter<byte>();
        var writer = new CollectionBackupExportWriter();
        writer.WriteHeader(output, exportedAt, account);
        foreach (var copy in copies)
        {
            writer.WriteCopy(output, copy);
        }

        writer.WriteTrailer(output);
        return output.WrittenSpan.ToArray();
    }

    /// <summary>
    /// The top-level members through <c>"copies":[</c> and a line feed, starting a new file;
    /// <paramref name="account"/> is the account marker, null writing <c>"account":null</c>.
    /// </summary>
    public void WriteHeader(IBufferWriter<byte> output, DateTime exportedAt, Guid? account)
    {
        _wroteCopy = false;
        using (var json = new Utf8JsonWriter(output, Options))
        {
            json.WriteStartObject();
            json.WriteString(CollectionBackupFormat.Members.Format, CollectionBackupFormat.FormatName);
            json.WriteNumber(CollectionBackupFormat.Members.Version, CollectionBackupFormat.Version);
            json.WriteString(CollectionBackupFormat.Members.ExportedAt, CollectionBackupFormat.FormatTimestamp(exportedAt));
            json.WriteString(CollectionBackupFormat.Members.Source, CollectionBackupFormat.WebSource);
            WriteNullable(json, CollectionBackupFormat.Members.Account, account is { } marker ? CollectionBackupFormat.IdText(marker) : null);
            json.WriteStartArray(CollectionBackupFormat.Members.Copies);
            json.Flush();
        }

        output.Write("\n"u8);
    }

    /// <summary>One Copy, after <c>,</c> and a line feed unless it is the first.</summary>
    public void WriteCopy(IBufferWriter<byte> output, CollectionBackupCopy copy)
    {
        ArgumentNullException.ThrowIfNull(copy);

        if (_wroteCopy)
        {
            output.Write(",\n"u8);
        }

        using (var json = new Utf8JsonWriter(output, Options))
        {
            json.WriteStartObject();
            json.WriteString(CollectionBackupFormat.Members.Id, CollectionBackupFormat.IdText(copy.Id));
            json.WriteString(CollectionBackupFormat.Members.Game, copy.Game);
            json.WriteString(CollectionBackupFormat.Members.Name, copy.Name);
            WriteNullable(json, CollectionBackupFormat.Members.SetCode, copy.SetCode);
            WriteNullable(json, CollectionBackupFormat.Members.CollectorNumber, copy.CollectorNumber);
            WriteNullable(
                json,
                CollectionBackupFormat.Members.CatalogPrintId,
                copy.CatalogPrintId is { } print ? CollectionBackupFormat.IdText(print) : null);
            json.WriteString(CollectionBackupFormat.Members.Finish, copy.Finish);
            json.WriteString(CollectionBackupFormat.Members.Condition, copy.Condition);
            WriteNullable(json, CollectionBackupFormat.Members.Notes, copy.Notes);
            json.WriteString(CollectionBackupFormat.Members.InsertedAt, CollectionBackupFormat.FormatTimestamp(copy.InsertedAt));
            json.WriteString(CollectionBackupFormat.Members.UpdatedAt, CollectionBackupFormat.FormatTimestamp(copy.UpdatedAt));
            json.WriteEndObject();
        }

        _wroteCopy = true;
    }

    /// <summary>A line feed when a copy was written, then <c>]}</c> and a line feed.</summary>
    public void WriteTrailer(IBufferWriter<byte> output)
    {
        if (_wroteCopy)
        {
            output.Write("\n"u8);
        }

        output.Write("]}\n"u8);
    }

    private static void WriteNullable(Utf8JsonWriter json, string member, string? value)
    {
        if (value is null)
        {
            json.WriteNull(member);
        }
        else
        {
            json.WriteString(member, value);
        }
    }
}
